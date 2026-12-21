using ScooterRental.Application.Accounts;
using ScooterRental.Application.Common;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Identity;
using Xunit;

namespace ScooterRental.Tests;

public class RegistrationTests
{
    private readonly Env _env = new();

    [Fact]
    public async Task Register_Confirm_And_Login_Work_End_To_End()
    {
        var login = await _env.RegisterCustomerAsync();
        var result = await _env.Accounts.LoginAsync(login, "correct-horse-battery", TestClients.C1);

        Assert.Equal(LoginStatus.Success, result.Status);
        Assert.NotNull(result.Session!.CustomerId);               // профиль клиента создан при подтверждении
        Assert.False(string.IsNullOrEmpty(result.Session.Token));
    }

    [Fact]
    public async Task Account_Is_Not_Usable_Before_Phone_Is_Confirmed()
    {
        await _env.Accounts.RegisterAsync("Иван Петров", "ivan_petrov", "correct-horse-battery",
            "+7 916 123-45-67", new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.C1);
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("password1234")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    public async Task Weak_Passwords_Are_Rejected(string password)
    {
        await Assert.ThrowsAsync<ValidationException>(() => _env.Accounts.RegisterAsync(
            "Иван Петров", "ivan_petrov", password, "+7 916 123-45-67", new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.C1));
    }

    [Fact]
    public async Task Password_Must_Not_Contain_Login()
    {
        await Assert.ThrowsAsync<ValidationException>(() => _env.Accounts.RegisterAsync(
            "Иван Петров", "ivan_petrov", "my-ivan_petrov-secret", "+7 916 123-45-67",
            new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.C1));
    }

    [Fact]
    public async Task Duplicate_Login_Or_Phone_Is_Rejected()
    {
        await _env.RegisterCustomerAsync();
        await Assert.ThrowsAsync<ConflictException>(() => _env.Accounts.RegisterAsync(
            "Другой", "ivan_petrov", "another-long-password", "+7 925 000-11-22",
            new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.C1));
        await Assert.ThrowsAsync<ConflictException>(() => _env.Accounts.RegisterAsync(
            "Другой", "someone_else", "another-long-password", "8 (916) 123-45-67",   // тот же номер, иная запись
            new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.C1));
    }

    [Fact]
    public async Task Abandoned_Registration_Does_Not_Block_The_Login_Forever()
    {
        await _env.Accounts.RegisterAsync("Иван", "ivan_petrov", "correct-horse-battery", "+7 916 123-45-67",
            new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.C1);               // код не подтвердили
        _env.Clock.Advance(TimeSpan.FromSeconds(61));                      // пауза между SMS на один номер
        await _env.RegisterCustomerAsync();                                // повторная регистрация проходит
    }

    [Fact]
    public async Task Registration_Requires_Valid_Captcha()
    {
        _env.Captcha.Strict = true;
        await Assert.ThrowsAsync<CaptchaRequiredException>(() => _env.Accounts.RegisterAsync(
            "Иван", "ivan_petrov", "correct-horse-battery", "+7 916 123-45-67", null, TestClients.C1));
    }

    [Fact]
    public async Task Registrations_Are_Limited_Per_Client()
    {
        for (var i = 0; i < 5; i++)
            await _env.Accounts.RegisterAsync("Иван", $"user_{i}", "correct-horse-battery", $"+7 916 000-00-0{i}",
                new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.Default);
        await Assert.ThrowsAsync<TooManyRequestsException>(() => _env.Accounts.RegisterAsync(
            "Иван", "user_9", "correct-horse-battery", "+7 916 000-00-09",
            new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.Default));
    }
}

public class OtpTests
{
    private readonly Env _env = new();

    private Task<Guid> StartRegistration() => _env.Accounts.RegisterAsync("Иван", "ivan_petrov",
        "correct-horse-battery", "+7 916 123-45-67", new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.C1);

    [Fact]
    public async Task Code_Burns_After_Three_Wrong_Attempts_Even_If_Fourth_Is_Right()
    {
        var challenge = await StartRegistration();
        var right = _env.Sms.LastCode();
        var wrong = right == "000000" ? "111111" : "000000";

        for (var i = 0; i < 3; i++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(() => _env.Accounts.ConfirmRegistrationAsync(challenge, wrong));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _env.Accounts.ConfirmRegistrationAsync(challenge, right));
    }

    [Fact]
    public async Task Code_Expires_After_Five_Minutes()
    {
        var challenge = await StartRegistration();
        var code = _env.Sms.LastCode();
        _env.Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _env.Accounts.ConfirmRegistrationAsync(challenge, code));
    }

