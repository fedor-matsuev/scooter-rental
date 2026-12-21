using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Accounts;
using ScooterRental.Application.Admin;
using ScooterRental.Application.Common;
using ScooterRental.Application.Rentals;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Identity;
using ScooterRental.Domain.Rentals;
using Xunit;

namespace ScooterRental.Tests;

/// <summary>Регрессионные тесты на дефекты, найденные при испытаниях стенда (QA-xx), и на удаление аккаунта.</summary>
public class QaRegressionTests
{
    private readonly Env _env = new();
    private AccountService Accounts => _env.Accounts;
    private static CaptchaAnswer Cap() => new(Guid.NewGuid(), "x");

    [Fact]
    public async Task QA05_Station_Names_Are_Unique_Regardless_Of_Case_And_Spaces()
    {
        var admin = await _env.CreateAdminAsync();
        var svc = _env.Get<AdminService>();
        await svc.AddStationAsync(admin, "Центр", 5);
        await Assert.ThrowsAsync<ConflictException>(() => svc.AddStationAsync(admin, "  центр ", 5));
        await Assert.ThrowsAsync<ConflictException>(() => svc.AddStationAsync(admin, "ЦЕНТР", 5));
    }

    [Fact]
    public async Task QA06_Typos_Do_Not_Consume_The_Hourly_Registration_Limit()
    {
        for (var i = 0; i < 8; i++)
            await Assert.ThrowsAsync<ValidationException>(() => Accounts.RegisterAsync("Иван", $"user_{i}", "short",
                $"+7 916 000-00-1{i}", Cap(), TestClients.Default));
        await Accounts.RegisterAsync("Иван", "user_ok", "correct-horse-battery", "+7 916 000-00-99", Cap(), TestClients.Default);
    }

    [Fact]
    public async Task QA07_Amount_Below_One_Kopeck_Is_A_Validation_Error()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        await Assert.ThrowsAsync<ValidationException>(() => _env.Get<WalletService>().TopUpAsync(user, 0.004m));
    }

    [Fact]
    public async Task Rename_Updates_Account_And_Customer_Profile()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        await Accounts.RenameAsync(user, "  Петров Иван Сергеевич ");
        Assert.Equal("Петров Иван Сергеевич", (await Accounts.GetProfileAsync(user)).FullName);
        Assert.Equal("Петров Иван Сергеевич", (await _env.Get<IRepository<Customer>>().FindAsync(user.CustomerId!.Value))!.FullName);
        await Assert.ThrowsAsync<DomainException>(() => Accounts.RenameAsync(user, "Я"));
    }

    [Fact]
    public async Task Deleted_Account_Is_Anonymized_Logged_Out_And_Cannot_Sign_In()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");

        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Accounts.DeleteAccountAsync(user, "wrong-password-123", TestClients.C1));
        await Accounts.DeleteAccountAsync(user, "correct-horse-battery", TestClients.C1);

        var account = (await _env.Get<IRepository<UserAccount>>().FindAsync(user.AccountId))!;
        Assert.Equal(AccountStatus.Deleted, account.Status);
        Assert.DoesNotContain("ivan", account.Login);
        Assert.DoesNotContain("916", account.Phone);
        Assert.Equal("Удалённый пользователь", account.FullName);
        var customer = (await _env.Get<IRepository<Customer>>().FindAsync(user.CustomerId!.Value))!;
        Assert.Equal("", customer.Phone);

        Assert.Null(await _env.Get<SessionService>().ValidateAsync("any"));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => Accounts.LoginAsync("ivan_petrov", "correct-horse-battery", TestClients.C1));
        Assert.Contains(_env.Sms.Sent, m => m.Text.Contains("удалён", StringComparison.Ordinal));
        var audit = await _env.Get<AdminService>().AuditAsync(await _env.CreateAdminAsync(), 50);
        Assert.Contains(audit, e => e.Action == "account-deleted" && e.Details == $"ip={TestClients.C1.Masked}");
    }

    [Fact]
    public async Task Phone_And_Login_Of_A_Deleted_Account_Can_Be_Registered_Again()
    {
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        await Accounts.DeleteAccountAsync(user, "correct-horse-battery", TestClients.C1);
        _env.Clock.Advance(TimeSpan.FromMinutes(20));                         // пауза и лимиты SMS на номер
        await _env.RegisterCustomerAsync();                                   // тот же логин и номер
        var again = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        Assert.NotEqual(user.AccountId, again.AccountId);
    }

    [Fact]
    public async Task Account_Cannot_Be_Deleted_During_A_Ride_Or_With_Debt()
    {
        var admin = await _env.CreateAdminAsync();
        var adm = _env.Get<AdminService>();
        var st = await adm.AddStationAsync(admin, "Центр", 5);
        var bike = await adm.AddVehicleAsync(admin, NewVehicleKind.Bicycle, "B-001", "Stels", st.Id, 7);
        await _env.RegisterCustomerAsync();
        var user = await _env.LoginAsync("ivan_petrov", "correct-horse-battery");
        await _env.Get<WalletService>().TopUpAsync(user, 120);
        var rentals = _env.Get<RentalService>();

        await rentals.StartAsync(user, bike);
        await Assert.ThrowsAsync<ConflictException>(() => Accounts.DeleteAccountAsync(user, "correct-horse-battery", TestClients.C1));

        _env.Clock.Advance(TimeSpan.FromMinutes(70));                         // 120 + 3 × 10 = 150 ₽ при балансе 120
        await rentals.FinishAsync(user, st.Id, 1);
        var e = await Assert.ThrowsAsync<ConflictException>(() => Accounts.DeleteAccountAsync(user, "correct-horse-battery", TestClients.C1));
        Assert.Contains("задолженность", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Admin_Account_Cannot_Be_Deleted()
    {
        var admin = await _env.CreateAdminAsync();
        await Assert.ThrowsAsync<DomainException>(() => Accounts.DeleteAccountAsync(admin, _env.AdminPassword, TestClients.C1));
    }
}
