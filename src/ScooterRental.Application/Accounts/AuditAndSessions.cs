using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Common;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Identity;

namespace ScooterRental.Application.Accounts;

public sealed class AuditService
{
    private readonly IRepository<AuditEntry> _entries;
    private readonly TimeProvider _clock;

    public AuditService(IRepository<AuditEntry> entries, TimeProvider clock)
    {
        _entries = entries;
        _clock = clock;
    }

    /// <summary>Добавляет запись в текущую единицу работы; сохраняет её вызывающий сценарий.</summary>
    public void Write(string action, Guid? accountId = null, string? details = null)
        => _entries.Add(new AuditEntry(_clock.GetUtcNow(), action, accountId, details));

    public async Task<IReadOnlyList<AuditDto>> TailAsync(int count, CancellationToken ct = default)
    {
        var list = await _entries.ListLatestAsync(e => e.At, Math.Clamp(count, 1, 200), null, ct);
        return list.Select(e => new AuditDto(e.At, e.Action, e.AccountId, null, e.Details)).ToList();
    }
}

public sealed class AccountOptions
{
    public int FailuresBeforeCaptcha { get; init; } = 3;
    public int LockoutAfterFailures { get; init; } = 5;
    public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan ResetTokenTtl { get; init; } = TimeSpan.FromMinutes(15);
    public TimeSpan SessionIdleTimeout { get; init; } = TimeSpan.FromMinutes(30);
    public TimeSpan SessionAbsoluteLifetime { get; init; } = TimeSpan.FromHours(12);
}

/// <summary>
/// Серверные сессии. В cookie лежит только идентификатор сессии; блокировка аккаунта,
/// выход и смена пароля отзывают сессии немедленно (ASVS: V3 «Управление сессиями»).
/// </summary>
public sealed class SessionService
{
    private readonly IRepository<UserSession> _sessions;
    private readonly IRepository<UserAccount> _accounts;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly AccountOptions _opt;

    public SessionService(IRepository<UserSession> sessions, IRepository<UserAccount> accounts,
        IUnitOfWork uow, TimeProvider clock, AccountOptions options)
    {
        _sessions = sessions;
        _accounts = accounts;
        _uow = uow;
        _clock = clock;
        _opt = options;
    }

    public async Task<SessionInfo> CreateAsync(UserAccount account, CancellationToken ct = default)
    {
        var token = Tokens.NewToken();                                  // 256 бит из криптографического ГСЧ
        var session = new UserSession(account.Id, Tokens.Hash(token), _clock.GetUtcNow(), _opt.SessionIdleTimeout);
        _sessions.Add(session);
        await _uow.SaveChangesAsync(ct);
        return new SessionInfo(session.Id, account.Id, account.Role, account.CustomerId, session.ExpiresAt, token);
    }

    /// <summary>Проверяет сессию на каждом запросе; «скользящее» окно продлевается не чаще раза в минуту.</summary>
    public async Task<SessionInfo?> ValidateAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = Tokens.Hash(token);
        var session = await _sessions.FirstOrDefaultAsync(s => s.TokenHash == hash, ct);
        var now = _clock.GetUtcNow();
        if (session is null || !session.IsActive(now)) return null;

        if (now - session.CreatedAt > _opt.SessionAbsoluteLifetime)
        {
            session.Revoke(now);
            await _uow.SaveChangesAsync(ct);
            return null;
        }

        var account = await _accounts.FindAsync(session.AccountId, ct);
        if (account is null || account.Status != AccountStatus.Active) return null;

        if (session.ExpiresAt - now < _opt.SessionIdleTimeout - TimeSpan.FromMinutes(1))
        {
            session.Extend(now, _opt.SessionIdleTimeout);
            await _uow.SaveChangesAsync(ct);
        }
        return new SessionInfo(session.Id, account.Id, account.Role, account.CustomerId, session.ExpiresAt);
    }

    public async Task RevokeAsync(Guid sessionId, CancellationToken ct = default)
    {
        var session = await _sessions.FindAsync(sessionId, ct);
        if (session is null) return;
        session.Revoke(_clock.GetUtcNow());
        await _uow.SaveChangesAsync(ct);
    }

    /// <summary>Отзывает все сессии аккаунта (кроме указанной). Сохраняет вызывающий сценарий.</summary>
    public async Task RevokeAllAsync(Guid accountId, Guid? exceptSessionId, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var active = await _sessions.ListAsync(s => s.AccountId == accountId && s.RevokedAt == null, ct);
        foreach (var s in active.Where(s => s.Id != exceptSessionId)) s.Revoke(now);
    }
}
