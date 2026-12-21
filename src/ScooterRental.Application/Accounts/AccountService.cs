using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Common;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Identity;
using ScooterRental.Domain.Rentals;

namespace ScooterRental.Application.Accounts;

/// <summary>
/// Сценарии аккаунта: регистрация с капчей и SMS-подтверждением, вход с троттлингом и капчей,
/// вторая ступень по SMS, сброс пароля, напоминание и смена логина.
/// </summary>
public sealed class AccountService
{
    private readonly IRepository<UserAccount> _accounts;
    private readonly IRepository<Customer> _customers;
    private readonly IRepository<Rental> _rentals;
    private readonly IPasswordHasher _hasher;
    private readonly PasswordPolicy _policy;
    private readonly OtpService _otp;
    private readonly ICaptchaService _captcha;
    private readonly IRateLimiter _limiter;
    private readonly LoginThrottle _throttle;
    private readonly ResetTokenStore _resetTokens;
    private readonly LoginDecoy _decoy;
    private readonly SessionService _sessions;
    private readonly ISmsSender _sms;
    private readonly AuditService _audit;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly AccountOptions _opt;

    public AccountService(IRepository<UserAccount> accounts, IRepository<Customer> customers, IRepository<Rental> rentals,
        IPasswordHasher hasher, PasswordPolicy policy, OtpService otp, ICaptchaService captcha,
        IRateLimiter limiter, LoginThrottle throttle, ResetTokenStore resetTokens, LoginDecoy decoy,
        SessionService sessions, ISmsSender sms, AuditService audit, IUnitOfWork uow, TimeProvider clock,
        AccountOptions options)
    {
        _accounts = accounts; _customers = customers; _rentals = rentals; _hasher = hasher; _policy = policy; _otp = otp;
        _captcha = captcha; _limiter = limiter; _throttle = throttle; _resetTokens = resetTokens;
        _decoy = decoy; _sessions = sessions; _sms = sms; _audit = audit; _uow = uow; _clock = clock;
        _opt = options;
    }

    // ───────── регистрация: капча → данные → SMS-код → активный аккаунт ─────────

    public async Task<Guid> RegisterAsync(string? fullName, string? login, string? password, string? phoneRaw,
        CaptchaAnswer? captcha, ClientAddress client, CancellationToken ct = default)
    {
        RequireCaptcha(captcha);
        var phone = PhoneNumber.Normalize(phoneRaw);
        var loginKey = UserAccount.NormalizeLogin(login);
        _policy.EnsureValid(password, loginKey);
        UserAccount.Register(fullName ?? "", loginKey, phone, "-", _clock.GetUtcNow());   // проверка ФИО до лимита

        // лимит считает только корректно заполненные заявки: опечатки не должны блокировать человека на час (QA-06),
        // а проверка занятости логина и номера — возможный канал перечисления — остаётся под лимитом
        if (!_limiter.TryAcquire($"register:{client.Key}", 5, TimeSpan.FromHours(1)))
            throw new TooManyRequestsException("Слишком много регистраций с вашего адреса. Попробуйте позже");

        // брошенные (неподтверждённые) регистрации не должны навсегда занимать логин и номер
        var stale = await _accounts.ListAsync(
            a => a.Status == AccountStatus.PendingPhone && (a.Login == loginKey || a.Phone == phone), ct);
        if (stale.Count > 0)
        {
            foreach (var old in stale) _accounts.Remove(old);
            await _uow.SaveChangesAsync(ct);
        }

        if (await _accounts.FirstOrDefaultAsync(a => a.Login == loginKey || a.Phone == phone, ct) is not null)
            throw new ConflictException("Логин или номер телефона уже используются");

        var account = UserAccount.Register(fullName ?? "", loginKey, phone, _hasher.Hash(password!), _clock.GetUtcNow());
        _accounts.Add(account);
        _audit.Write("register", account.Id, $"ip={client.Masked}");
        await _uow.SaveChangesAsync(ct);

        return _otp.Issue(OtpPurpose.Registration, phone, account, client,
            code => $"Код подтверждения: {code}. Никому не сообщайте его.");
    }

