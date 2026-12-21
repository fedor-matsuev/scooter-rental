using System.Security.Cryptography;
using System.Text;
using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Common;
using ScooterRental.Domain.Identity;

namespace ScooterRental.Application.Security;

public enum OtpPurpose { Registration, Login2Fa, PasswordReset }

public sealed class OtpOptions
{
    public TimeSpan Ttl { get; init; } = TimeSpan.FromMinutes(5);
    public int MaxAttempts { get; init; } = 3;
    public TimeSpan ResendCooldown { get; init; } = TimeSpan.FromSeconds(60);
    public int MaxSendsPerWindow { get; init; } = 3;
    public TimeSpan SendWindow { get; init; } = TimeSpan.FromMinutes(15);
    public int MaxSendsPerClientPerHour { get; init; } = 10;   // с одного адреса (IPv4 или сеть /64)
    public int MaxSendsGlobalPerHour { get; init; } = 200;     // потолок против «SMS-пампинга», свой у каждой цели
}

/// <summary>
/// Одноразовые SMS-коды: 6 цифр, срок жизни 5 минут, 3 попытки, лимиты на отправку.
/// В памяти хранится не код, а HMAC-SHA256(секрет, «идентификатор:код»).
/// </summary>
public sealed class OtpService
{
    private sealed class Challenge
    {
        public Guid Id;
        public OtpPurpose Purpose;
        public Guid AccountId;                       // Guid.Empty — «обманка» для несуществующего аккаунта
        public byte[] CodeHash = Array.Empty<byte>();
        public DateTimeOffset ExpiresAt;
        public int AttemptsLeft;
    }

    private readonly ISmsSender _sms;
    private readonly IRateLimiter _limiter;
    private readonly TimeProvider _clock;
    private readonly OtpOptions _opt;
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);
    private readonly Dictionary<Guid, Challenge> _challenges = new();
    private readonly object _lock = new();

    public OtpService(ISmsSender sms, IRateLimiter limiter, TimeProvider clock, OtpOptions? options = null)
    {
        _sms = sms;
        _limiter = limiter;
        _clock = clock;
        _opt = options ?? new OtpOptions();
    }

    /// <summary>
    /// account == null — «обманка»: снаружи всё выглядит так же, но SMS не уходит.
    /// Лимиты по limitKey (то, что ввёл пользователь) и по адресу клиента одинаковы для обоих случаев.
    /// Общий потолок расходуют только настоящие отправки (QA-13): иначе бот с запросами на выдуманные
    /// логины за минуты исчерпал бы его и оставил всех пользователей без SMS, включая вход с 2FA.
    /// «Обманка» лишь проверяет, не исчерпан ли потолок, чтобы и в этот момент ответы не различались.
    /// </summary>
    public Guid Issue(OtpPurpose purpose, string limitKey, UserAccount? account, ClientAddress client,
        Func<string, string> message)
    {
        var globalKey = $"otp-global:{purpose}";
        var hour = TimeSpan.FromHours(1);
        var allowed =
            _limiter.TryAcquire($"otp-cooldown:{purpose}:{limitKey}", 1, _opt.ResendCooldown)
            && _limiter.TryAcquire($"otp-send:{purpose}:{limitKey}", _opt.MaxSendsPerWindow, _opt.SendWindow)
            // код для входа просят только после верного пароля — его лимит по адресу не нужен и мешал бы офису за NAT
            && (purpose == OtpPurpose.Login2Fa
                || _limiter.TryAcquire($"otp-client:{client.Key}", _opt.MaxSendsPerClientPerHour, hour))
            && (account is not null
                ? _limiter.TryAcquire(globalKey, _opt.MaxSendsGlobalPerHour, hour)
                : !_limiter.IsExhausted(globalKey, _opt.MaxSendsGlobalPerHour, hour));
        if (!allowed) throw new TooManyRequestsException("Слишком частые запросы кода. Подождите немного");

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        var id = Guid.NewGuid();
        var now = _clock.GetUtcNow();
        lock (_lock)
        {
            foreach (var k in _challenges.Where(p => p.Value.ExpiresAt <= now).Select(p => p.Key).ToList())
                _challenges.Remove(k);
            _challenges[id] = new Challenge
            {
                Id = id,
                Purpose = purpose,
                AccountId = account?.Id ?? Guid.Empty,
                CodeHash = Hash(id, code),
                ExpiresAt = now + _opt.Ttl,
                AttemptsLeft = _opt.MaxAttempts
            };
        }

        if (account is not null) _sms.Send(account.Phone, message(code));
        return id;
    }

    /// <summary>Возвращает идентификатор аккаунта. На любую причину отказа — одно и то же сообщение.</summary>
    public Guid Verify(Guid challengeId, OtpPurpose purpose, string? code)
    {
        lock (_lock)
        {
            if (!_challenges.TryGetValue(challengeId, out var c) || c.Purpose != purpose
                || c.ExpiresAt <= _clock.GetUtcNow() || c.AttemptsLeft <= 0)
                throw Failure();

            c.AttemptsLeft--;
            var ok = c.AccountId != Guid.Empty && code is { Length: 6 }
                     && CryptographicOperations.FixedTimeEquals(Hash(c.Id, code), c.CodeHash);
            if (!ok)
            {
                if (c.AttemptsLeft == 0) _challenges.Remove(c.Id);   // код «сгорел»
                throw Failure();
            }

            _challenges.Remove(c.Id);                               // одноразовый
            return c.AccountId;
        }
    }

    private byte[] Hash(Guid id, string code)
        => HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes($"{id}:{code}"));

    private static AuthenticationFailedException Failure() => new("Неверный или просроченный код");
}
