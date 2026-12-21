using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ScooterRental.Api.Endpoints;
using ScooterRental.Api.Health;
using ScooterRental.Api.Security;
using ScooterRental.Application;
using ScooterRental.Infrastructure;
using ScooterRental.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// ───────── Kestrel: слушаем ТОЛЬКО localhost по HTTPS ─────────
builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = 64 * 1024;                   // JSON-запросы маленькие; защита от больших тел
    k.ListenLocalhost(7080, l => l.UseHttps());                // сертификат: dotnet dev-certs https --trust
});

// ───────── сервисы ─────────
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApplication();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;   // запрет лишних полей
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;                     // "100" и "NaN" — не числа (QA-03)
});

// SPA-маршруты не должны перехватывать адреса API: иначе неизвестный /api/... получил бы страницу интерфейса
builder.Services.Configure<RouteOptions>(o => o.ConstraintMap["notapi"] = typeof(NotApiRouteConstraint));

// готовность = база отвечает на запрос не дольше 3 с; пул соединений открывается без обращения к серверу,
// поэтому проверяем настоящим запросом, а не открытием соединения (QA-08)
builder.Services.AddSingleton(sp => new ReadinessProbe(async ct =>
{
    await using var scope = sp.CreateAsyncScope();
    var db = scope.ServiceProvider.GetService<AppDbContext>();      // в режиме InMemory базы нет — готовность безусловна
    if (db is null) return true;
    await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
    return true;
}, TimeSpan.FromSeconds(3), TimeProvider.System));

builder.Services.AddAuthentication(SessionAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthHandler>(SessionAuthHandler.SchemeName, null);
builder.Services.AddAuthorization(o => o.AddPolicy("Admin", p => p.RequireRole("Admin")));

builder.Services.AddAntiforgery(o =>
{
    o.HeaderName = "X-XSRF-TOKEN";
    o.Cookie.Name = "__Host-xsrf";
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.HttpOnly = true;
});

builder.Services.AddOpenApi();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();

static string Ip(HttpContext ctx) => ctx.GetClientAddress().Key;

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // отказ лимитера — в том же формате, что и остальные ошибки, и с подсказкой, когда повторить (QA-02)
    o.OnRejected = async (ctx, ct) =>
    {
        var retry = ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromMinutes(1);
        ctx.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        await ctx.HttpContext.Response.WriteAsJsonAsync(
            new { code = "too_many_requests", message = "Слишком много запросов. Повторите немного позже" }, ct);
    };
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(Ip(ctx), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = 600, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("auth", ctx =>
        RateLimitPartition.GetFixedWindowLimiter("auth:" + Ip(ctx), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var app = builder.Build();

// ───────── режим «только инициализировать БД»: dotnet run --project … -- Database:InitOnly=true ─────────
var inMemory = string.Equals(app.Configuration["Storage:Provider"], "InMemory", StringComparison.OrdinalIgnoreCase);
if (app.Configuration.GetValue<bool>("Database:InitOnly"))
{
    if (inMemory) Console.WriteLine("Storage:Provider=InMemory — инициализировать нечего.");
    else
    {
        await DatabaseInitializer.MigrateAsync(app.Configuration);
        await DatabaseInitializer.SeedAsync(app.Services, app.Configuration);
        Console.WriteLine("База данных готова.");
    }
    return;
}
if (inMemory) await DatabaseInitializer.SeedAsync(app.Services, app.Configuration);   // в памяти каждый запуск с чистого листа

// ───────── конвейер запроса (порядок важен) ─────────
app.UseExceptionHandler();

// ответы API без тела (404, 405, 415, …) получают единый JSON-формат ошибки (QA-04)
app.UseStatusCodePages(async ctx =>
{
    var http = ctx.HttpContext;
    if (!http.Request.Path.StartsWithSegments("/api") || http.Response.HasStarted) return;
    var message = http.Response.StatusCode switch
    {
        StatusCodes.Status404NotFound => "Нет такого метода",
        StatusCodes.Status405MethodNotAllowed => "Метод не поддерживается для этого адреса",
        StatusCodes.Status413PayloadTooLarge => "Слишком большой запрос",
        StatusCodes.Status415UnsupportedMediaType => "Ожидается JSON (Content-Type: application/json)",
        StatusCodes.Status429TooManyRequests => "Слишком много запросов. Повторите немного позже",
        _ => "Некорректный запрос",
    };
    await http.Response.WriteAsJsonAsync(new { code = "http_" + http.Response.StatusCode, message });
});
if (!app.Environment.IsDevelopment()) app.UseHsts();

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Content-Security-Policy"] =
        "default-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    h["Cross-Origin-Resource-Policy"] = "same-origin";
    if (ctx.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();            // собранный интерфейс (папка wwwroot) отдаётся с того же origin, что и API
app.UseRouting();
app.UseRateLimiter();            // после UseRouting: иначе политики на конечных точках не применяются
app.UseAuthentication();

// защита от CSRF для всех изменяющих запросов к API: токен в заголовке + cookie, привязанные к пользователю
app.Use(async (ctx, next) =>
{
    var m = ctx.Request.Method;
    if (ctx.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(m) && !HttpMethods.IsHead(m)
        && !HttpMethods.IsOptions(m))
    {
        try
        {
            await ctx.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(ctx);
        }
        catch (AntiforgeryValidationException)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            await ctx.Response.WriteAsJsonAsync(new { code = "csrf", message = "Недействительный CSRF-токен. Обновите страницу" });
            return;
        }
    }
    await next();
});

app.UseAuthorization();

// проверки живости и готовности для мониторинга: без данных о системе в ответе
app.MapGet("/healthz", () => Results.Text("ok"));
app.MapGet("/readyz", async (ReadinessProbe probe, CancellationToken ct) =>
    await probe.IsReadyAsync(ct) ? Results.Text("ready") : Results.StatusCode(StatusCodes.Status503ServiceUnavailable));

// схема API (OpenAPI 3) — только при разработке: в рабочей среде карту API наружу не публикуем
if (app.Environment.IsDevelopment()) app.MapOpenApi("/openapi/v1.json");

app.MapAuthEndpoints();
app.MapRentalEndpoints();
app.MapAdminEndpoints();

// всё, что не API и не файл, — страница интерфейса (маршруты Vue Router); неизвестный /api/... получает 404 в JSON
app.MapFallbackToFile("{**path:notapi:nonfile}", "index.html");

app.Run();

/// <summary>Ограничение маршрута: путь не начинается с api/, openapi/, healthz, readyz.</summary>
internal sealed class NotApiRouteConstraint : IRouteConstraint
{
    private static readonly string[] Reserved = { "api", "openapi", "healthz", "readyz" };

    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values,
        RouteDirection routeDirection)
    {
        var path = values.TryGetValue(routeKey, out var v) ? v?.ToString() ?? "" : "";
        var first = path.Split('/', 2)[0];
        return !Reserved.Any(r => string.Equals(r, first, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Нужен тестам уровня HTTP (WebApplicationFactory).</summary>
public partial class Program;