    public async Task ConfirmRegistrationAsync(Guid challengeId, string? code, CancellationToken ct = default)
    {
        var accountId = _otp.Verify(challengeId, OtpPurpose.Registration, code);
        var account = await _accounts.FindAsync(accountId, ct);
        if (account is not { Status: AccountStatus.PendingPhone })
            throw new AuthenticationFailedException("Неверный или просроченный код");

        var customer = new Customer(account.FullName, account.Phone);     // профиль клиента для аренды
        _customers.Add(customer);
        account.Activate(customer.Id);
        _audit.Write("phone-confirmed", account.Id);
        await _uow.SaveChangesAsync(ct);
    }

    // ───────── вход ─────────

    public bool LoginNeedsCaptcha(string? login) => _throttle.Failures(Key(login)) >= _opt.FailuresBeforeCaptcha;

    public async Task<LoginResult> LoginAsync(string? login, string? password, ClientAddress client,
        CaptchaAnswer? captcha = null, CancellationToken ct = default)
    {
        var key = Key(login);
        // блокировка привязана к паре «логин + адрес клиента»: посторонний не может заблокировать чужой логин;
        // капча же требуется по самому логину, так что распределённый подбор тоже замедляется
        var lockKey = key + "|" + client.Key;
        if (!_limiter.TryAcquire($"login-client:{client.Key}", 30, TimeSpan.FromMinutes(5)))
            throw new TooManyRequestsException("Слишком много попыток входа. Попробуйте позже");
        if (_throttle.IsLocked(lockKey)) throw BadCredentials();
        if (LoginNeedsCaptcha(login)) RequireCaptcha(captcha);

        var account = key.Length == 0 ? null : await _accounts.FirstOrDefaultAsync(a => a.Login == key, ct);
        var input = password is { Length: > 0 and <= PasswordPolicy.MaxLength } ? password : null;

        // хеш считаем всегда (и для несуществующего логина), чтобы время ответа не выдавало разницу
        var hashOk = _hasher.Verify(input ?? "invalid-input", account?.PasswordHash ?? _decoy.Hash);
        if (!(hashOk && input is not null && account is { Status: AccountStatus.Active }))
            throw await FailLoginAsync(key, lockKey, account, client, ct);

        _throttle.Reset(key);
        _throttle.Reset(lockKey);
        if (_hasher.NeedsRehash(account.PasswordHash))
            account.ChangePasswordHash(_hasher.Hash(input));            // тихо обновляем устаревший хеш

        if (account.TwoFactorEnabled)
        {
            await _uow.SaveChangesAsync(ct);
            var challenge = _otp.Issue(OtpPurpose.Login2Fa, key, account, client, code => $"Код для входа: {code}");
            return new LoginResult(LoginStatus.NeedSecondFactor, ChallengeId: challenge);
        }

        _audit.Write("login", account.Id, $"ip={client.Masked}");
        await _uow.SaveChangesAsync(ct);
        return new LoginResult(LoginStatus.Success, await _sessions.CreateAsync(account, ct));
    }

    public async Task<SessionInfo> CompleteSecondFactorAsync(Guid challengeId, string? code, CancellationToken ct = default)
    {
        var accountId = _otp.Verify(challengeId, OtpPurpose.Login2Fa, code);
        var account = await _accounts.FindAsync(accountId, ct);
        if (account is not { Status: AccountStatus.Active }) throw BadCredentials();
        _audit.Write("login-2fa", account.Id);
        await _uow.SaveChangesAsync(ct);
        return await _sessions.CreateAsync(account, ct);
    }

    public async Task LogoutAsync(Guid sessionId, CancellationToken ct = default)
        => await _sessions.RevokeAsync(sessionId, ct);

    // ───────── сброс пароля: капча → SMS-код → одноразовый токен → новый пароль ─────────

    /// <summary>Ответ всегда одинаковый, есть такой аккаунт или нет.</summary>
    public async Task<Guid> RequestPasswordResetAsync(string? loginOrPhone, CaptchaAnswer? captcha,
        ClientAddress client, CancellationToken ct = default)
    {
        RequireCaptcha(captcha);
        // единый ключ лимитов: любая запись одного номера (+7…, 8…, 9…) даёт один и тот же ключ
        var phone = PhoneNumber.TryNormalize(loginOrPhone);
        var loginKey = Key(loginOrPhone);
        var limitKey = phone ?? loginKey;

        var account = loginKey.Length == 0 ? null : await _accounts.FirstOrDefaultAsync(a => a.Login == loginKey, ct);
        if (account is null && phone is not null)
            account = await _accounts.FirstOrDefaultAsync(a => a.Phone == phone, ct);
        if (account is { Status: not AccountStatus.Active }) account = null;

        _audit.Write("reset-requested", account?.Id);
        await _uow.SaveChangesAsync(ct);
        return _otp.Issue(OtpPurpose.PasswordReset, limitKey, account, client,
            code => $"Код для сброса пароля: {code}. Если это не вы — проигнорируйте SMS.");
    }

