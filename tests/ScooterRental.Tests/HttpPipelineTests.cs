using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ScooterRental.Application.Abstractions;
using Xunit;

namespace ScooterRental.Tests;

/// <summary>
/// Сервер целиком в памяти (TestServer): настоящий конвейер ASP.NET Core — маршрутизация, заголовки, CSRF,
/// cookie, лимиты запросов, формат ошибок. Хранилище — в памяти, капча и SMS — тестовые двойники.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public FakeSmsSender Sms { get; } = new();

    static ApiFactory()
    {
        Environment.SetEnvironmentVariable("Storage__Provider", "InMemory");
        Environment.SetEnvironmentVariable("Admin__Password", "Pipeline-check-2026-qz");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");                       // проверяем то, что увидит пользователь
        builder.ConfigureTestServices(s =>
        {
            s.RemoveAll<ISmsSender>(); s.AddSingleton<ISmsSender>(Sms);
            s.RemoveAll<ICaptchaService>(); s.AddSingleton<ICaptchaService>(new FakeCaptcha());
        });
    }

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false,
    });
}

public class HttpPipelineTests : IDisposable
{
    private readonly ApiFactory _app = new();
    private readonly HttpClient _http;

    public HttpPipelineTests() => _http = _app.Browser();

    public void Dispose()
    {
        _http.Dispose();
        _app.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<string> CsrfAsync()
        => (await _http.GetFromJsonAsync<JsonElement>("/api/csrf")).GetProperty("token").GetString()!;

    private async Task<HttpResponseMessage> PostAsync(string url, string json, string contentType = "application/json")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, contentType) };
        req.Headers.Add("X-XSRF-TOKEN", await CsrfAsync());
        return await _http.SendAsync(req);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private async Task SignUpAndInAsync()
    {
        var reg = await PostAsync("/api/auth/register", """
            {"fullName":"Иван Петров","login":"ivan_http","phone":"+79161234567","password":"correct-horse-battery",
             "captchaId":"00000000-0000-0000-0000-000000000001","captchaText":"x"}
            """);
        Assert.Equal(HttpStatusCode.OK, reg.StatusCode);
        var challenge = (await JsonAsync(reg)).GetProperty("challengeId").GetString();
        var confirm = await PostAsync("/api/auth/register/confirm",
            JsonSerializer.Serialize(new { challengeId = challenge, code = _app.Sms.LastCode() }));
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        var login = await PostAsync("/api/auth/login", """{"login":"ivan_http","password":"correct-horse-battery"}""");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Security_Headers_Are_Sent()
    {
        var r = await _http.GetAsync("/api/csrf");
        Assert.Contains("default-src 'self'", r.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal("DENY", r.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", r.Headers.GetValues("Referrer-Policy").Single());
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Post_Without_Csrf_Token_Is_Rejected()
    {
        var r = await _http.PostAsync("/api/auth/login", new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("csrf", (await JsonAsync(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task QA04_Unknown_Api_Path_Returns_Json_404_Not_The_Spa_Page()
    {
        var r = await _http.GetAsync("/api/no-such-method");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("application/json", r.Content.Headers.ContentType?.MediaType);
        Assert.False(string.IsNullOrEmpty((await JsonAsync(r)).GetProperty("message").GetString()));
    }

    [Fact]
    public async Task QA04_Wrong_Content_Type_Returns_Json_415()
    {
        var r = await PostAsync("/api/auth/login", "{}", "text/plain");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, r.StatusCode);
        Assert.Equal("http_415", (await JsonAsync(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unknown_Json_Field_Is_Rejected()
    {
        var r = await PostAsync("/api/auth/login", """{"login":"a","password":"b","role":"Admin"}""");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Login_Sets_A_Hardened_Session_Cookie()
    {
        await SignUpAndInAsync();
        var r = await PostAsync("/api/auth/login", """{"login":"ivan_http","password":"correct-horse-battery"}""");
        var cookie = r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-sid=", StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("httponly", cookie, StringComparison.Ordinal);
        Assert.Contains("secure", cookie, StringComparison.Ordinal);
        Assert.Contains("samesite=strict", cookie, StringComparison.Ordinal);
        Assert.Contains("path=/", cookie, StringComparison.Ordinal);
        Assert.DoesNotContain("domain=", cookie, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"amount":"100"}""")]      // число строкой
    [InlineData("""{"amount":"NaN"}""")]
    [InlineData("""{"amount":1e400}""")]      // переполнение decimal
    [InlineData("""{"amount":""")]            // обрезанный JSON
    public async Task QA03_Malformed_Numbers_Are_Rejected(string body)
    {
        await SignUpAndInAsync();
        var r = await PostAsync("/api/wallet/topup", body);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var ok = await PostAsync("/api/wallet/topup", """{"amount":100}""");
        Assert.Equal(100m, (await JsonAsync(ok)).GetProperty("balance").GetDecimal());   // баланс не изменился до этого
    }

    [Fact]
    public async Task QA10_No_Active_Rental_Is_204()
    {
        await SignUpAndInAsync();
        var r = await _http.GetAsync("/api/rentals/active");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
    }

    [Fact]
    public async Task Anonymous_Gets_401_And_Customer_Gets_403_On_Admin_Api()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("/api/admin/audit")).StatusCode);
        await SignUpAndInAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.GetAsync("/api/admin/audit")).StatusCode);
    }

    [Fact]
    public async Task Openapi_Description_Is_Hidden_Outside_Development()
        => Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/openapi/v1.json")).StatusCode);

    [Fact]
    public async Task QA02_Rate_Limit_Answers_Json_With_Retry_After()
    {
        HttpResponseMessage last = null!;
        for (var i = 0; i < 61; i++) last = await _http.GetAsync("/api/captcha");
        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
        Assert.True(last.Headers.RetryAfter is not null, "нет заголовка Retry-After");
        Assert.Equal("too_many_requests", (await JsonAsync(last)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Health_And_Readiness()
    {
        Assert.Equal("ok", await _http.GetStringAsync("/healthz"));
        Assert.Equal("ready", await _http.GetStringAsync("/readyz"));
    }
}