    [Fact]
    public async Task Code_Is_Single_Use()
    {
        var challenge = await StartRegistration();
        var code = _env.Sms.LastCode();
        await _env.Accounts.ConfirmRegistrationAsync(challenge, code);
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _env.Accounts.ConfirmRegistrationAsync(challenge, code));
    }

    [Fact]
    public async Task Code_Is_Bound_To_Its_Purpose()
    {
        await _env.RegisterCustomerAsync();
        var reset = await _env.Accounts.RequestPasswordResetAsync("ivan_petrov", new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.Default);
        var code = _env.Sms.LastCode();
        // код сброса пароля нельзя использовать как код регистрации
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _env.Accounts.ConfirmRegistrationAsync(reset, code));
    }

    [Fact]
    public async Task Sms_Is_Not_Sent_Faster_Than_Cooldown()
    {
        await _env.RegisterCustomerAsync();
        var captcha = new CaptchaAnswer(Guid.NewGuid(), "x");
        await _env.Accounts.RequestPasswordResetAsync("ivan_petrov", captcha, TestClients.Default);
        await Assert.ThrowsAsync<TooManyRequestsException>(() => _env.Accounts.RequestPasswordResetAsync("ivan_petrov", captcha, TestClients.Default));
        _env.Clock.Advance(TimeSpan.FromSeconds(61));
        await _env.Accounts.RequestPasswordResetAsync("ivan_petrov", captcha, TestClients.Default);       // после паузы можно
    }

    [Fact]
    public async Task Sms_Limit_Per_Window_Is_Three()
    {
        await _env.RegisterCustomerAsync();
        var captcha = new CaptchaAnswer(Guid.NewGuid(), "x");
        for (var i = 0; i < 3; i++)
        {
            await _env.Accounts.RequestPasswordResetAsync("ivan_petrov", captcha, TestClients.Default);
            _env.Clock.Advance(TimeSpan.FromSeconds(61));
        }
        await Assert.ThrowsAsync<TooManyRequestsException>(() => _env.Accounts.RequestPasswordResetAsync("ivan_petrov", captcha, TestClients.Default));
    }
}

public class LoginTests
{
    private readonly Env _env = new();
    private static CaptchaAnswer Cap() => new(Guid.NewGuid(), "x");

    [Fact]
    public async Task Wrong_Password_And_Unknown_Login_Look_Identical()
    {
        await _env.RegisterCustomerAsync();
        var a = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "wrong-password-123", TestClients.C1));
        var b = await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("no_such_user", "wrong-password-123", TestClients.C1));
        Assert.Equal(a.Message, b.Message);
        Assert.Equal(a.Code, b.Code);
    }

    [Fact]
    public async Task Login_Is_Case_Insensitive_And_Trimmed()
    {
        await _env.RegisterCustomerAsync();
        var r = await _env.Accounts.LoginAsync("  Ivan_Petrov ", "correct-horse-battery", TestClients.C1);
        Assert.Equal(LoginStatus.Success, r.Status);
    }

    [Fact]
    public async Task Password_Literally_Equal_To_Internal_Placeholder_Does_Not_Bypass_Anything()
    {
        await _env.RegisterCustomerAsync();
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "", TestClients.C1));
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", null, TestClients.C1));
    }

    [Fact]
    public async Task Captcha_Is_Required_After_Three_Failures()
    {
        await _env.RegisterCustomerAsync();
        for (var i = 0; i < 3; i++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(
                () => _env.Accounts.LoginAsync("ivan_petrov", "wrong-password-123", TestClients.C1));

        _env.Captcha.Strict = true;
        await Assert.ThrowsAsync<CaptchaRequiredException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1));

        var challenge = _env.Captcha.Issue();
        var ok = await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1,
            new CaptchaAnswer(challenge.Id, "ok"));
        Assert.Equal(LoginStatus.Success, ok.Status);
    }

    [Fact]
    public async Task Five_Failures_Lock_Login_For_Fifteen_Minutes_Even_With_Right_Password()
    {
        await _env.RegisterCustomerAsync();
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(
                () => _env.Accounts.LoginAsync("ivan_petrov", "wrong-password-123", TestClients.C1, Cap()));

        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1, Cap()));

        _env.Clock.Advance(TimeSpan.FromMinutes(16));
        var r = await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1, Cap());
        Assert.Equal(LoginStatus.Success, r.Status);
    }

    [Fact]
    public async Task Lockout_Also_Works_For_Nonexistent_Logins()
    {
        // иначе по поведению блокировки можно было бы определить, существует ли логин
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(
                () => _env.Accounts.LoginAsync("ghost", "wrong-password-123", TestClients.C1, Cap()));
        Assert.True(_env.Get<LoginThrottle>().IsLocked("ghost|" + TestClients.C1.Key));
    }

    [Fact]
    public async Task Stranger_Cannot_Lock_Out_The_Real_User_From_Another_Address()
    {
        await _env.RegisterCustomerAsync();
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(
                () => _env.Accounts.LoginAsync("ivan_petrov", "wrong-password-123", TestClients.Attacker, Cap()));

        var r = await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.RealUser, Cap());
        Assert.Equal(LoginStatus.Success, r.Status);
    }

    [Fact]
    public async Task Successful_Login_Resets_Failure_Counter()
    {
        await _env.RegisterCustomerAsync();
        for (var i = 0; i < 2; i++)
            await Assert.ThrowsAsync<AuthenticationFailedException>(
                () => _env.Accounts.LoginAsync("ivan_petrov", "wrong-password-123", TestClients.C1));
        await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1);
        Assert.False(_env.Accounts.LoginNeedsCaptcha("ivan_petrov"));
    }

    [Fact]
    public async Task Blocked_Account_Cannot_Login_And_Its_Sessions_Die()
    {
        await _env.RegisterCustomerAsync();
        var session = (await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1)).Session!;
        var admin = await _env.CreateAdminAsync();

        await _env.Get<ScooterRental.Application.Admin.AdminService>().SetBlockedAsync(admin, session.AccountId, true);

        Assert.Null(await _env.Get<SessionService>().ValidateAsync(session.Token));
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1));
    }

    [Fact]
    public async Task Admin_Cannot_Be_Blocked()
    {
        var admin = await _env.CreateAdminAsync();
        await Assert.ThrowsAsync<ScooterRental.Domain.Common.DomainException>(
            () => _env.Get<ScooterRental.Application.Admin.AdminService>().SetBlockedAsync(admin, admin.AccountId, true));
    }

    [Fact]
    public async Task Weak_Hash_Is_Silently_Upgraded_On_Successful_Login()
    {
        await _env.RegisterCustomerAsync();
        var accounts = _env.Get<ScooterRental.Application.Abstractions.IRepository<UserAccount>>();
        var account = (await accounts.ListAsync()).Single();

        // имитируем старый хеш с меньшим числом итераций, чем требует текущая политика (1000)
        var weak = new ScooterRental.Infrastructure.Security.Pbkdf2PasswordHasher(iterations: 500);
        account.ChangePasswordHash(weak.Hash("correct-horse-battery"));
        Assert.StartsWith("pbkdf2-sha256$500$", account.PasswordHash);

        await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1);

        Assert.StartsWith("pbkdf2-sha256$1000$", account.PasswordHash);          // пересчитан без участия пользователя
    }
}