    public string ConfirmPasswordReset(Guid challengeId, string? code)
    {
        var accountId = _otp.Verify(challengeId, OtpPurpose.PasswordReset, code);
        return _resetTokens.Issue(accountId, _opt.ResetTokenTtl);
    }

    public async Task ResetPasswordAsync(string? token, string? newPassword, CancellationToken ct = default)
    {
        var accountId = _resetTokens.Peek(token)
                        ?? throw new AuthenticationFailedException("Сеанс восстановления недействителен или устарел");
        var account = await _accounts.FindAsync(accountId, ct)
                      ?? throw new AuthenticationFailedException("Сеанс восстановления недействителен");

        _policy.EnsureValid(newPassword, account.Login);               // при ошибке токен остаётся: можно поправить пароль
        _resetTokens.Consume(token!);                                  // одноразовый

        account.ChangePasswordHash(_hasher.Hash(newPassword!));
        await _sessions.RevokeAllAsync(account.Id, null, ct);          // старые сессии больше не действуют
        _throttle.Reset(account.Login);
        _audit.Write("password-reset", account.Id);
        await _uow.SaveChangesAsync(ct);
        _sms.Send(account.Phone, "Пароль вашего аккаунта изменён. Если это были не вы — свяжитесь с поддержкой.");
    }

    // ───────── сброс логина: напоминание и смена ─────────

    public async Task RemindLoginAsync(string? phoneRaw, CaptchaAnswer? captcha, ClientAddress client,
        CancellationToken ct = default)
    {
        RequireCaptcha(captcha);
        var phone = PhoneNumber.TryNormalize(phoneRaw);
        if (phone is null) return;                                     // интерфейс всегда отвечает «если номер есть…»

        var account = await _accounts.FirstOrDefaultAsync(a => a.Phone == phone, ct);
        var real = account is { Status: AccountStatus.Active };
        var hour = TimeSpan.FromHours(1);
        // как и у кодов (QA-13): общий потолок тратят только настоящие SMS, остальные лишь сверяются с ним
        var allowed = _limiter.TryAcquire($"remind:{phone}", 3, TimeSpan.FromMinutes(15))
                      && _limiter.TryAcquire($"remind-client:{client.Key}", 5, hour)
                      && (real ? _limiter.TryAcquire("remind-global", 100, hour) : !_limiter.IsExhausted("remind-global", 100, hour));
        if (!allowed) throw new TooManyRequestsException("Слишком много запросов. Попробуйте позже");

        if (account is { Status: AccountStatus.Active })
        {
            _sms.Send(account.Phone, $"Ваш логин: {account.Login}");
            _audit.Write("login-reminded", account.Id);
            await _uow.SaveChangesAsync(ct);
        }
    }

    public async Task ChangeLoginAsync(UserContext user, string? newLogin, string? currentPassword,
        CancellationToken ct = default)
    {
        var account = await ReauthenticateAsync(user, currentPassword, ct);
        var login = UserAccount.NormalizeLogin(newLogin);
        if (await _accounts.FirstOrDefaultAsync(a => a.Login == login && a.Id != account.Id, ct) is not null)
            throw new ConflictException("Этот логин уже занят");

        account.ChangeLogin(login);
        _audit.Write("login-changed", account.Id);
        await _uow.SaveChangesAsync(ct);
        _sms.Send(account.Phone, "Логин вашего аккаунта изменён.");
    }

    // ───────── управление своим аккаунтом ─────────

    public async Task ChangePasswordAsync(UserContext user, string? oldPassword, string? newPassword,
        CancellationToken ct = default)
    {
        var account = await ReauthenticateAsync(user, oldPassword, ct);
        _policy.EnsureValid(newPassword, account.Login);
        account.ChangePasswordHash(_hasher.Hash(newPassword!));
        await _sessions.RevokeAllAsync(account.Id, user.SessionId, ct);    // с остальных устройств выходим
        _audit.Write("password-changed", account.Id);
        await _uow.SaveChangesAsync(ct);
        _sms.Send(account.Phone, "Пароль вашего аккаунта изменён.");
    }

