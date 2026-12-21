using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Common;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Identity;
using ScooterRental.Infrastructure.Security;
using Xunit;

namespace ScooterRental.Tests;

/// <summary>QA-13: запросы на выдуманные логины не должны оставлять настоящих пользователей без SMS.</summary>
public class SmsBudgetTests
{
    private readonly Env _env = new();
    private static CaptchaAnswer Cap() => new(Guid.NewGuid(), "x");
    private static ClientAddress Client(int i) => ClientAddress.Parse($"10.{i / 60000 % 250}.{i / 250 % 240}.{i % 250 + 1}");

    [Fact]
    public async Task Flood_Of_Resets_For_Unknown_Logins_Does_Not_Block_A_Real_User()
    {
        await _env.RegisterCustomerAsync();
        for (var i = 0; i < 400; i++)                                  // распределённый бот: 400 адресов, 400 выдуманных логинов
            await _env.Accounts.RequestPasswordResetAsync($"ghost_{i}", Cap(), Client(i));
        var before = _env.Sms.Sent.Count;

        await _env.Accounts.RequestPasswordResetAsync("ivan_petrov", Cap(), TestClients.RealUser);
        Assert.Equal(before + 1, _env.Sms.Sent.Count);
    }

    [Fact]
    public async Task Flood_Of_Login_Reminders_For_Unknown_Phones_Does_Not_Block_A_Real_User()
    {
        await _env.RegisterCustomerAsync();
        for (var i = 0; i < 300; i++)
            await _env.Accounts.RemindLoginAsync($"+7 900 {i:D3}-00-00", Cap(), Client(i));
        var before = _env.Sms.Sent.Count;

        await _env.Accounts.RemindLoginAsync("+7 916 123-45-67", Cap(), TestClients.RealUser);
        Assert.Equal(before + 1, _env.Sms.Sent.Count);
    }

    [Fact]
    public async Task One_Address_Gets_At_Most_Ten_Codes_Per_Hour()
    {
        for (var i = 0; i < 10; i++)
            await _env.Accounts.RequestPasswordResetAsync($"ghost_{i}", Cap(), TestClients.Attacker);
        await Assert.ThrowsAsync<TooManyRequestsException>(
            () => _env.Accounts.RequestPasswordResetAsync("ghost_10", Cap(), TestClients.Attacker));
        _env.Clock.Advance(TimeSpan.FromMinutes(61));
        await _env.Accounts.RequestPasswordResetAsync("ghost_10", Cap(), TestClients.Attacker);
    }

    [Fact]
    public void Exhausted_Budget_Looks_The_Same_For_Real_And_Decoy_And_Spares_Two_Factor_Login()
    {
        var limiter = new SlidingWindowRateLimiter(_env.Clock);
        var otp = new OtpService(new FakeSmsSender(), limiter, _env.Clock, new OtpOptions { MaxSendsGlobalPerHour = 3 });
        UserAccount Account(int i) => UserAccount.Register("Иван Петров", $"user_{i}", $"+7916000000{i}", "hash", _env.Clock.GetUtcNow());

        for (var i = 0; i < 3; i++) otp.Issue(OtpPurpose.PasswordReset, $"k{i}", Account(i), Client(i), c => c);
        // бюджет сброса исчерпан: настоящий запрос и «обманка» отвечают одинаково — 429
        Assert.Throws<TooManyRequestsException>(() => otp.Issue(OtpPurpose.PasswordReset, "k8", Account(8), Client(8), c => c));
        Assert.Throws<TooManyRequestsException>(() => otp.Issue(OtpPurpose.PasswordReset, "k9", null, Client(9), c => c));
        // у входа с 2FA свой бюджет
        otp.Issue(OtpPurpose.Login2Fa, "user_5", Account(5), Client(5), c => c);
    }

    [Fact]
    public void Limiter_Peek_Does_Not_Consume()
    {
        var limiter = new SlidingWindowRateLimiter(_env.Clock);
        var w = TimeSpan.FromMinutes(1);
        Assert.False(limiter.IsExhausted("k", 1, w));
        Assert.False(limiter.IsExhausted("k", 1, w));
        Assert.True(limiter.TryAcquire("k", 1, w));
        Assert.True(limiter.IsExhausted("k", 1, w));
        _env.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.False(limiter.IsExhausted("k", 1, w));
    }
}
