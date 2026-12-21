using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.RateLimiting;
using ScooterRental.Api.Security;
using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Accounts;
using static ScooterRental.Api.Endpoints.RequestHelpers;

namespace ScooterRental.Api.Endpoints;

public static class AuthEndpoints
{
    private static void SetSession(HttpContext ctx, string token)
        => ctx.Response.Cookies.Append(SessionAuthHandler.CookieName, token, new CookieOptions
        {
            HttpOnly = true,                        // недоступна JavaScript → кража через XSS не сработает
            Secure = true,                          // только по HTTPS
            SameSite = SameSiteMode.Strict,         // не отправляется со сторонних сайтов
            Path = "/",
            IsEssential = true,
        });

    private static void ClearSession(HttpContext ctx)
        => ctx.Response.Cookies.Delete(SessionAuthHandler.CookieName,
            new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/" });

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // ── служебные ──
        var misc = app.MapGroup("/api").RequireRateLimiting("auth");

        misc.MapGet("/csrf", (HttpContext ctx, IAntiforgery af) =>
            Results.Ok(new { token = af.GetAndStoreTokens(ctx).RequestToken }));

        misc.MapGet("/captcha", (ICaptchaService captcha) =>
        {
            var c = captcha.Issue();
            return Results.Ok(new { id = c.Id, image = c.ImageDataUri });
        });

        // ── публичные сценарии ──
        var g = app.MapGroup("/api/auth").RequireRateLimiting("auth");

        g.MapPost("/register", async (RegisterRequest r, AccountService svc, HttpContext ctx) =>
        {
            var challenge = await svc.RegisterAsync(r.FullName, r.Login, r.Password, r.Phone,
                Captcha(r.CaptchaId, r.CaptchaText), ctx.GetClientAddress(), ctx.RequestAborted);
            return Results.Ok(new { challengeId = challenge });
        });

        g.MapPost("/register/confirm", async (ConfirmCodeRequest r, AccountService svc, HttpContext ctx) =>
        {
            await svc.ConfirmRegistrationAsync(r.ChallengeId, r.Code, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        g.MapPost("/login", async (LoginRequest r, AccountService svc, HttpContext ctx) =>
        {
            var res = await svc.LoginAsync(r.Login, r.Password, ctx.GetClientAddress(),
                Captcha(r.CaptchaId, r.CaptchaText), ctx.RequestAborted);
            if (res.Session?.Token is { } token) SetSession(ctx, token);
            return Results.Ok(new { status = res.Status.ToString(), challengeId = res.ChallengeId });
        });

        g.MapPost("/2fa", async (ConfirmCodeRequest r, AccountService svc, HttpContext ctx) =>
        {
            var session = await svc.CompleteSecondFactorAsync(r.ChallengeId, r.Code, ctx.RequestAborted);
            SetSession(ctx, session.Token!);
            return Results.Ok(new { ok = true });
        });

        g.MapPost("/password/forgot", async (ForgotRequest r, AccountService svc, HttpContext ctx) =>
        {
            // ответ одинаков для существующего и несуществующего аккаунта
            var challenge = await svc.RequestPasswordResetAsync(r.LoginOrPhone, Captcha(r.CaptchaId, r.CaptchaText), ctx.GetClientAddress(),
                ctx.RequestAborted);
            return Results.Ok(new { challengeId = challenge });
        });

        g.MapPost("/password/verify", (ConfirmCodeRequest r, AccountService svc) =>
            Results.Ok(new { resetToken = svc.ConfirmPasswordReset(r.ChallengeId, r.Code) }));

        g.MapPost("/password/reset", async (ResetRequest r, AccountService svc, HttpContext ctx) =>
        {
            await svc.ResetPasswordAsync(r.ResetToken, r.NewPassword, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        g.MapPost("/login/remind", async (RemindRequest r, AccountService svc, HttpContext ctx) =>
        {
            await svc.RemindLoginAsync(r.Phone, Captcha(r.CaptchaId, r.CaptchaText), ctx.GetClientAddress(), ctx.RequestAborted);
            return Results.Ok(new { ok = true });       // всегда одинаково: номер в базе или нет — не раскрываем
        });

        // ── для вошедших ──
        var me = app.MapGroup("/api").RequireAuthorization();

        me.MapPost("/auth/logout", async (HttpContext ctx, AccountService svc) =>
        {
            await svc.LogoutAsync(ctx.User.ToContext().SessionId, ctx.RequestAborted);
            ClearSession(ctx);
            return Results.Ok(new { ok = true });
        });

        me.MapGet("/me", async (HttpContext ctx, AccountService svc)
            => Results.Ok(await svc.GetProfileAsync(ctx.User.ToContext(), ctx.RequestAborted)));

        me.MapPost("/me/login", async (ChangeLoginRequest r, HttpContext ctx, AccountService svc) =>
        {
            await svc.ChangeLoginAsync(ctx.User.ToContext(), r.NewLogin, r.Password, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        me.MapPost("/me/password", async (ChangePasswordRequest r, HttpContext ctx, AccountService svc) =>
        {
            await svc.ChangePasswordAsync(ctx.User.ToContext(), r.OldPassword, r.NewPassword, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        me.MapPost("/me/name", async (RenameRequest r, HttpContext ctx, AccountService svc) =>
        {
            await svc.RenameAsync(ctx.User.ToContext(), r.FullName, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        me.MapPost("/me/delete", async (DeleteAccountRequest r, HttpContext ctx, AccountService svc) =>
        {
            await svc.DeleteAccountAsync(ctx.User.ToContext(), r.Password, ctx.GetClientAddress(), ctx.RequestAborted);
            ClearSession(ctx);
            return Results.Ok(new { ok = true });
        });

        me.MapPost("/me/2fa", async (TwoFactorRequest r, HttpContext ctx, AccountService svc) =>
        {
            await svc.SetTwoFactorAsync(ctx.User.ToContext(), r.Enabled, r.Password, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });
    }
}
