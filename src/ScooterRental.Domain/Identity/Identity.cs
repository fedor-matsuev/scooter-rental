using System.Text.RegularExpressions;
using ScooterRental.Domain.Common;

namespace ScooterRental.Domain.Identity;

public enum Role { Customer = 0, Admin = 1 }
public enum AccountStatus { PendingPhone = 0, Active = 1, Blocked = 2, Deleted = 3 }

/// <summary>Учётная запись пользователя (контекст «Идентификация и доступ»).</summary>
public sealed class UserAccount : AggregateRoot
{
    private static readonly Regex LoginRx = new("^[a-z0-9_]{3,32}$", RegexOptions.Compiled);

    private UserAccount() { }

    private UserAccount(string fullName, string login, string phone, string passwordHash, Role role,
        DateTimeOffset now)
    {
        FullName = fullName;
        Login = login;
        Phone = phone;
        PasswordHash = passwordHash;
        Role = role;
        CreatedAt = now;
    }

    public string FullName { get; private set; } = "";
    public string Login { get; private set; } = "";
    public string Phone { get; private set; } = "";
    public string PasswordHash { get; private set; } = "";
    public Role Role { get; private set; }
    public AccountStatus Status { get; private set; } = AccountStatus.PendingPhone;
    public bool TwoFactorEnabled { get; private set; }
    public Guid? CustomerId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static string NormalizeLogin(string? login)
    {
        var l = (login ?? "").Trim().ToLowerInvariant();
        if (!LoginRx.IsMatch(l)) throw new DomainException("Логин: 3–32 символа, латиница, цифры и _");
        return l;
    }

    public static UserAccount Register(string fullName, string login, string phone, string passwordHash,
        DateTimeOffset now)
    {
        var name = (fullName ?? "").Trim();
        if (name.Length is < 2 or > 100) throw new DomainException("Введите ФИО (2–100 символов)");
        return new UserAccount(name, NormalizeLogin(login), phone, passwordHash, Role.Customer, now);
    }

    public static UserAccount CreateAdmin(string login, string phone, string passwordHash, DateTimeOffset now)
    {
        var admin = new UserAccount("Администратор", NormalizeLogin(login), phone, passwordHash, Role.Admin, now);
        admin.Status = AccountStatus.Active;
        return admin;
    }

    public void Activate(Guid customerId)
    {
        if (Status != AccountStatus.PendingPhone) throw new DomainException("Аккаунт уже активирован");
        CustomerId = customerId;
        Status = AccountStatus.Active;
        Touch();
    }

    public void Block()
    {
        if (Role == Role.Admin) throw new DomainException("Администратора заблокировать нельзя");
        if (Status == AccountStatus.Active) { Status = AccountStatus.Blocked; Touch(); }
    }

    public void Unblock()
    {
        if (Status == AccountStatus.Blocked) { Status = AccountStatus.Active; Touch(); }
    }

    public void ChangeLogin(string newLogin)
    {
        Login = NormalizeLogin(newLogin);
        Touch();
    }

    public void ChangePasswordHash(string hash)
    {
        PasswordHash = hash;
        Touch();
    }

    public void SetTwoFactor(bool enabled)
    {
        TwoFactorEnabled = enabled;
        Touch();
    }

    public void Rename(string? fullName)
    {
        var name = (fullName ?? "").Trim();
        if (name.Length is < 2 or > 100) throw new DomainException("Введите ФИО (2–100 символов)");
        FullName = name;
        Touch();
    }

    /// <summary>
    /// Удаление по просьбе владельца (152-ФЗ, ст. 21): персональные данные стираются, а запись остаётся
    /// обезличенной, чтобы не ломать историю поездок и бухгалтерию. Войти в такой аккаунт невозможно.
    /// </summary>
    public void Delete()
    {
        if (Role == Role.Admin) throw new DomainException("Аккаунт администратора удалить нельзя");
        if (Status == AccountStatus.Deleted) throw new DomainException("Аккаунт уже удалён");
        var tag = Id.ToString("N");
        FullName = "Удалённый пользователь";
        Login = "deleted_" + tag[..24];                 // 32 символа, проходит правило логина
        Phone = "deleted:" + tag;                       // номер освобождается для новой регистрации
        PasswordHash = "!";                             // не является корректным хешем: проверка всегда ложна
        TwoFactorEnabled = false;
        Status = AccountStatus.Deleted;
        Touch();
    }
}

/// <summary>Серверная сессия. Cookie хранит только идентификатор; отзыв сессии мгновенный.</summary>
public sealed class UserSession : Entity
{
    private UserSession() { }

    public UserSession(Guid accountId, string tokenHash, DateTimeOffset now, TimeSpan idleTimeout)
    {
        AccountId = accountId;
        TokenHash = tokenHash;
        CreatedAt = now;
        ExpiresAt = now + idleTimeout;
    }

    public Guid AccountId { get; private set; }

    /// <summary>SHA-256 от случайного 256-битного токена из cookie. Сам токен нигде не хранится.</summary>
    public string TokenHash { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void Extend(DateTimeOffset now, TimeSpan idleTimeout) => ExpiresAt = now + idleTimeout;

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

/// <summary>Запись журнала событий безопасности. Пароли, токены и коды в журнал не попадают.</summary>
public sealed class AuditEntry : Entity
{
    private AuditEntry() { }

    public AuditEntry(DateTimeOffset at, string action, Guid? accountId, string? details)
    {
        At = at;
        Action = action;
        AccountId = accountId;
        Details = details is { Length: > 500 } ? details[..500] : details;
    }

    public DateTimeOffset At { get; private set; }
    public string Action { get; private set; } = "";
    public Guid? AccountId { get; private set; }
    public string? Details { get; private set; }
}
