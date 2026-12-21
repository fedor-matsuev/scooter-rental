using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using ScooterRental.Application.Accounts;
using ScooterRental.Application.Common;
using ScooterRental.Domain.Identity;

namespace ScooterRental.Api.Security;

/// <summary>
/// Аутентификация по серверной сессии. В cookie лежит случайный токен; на каждом запросе
/// сессия проверяется в хранилище, поэтому блокировка и выход действуют мгновенно.
/// </summary>
public sealed class SessionAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "Session";
    public const string CookieName = "__Host-sid";      // префикс __Host-: только Secure, Path=/, без Domain

    private readonly SessionService _sessions;

    public SessionAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder, SessionService sessions) : base(options, logger, encoder)
        => _sessions = sessions;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrEmpty(token))
            return AuthenticateResult.NoResult();

        var info = await _sessions.ValidateAsync(token, Context.RequestAborted);
        if (info is null) return AuthenticateResult.Fail("Сессия недействительна");

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, info.AccountId.ToString()),
            new(ClaimTypes.Role, info.Role.ToString()),
            new("sid", info.SessionId.ToString()),
        };
        if (info.CustomerId is { } cid) claims.Add(new Claim("customer", cid.ToString()));

        var identity = new ClaimsIdentity(claims, SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        await Response.WriteAsJsonAsync(new { code = "unauthenticated", message = "Войдите в аккаунт" });
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        await Response.WriteAsJsonAsync(new { code = "forbidden", message = "Недостаточно прав" });
    }
}

public static class PrincipalExtensions
{
    public static UserContext ToContext(this ClaimsPrincipal user)
    {
        var accountId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var role = Enum.Parse<Role>(user.FindFirstValue(ClaimTypes.Role)!);
        Guid? customerId = Guid.TryParse(user.FindFirstValue("customer"), out var c) ? c : null;
        var sessionId = Guid.Parse(user.FindFirstValue("sid")!);
        return new UserContext(accountId, role, customerId, sessionId);
    }
}
