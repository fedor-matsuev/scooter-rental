using ScooterRental.Domain.Identity;

namespace ScooterRental.Application.Common;

/// <summary>Контекст текущего пользователя, собранный из cookie-сессии.</summary>
public sealed record UserContext(Guid AccountId, Role Role, Guid? CustomerId, Guid SessionId)
{
    public void RequireAdmin()
    {
        if (Role != Role.Admin) throw new ForbiddenException();
    }

    public Guid RequireCustomerId()
        => CustomerId ?? throw new ForbiddenException("Для этого действия нужен профиль клиента");
}

public sealed record ProfileDto(Guid AccountId, string FullName, string Login, string Phone, string Role,
    bool TwoFactorEnabled, decimal? Balance, decimal? Debt);

public sealed record VehicleDto(Guid Id, string Code, string Model, string Kind, string Status,
    int? ChargePercent, Guid? StationId, string? StationName);

public sealed record StationDto(Guid Id, string Name, int Capacity, int Occupied);

public sealed record RentalDto(Guid Id, Guid VehicleId, string VehicleName, string TariffName,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, double? DistanceKm, decimal? Cost);

public sealed record RevenueRow(string Kind, int Rides, decimal Revenue);

public sealed record AccountDto(Guid Id, string FullName, string Login, string Phone, string Role, string Status);

/// <summary>Запись журнала для администратора: кто (логин), что и когда сделал.</summary>
public sealed record AuditDto(DateTimeOffset At, string Action, Guid? AccountId, string? Login, string? Details);

public sealed record CaptchaAnswer(Guid Id, string? Text);

public enum LoginStatus { Success, NeedSecondFactor }

/// <summary>Token заполнен только в момент создания сессии (его кладут в cookie); при проверке он null.</summary>
public sealed record SessionInfo(Guid SessionId, Guid AccountId, Role Role, Guid? CustomerId,
    DateTimeOffset ExpiresAt, string? Token = null);

public sealed record LoginResult(LoginStatus Status, SessionInfo? Session = null, Guid? ChallengeId = null);
