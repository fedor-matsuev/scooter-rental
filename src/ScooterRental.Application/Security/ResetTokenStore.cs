namespace ScooterRental.Application.Security;

/// <summary>
/// Токены сброса пароля: одноразовые, короткоживущие, в хранилище — только хеш.
/// У одного аккаунта действует только последний выданный токен.
/// </summary>
public sealed class ResetTokenStore
{
    private readonly Dictionary<string, (Guid AccountId, DateTimeOffset Expires)> _tokens = new();
    private readonly object _lock = new();
    private readonly TimeProvider _clock;

    public ResetTokenStore(TimeProvider clock) => _clock = clock;

    public string Issue(Guid accountId, TimeSpan ttl)
    {
        var token = Tokens.NewToken();
        var now = _clock.GetUtcNow();
        lock (_lock)
        {
            foreach (var k in _tokens.Where(p => p.Value.AccountId == accountId || p.Value.Expires <= now)
                         .Select(p => p.Key).ToList())
                _tokens.Remove(k);
            _tokens[Tokens.Hash(token)] = (accountId, now + ttl);
        }
        return token;
    }

    /// <summary>Идентификатор аккаунта, если токен действителен; иначе null. Токен не расходуется.</summary>
    public Guid? Peek(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        lock (_lock)
        {
            if (_tokens.TryGetValue(Tokens.Hash(token), out var e) && e.Expires > _clock.GetUtcNow())
                return e.AccountId;
            return null;
        }
    }

    public void Consume(string token)
    {
        lock (_lock) _tokens.Remove(Tokens.Hash(token));
    }
}

/// <summary>Заглушка для «холостой» проверки пароля несуществующего логина (одинаковое время ответа).</summary>
public sealed class LoginDecoy
{
    public LoginDecoy(Abstractions.IPasswordHasher hasher) => Hash = hasher.Hash(Tokens.NewToken());
    public string Hash { get; }
}
