using ScooterRental.Application.Accounts;
using ScooterRental.Application.Common;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Identity;
using Xunit;

namespace ScooterRental.Tests;

/// <summary>Адрес клиента: лимиты считаются по клиенту, в журнал попадает только усечённый IP.</summary>
public class ClientAddressPrivacyTests
{
    private readonly Env _env = new();

    private static CaptchaAnswer Cap() => new(Guid.NewGuid(), "x");

    [Fact]
    public async Task Registrations_Are_Counted_Per_Client_Not_Globally()
    {
        for (var i = 0; i < 5; i++)
            await _env.Accounts.RegisterAsync("Иван", $"user_{i}", "correct-horse-battery", $"+7 916 000-00-0{i}",
                new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.Default);

        // другой клиент не страдает из-за чужих регистраций
        await _env.Accounts.RegisterAsync("Анна", "anna_k", "correct-horse-battery", "+7 916 000-00-77",
            new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.RealUser);
    }

    [Fact]
    public async Task Audit_Stores_Only_Masked_Client_Address()
    {
        await _env.RegisterCustomerAsync();                                        // клиент 10.0.0.1
        await Assert.ThrowsAsync<AuthenticationFailedException>(                   // неудача тоже попадает в журнал
            () => _env.Accounts.LoginAsync("ivan_petrov", "wrong-password-123", TestClients.Attacker, Cap()));

        var admin = await _env.CreateAdminAsync();
        var log = await _env.Get<ScooterRental.Application.Admin.AdminService>().AuditAsync(admin, 100);

        Assert.Contains(log, e => e.Action == "register" && e.Details == "ip=10.0.0.0/24");
        Assert.Contains(log, e => e.Action == "login-failed" && e.Details == "ip=10.0.0.0/24");
        Assert.DoesNotContain(log, e => e.Details is not null && System.Text.RegularExpressions.Regex.IsMatch(
            e.Details, @"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.[1-9]\d*\b"));      // полного адреса нигде нет
    }
}