public class SessionTests
{
    private readonly Env _env = new();

    private async Task<SessionInfo> NewSession()
    {
        await _env.RegisterCustomerAsync();
        return (await _env.Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1)).Session!;
    }

    [Fact]
    public async Task Session_Is_Valid_And_Slides_With_Activity()
    {
        var s = await NewSession();
        var sessions = _env.Get<SessionService>();

        _env.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.NotNull(await sessions.ValidateAsync(s.Token));       // продлили ещё на 30 минут
        _env.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.NotNull(await sessions.ValidateAsync(s.Token));       // всего 40 минут, но простоя не было
    }

    [Fact]
    public async Task Idle_Session_Expires_After_Thirty_Minutes()
    {
        var s = await NewSession();
        _env.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Null(await _env.Get<SessionService>().ValidateAsync(s.Token));
    }

    [Fact]
    public async Task Session_Has_Absolute_Lifetime()
    {
        var s = await NewSession();
        var sessions = _env.Get<SessionService>();
        for (var i = 0; i < 26; i++)                                  // 26 × 29 мин > 12 ч: постоянная активность не вечна
        {
            _env.Clock.Advance(TimeSpan.FromMinutes(29));
            await sessions.ValidateAsync(s.Token);
        }
        Assert.Null(await sessions.ValidateAsync(s.Token));
    }

    [Fact]
    public async Task Logout_Kills_The_Session_Immediately()
    {
        var s = await NewSession();
        await _env.Accounts.LogoutAsync(s.SessionId);
        Assert.Null(await _env.Get<SessionService>().ValidateAsync(s.Token));
    }

    [Fact]
    public async Task Garbage_Tokens_Are_Rejected()
    {
        var sessions = _env.Get<SessionService>();
        Assert.Null(await sessions.ValidateAsync(null));
        Assert.Null(await sessions.ValidateAsync(""));
        Assert.Null(await sessions.ValidateAsync(new string('a', 500)));
        Assert.Null(await sessions.ValidateAsync("not-a-real-token"));
    }

    [Fact]
    public void Tokens_Are_Long_And_Unique()
    {
        var a = Tokens.NewToken();
        var b = Tokens.NewToken();
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 43);                                  // 256 бит в base64url
        Assert.DoesNotContain('+', a);
        Assert.DoesNotContain('/', a);
    }
}
