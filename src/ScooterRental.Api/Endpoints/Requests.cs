using ScooterRental.Application.Admin;
using ScooterRental.Application.Common;

namespace ScooterRental.Api.Endpoints;

// Входные модели (DTO). Лишние поля в JSON запрещены (UnmappedMemberHandling.Disallow): защита от mass assignment.

public sealed record RegisterRequest(string? FullName, string? Login, string? Password, string? Phone,
    Guid? CaptchaId, string? CaptchaText);

public sealed record ConfirmCodeRequest(Guid ChallengeId, string? Code);

public sealed record LoginRequest(string? Login, string? Password, Guid? CaptchaId, string? CaptchaText);

public sealed record ForgotRequest(string? LoginOrPhone, Guid? CaptchaId, string? CaptchaText);

public sealed record RemindRequest(string? Phone, Guid? CaptchaId, string? CaptchaText);

public sealed record ResetRequest(string? ResetToken, string? NewPassword);

public sealed record ChangeLoginRequest(string? NewLogin, string? Password);

public sealed record ChangePasswordRequest(string? OldPassword, string? NewPassword);

public sealed record TwoFactorRequest(bool Enabled, string? Password);

public sealed record RenameRequest(string? FullName);

public sealed record DeleteAccountRequest(string? Password);

public sealed record TopUpRequest(decimal Amount);

public sealed record StartRentalRequest(Guid VehicleId);

public sealed record FinishRentalRequest(Guid StationId, double DistanceKm);

public sealed record AddStationRequest(string? Name, int Capacity);

public sealed record AddVehicleRequest(NewVehicleKind Kind, string? Code, string? Model, Guid StationId, int Gears);

public sealed record BlockRequest(bool Blocked);

internal static class RequestHelpers
{
    public static CaptchaAnswer? Captcha(Guid? id, string? text) => id is null ? null : new CaptchaAnswer(id.Value, text);
}