    public async Task SetTwoFactorAsync(UserContext user, bool enabled, string? currentPassword,
        CancellationToken ct = default)
    {
        var account = await ReauthenticateAsync(user, currentPassword, ct);
        account.SetTwoFactor(enabled);
        _audit.Write(enabled ? "2fa-on" : "2fa-off", account.Id);
        await _uow.SaveChangesAsync(ct);
    }

    public async Task RenameAsync(UserContext user, string? fullName, CancellationToken ct = default)
    {
        var account = await _accounts.FindAsync(user.AccountId, ct) ?? throw new AuthenticationFailedException("Сессия недействительна");
        account.Rename(fullName);
        if (account.CustomerId is { } cid && await _customers.FindAsync(cid, ct) is { } customer)
            customer.Rename(account.FullName);
        _audit.Write("name-changed", account.Id);
        await _uow.SaveChangesAsync(ct);
    }

    /// <summary>Удаление аккаунта владельцем: подтверждение паролем, нет активной поездки и долга.</summary>
    public async Task DeleteAccountAsync(UserContext user, string? currentPassword, ClientAddress client,
        CancellationToken ct = default)
    {
        var account = await ReauthenticateAsync(user, currentPassword, ct);
        if (account.CustomerId is { } cid)
        {
            if (await _rentals.FirstOrDefaultAsync(r => r.CustomerId == cid && r.FinishedAt == null, ct) is not null)
                throw new ConflictException("Сначала завершите поездку");
            var customer = await _customers.FindAsync(cid, ct);
            if (customer is { Debt.IsPositive: true })
                throw new ConflictException($"Сначала погасите задолженность {customer.Debt}");
            customer?.Anonymize();
        }
        var phone = account.Phone;
        account.Delete();
        await _sessions.RevokeAllAsync(account.Id, null, ct);
        _audit.Write("account-deleted", account.Id, $"ip={client.Masked}");   // необратимое действие: кто и откуда
        await _uow.SaveChangesAsync(ct);
        _sms.Send(phone, "Ваш аккаунт удалён, персональные данные стёрты.");
    }

    public async Task<ProfileDto> GetProfileAsync(UserContext user, CancellationToken ct = default)
    {
        var account = await _accounts.FindAsync(user.AccountId, ct)
                      ?? throw new AuthenticationFailedException("Сессия недействительна");
        Customer? customer = account.CustomerId is { } cid ? await _customers.FindAsync(cid, ct) : null;
        return new ProfileDto(account.Id, account.FullName, account.Login, account.Phone, account.Role.ToString(),
            account.TwoFactorEnabled, customer?.Balance.Amount, customer?.Debt.Amount);
    }

    // ───────── внутренние помощники ─────────

    private void RequireCaptcha(CaptchaAnswer? answer)
    {
        if (answer is null || !_captcha.Verify(answer.Id, answer.Text)) throw new CaptchaRequiredException();
    }

    /// <summary>Повторная проверка пароля перед опасными действиями, с ограничением частоты.</summary>
    private async Task<UserAccount> ReauthenticateAsync(UserContext user, string? password, CancellationToken ct)
    {
        var account = await _accounts.FindAsync(user.AccountId, ct)
                      ?? throw new AuthenticationFailedException("Сессия недействительна");
        if (!_limiter.TryAcquire($"reauth:{account.Id}", 5, TimeSpan.FromMinutes(15)))
            throw new TooManyRequestsException("Слишком много попыток. Попробуйте позже");
        if (string.IsNullOrEmpty(password) || password.Length > PasswordPolicy.MaxLength
                                           || !_hasher.Verify(password, account.PasswordHash))
            throw new AuthenticationFailedException("Неверный текущий пароль");
        return account;
    }

    private async Task<AppException> FailLoginAsync(string key, string lockKey, UserAccount? account,
        ClientAddress client, CancellationToken ct)
    {
        _throttle.Fail(key);
        _throttle.Fail(lockKey);
        if (account is not null)
        {
            _audit.Write("login-failed", account.Id, $"ip={client.Masked}");
            await _uow.SaveChangesAsync(ct);
        }
        return BadCredentials();
    }

    private static string Key(string? s) => (s ?? "").Trim().ToLowerInvariant();

    // одно сообщение на все случаи: неверный пароль, нет такого логина, блокировка
    private static AuthenticationFailedException BadCredentials()
        => new("Неверный логин или пароль, либо вход временно ограничен");
}
