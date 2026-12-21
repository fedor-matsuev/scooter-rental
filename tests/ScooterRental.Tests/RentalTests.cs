using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Admin;
using ScooterRental.Application.Common;
using ScooterRental.Application.Rentals;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Fleet;
using ScooterRental.Domain.Rentals;
using Xunit;

namespace ScooterRental.Tests;

/// <summary>Сценарии аренды целиком: администратор заводит парк, клиенты берут и сдают транспорт.</summary>
public class RentalScenarioTests
{
    private readonly Env _env = new();
    private UserContext _admin = default!;
    private StationDto _center = default!;
    private StationDto _campus = default!;
    private Guid _scooter;
    private Guid _bike;

    private AdminService Admin => _env.Get<AdminService>();
    private RentalService Rentals => _env.Get<RentalService>();
    private WalletService Wallet => _env.Get<WalletService>();

    private async Task SetUp()
    {
        _admin = await _env.CreateAdminAsync();
        _center = await Admin.AddStationAsync(_admin, "Центр", 5);
        _campus = await Admin.AddStationAsync(_admin, "МАДИ", 1);
        _scooter = await Admin.AddVehicleAsync(_admin, NewVehicleKind.ElectricScooter, "S-001", "Xiaomi", _center.Id, 0);
        _bike = await Admin.AddVehicleAsync(_admin, NewVehicleKind.Bicycle, "B-001", "Stels", _center.Id, 21);
    }

    private async Task<UserContext> NewCustomer(string login = "ivan_petrov", string phone = "+7 916 123-45-67",
        decimal topUp = 500)
    {
        await _env.RegisterCustomerAsync(login, phone);
        var ctx = await _env.LoginAsync(login, "correct-horse-battery");
        if (topUp > 0) await Wallet.TopUpAsync(ctx, topUp);
        return ctx;
    }

    private async Task<Vehicle> VehicleAsync(Guid id)
        => (await _env.Get<IRepository<Vehicle>>().FindAsync(id))!;

    private async Task<Station> StationAsync(Guid id)
        => (await _env.Get<IRepository<Station>>().FindAsync(id))!;

    private async Task<Customer> CustomerEntity(UserContext ctx)
        => (await _env.Get<IRepository<Customer>>().FindAsync(ctx.CustomerId!.Value))!;

    [Fact]
    public async Task Full_Ride_Charges_By_Tariff_And_Updates_Vehicle_And_Stations()
    {
        await SetUp();
        var user = await NewCustomer();

        await Rentals.StartAsync(user, _scooter);
        Assert.Equal(VehicleStatus.Rented, (await VehicleAsync(_scooter)).Status);
        Assert.Equal(1, (await StationAsync(_center.Id)).Occupied);               // из двух остался один

        _env.Clock.Advance(TimeSpan.FromMinutes(10));
        var done = await Rentals.FinishAsync(user, _campus.Id, 3);

        Assert.Equal(120m, done.Cost);                                            // 30 + 9 × 10
        var customer = await CustomerEntity(user);
        Assert.Equal(380m, customer.Balance.Amount);
        Assert.Equal(0m, customer.Debt.Amount);

        var scooter = (ElectricScooter)await VehicleAsync(_scooter);
        Assert.Equal(88, scooter.ChargePercent);                                  // 3 км × 4 %
        Assert.Equal(_campus.Id, scooter.StationId);
        Assert.Equal(1, (await StationAsync(_campus.Id)).Occupied);
    }

    [Fact]
    public async Task Customer_Without_Enough_Money_Cannot_Start()
    {
        await SetUp();
        var user = await NewCustomer(topUp: 10);
        await Assert.ThrowsAsync<DomainException>(() => Rentals.StartAsync(user, _scooter));
        Assert.Equal(VehicleStatus.Available, (await VehicleAsync(_scooter)).Status);   // ничего не изменилось
    }

    [Fact]
    public async Task One_Active_Rental_Per_Customer()
    {
        await SetUp();
        var user = await NewCustomer();
        await Rentals.StartAsync(user, _scooter);
        await Assert.ThrowsAsync<ConflictException>(() => Rentals.StartAsync(user, _bike));
    }

    [Fact]
    public async Task Vehicle_Cannot_Be_Rented_By_Two_People()
    {
        await SetUp();
        var first = await NewCustomer();
        var second = await NewCustomer("anna_k", "+7 925 000-11-22");
        await Rentals.StartAsync(first, _scooter);
        await Assert.ThrowsAsync<ConflictException>(() => Rentals.StartAsync(second, _scooter));
    }

    [Fact]
    public async Task Finish_At_A_Full_Station_Is_Refused_And_Changes_Nothing()
    {
        await SetUp();
        var other = await Admin.AddVehicleAsync(_admin, NewVehicleKind.Bicycle, "B-002", "Stels", _campus.Id, 21);
        var user = await NewCustomer();
        await Rentals.StartAsync(user, _bike);
        _env.Clock.Advance(TimeSpan.FromMinutes(30));

        await Assert.ThrowsAsync<ConflictException>(() => Rentals.FinishAsync(user, _campus.Id, 2));   // «МАДИ» занята

        Assert.NotNull(await Rentals.ActiveAsync(user));                                              // аренда идёт
        Assert.Equal(VehicleStatus.Rented, (await VehicleAsync(_bike)).Status);
        Assert.Equal(500m, (await CustomerEntity(user)).Balance.Amount);                              // деньги не списаны
        Assert.Equal(VehicleStatus.Available, (await VehicleAsync(other)).Status);
    }

    [Theory]
    [InlineData(-1.0)]
    [InlineData(500.0)]
    [InlineData(double.NaN)]
    public async Task Absurd_Distance_Is_Refused_And_Changes_Nothing(double km)
    {
        await SetUp();
        var user = await NewCustomer();
        await Rentals.StartAsync(user, _scooter);
        await Assert.ThrowsAsync<DomainException>(() => Rentals.FinishAsync(user, _campus.Id, km));
        Assert.NotNull(await Rentals.ActiveAsync(user));
        Assert.Equal(VehicleStatus.Rented, (await VehicleAsync(_scooter)).Status);
    }

    [Fact]
    public async Task Unpaid_Part_Of_The_Ride_Becomes_Debt_And_Blocks_Next_Rental()
    {
        await SetUp();
        var user = await NewCustomer(topUp: 150);
        await Rentals.StartAsync(user, _scooter);
        _env.Clock.Advance(TimeSpan.FromMinutes(30));                              // 30 + 9 × 30 = 300
        await Rentals.FinishAsync(user, _center.Id, 1);

        var c = await CustomerEntity(user);
        Assert.Equal(0m, c.Balance.Amount);
        Assert.Equal(150m, c.Debt.Amount);
        await Assert.ThrowsAsync<DomainException>(() => Rentals.StartAsync(user, _bike));

        await Wallet.TopUpAsync(user, 400);                                        // 150 гасит долг, 250 остаётся
        Assert.Equal(250m, (await CustomerEntity(user)).Balance.Amount);
        await Rentals.StartAsync(user, _bike);
    }

    [Fact]
    public async Task Long_Ride_Sends_Scooter_To_Charge_And_Hides_It_From_Rental()
    {
        await SetUp();
        var user = await NewCustomer();
        await Rentals.StartAsync(user, _scooter);
        _env.Clock.Advance(TimeSpan.FromMinutes(60));
        await Rentals.FinishAsync(user, _center.Id, 22);

        var fleet = await _env.Get<FleetQueries>().VehiclesAsync();
        var s = fleet.Single(v => v.Id == _scooter);
        Assert.Equal("Maintenance", s.Status);
        Assert.Equal(12, s.ChargePercent);

        var second = await NewCustomer("anna_k", "+7 925 000-11-22");
        await Assert.ThrowsAsync<ConflictException>(() => Rentals.StartAsync(second, _scooter));

        await Admin.RechargeAsync(_admin, _scooter);
        await Rentals.StartAsync(second, _scooter);                                // после зарядки снова доступен
    }

    [Fact]
    public async Task Finishing_Without_Active_Rental_Is_A_Clean_Error()
    {
        await SetUp();
        var user = await NewCustomer();
        await Assert.ThrowsAsync<NotFoundException>(() => Rentals.FinishAsync(user, _center.Id, 1));
    }

    [Fact]
    public async Task Admin_Without_Customer_Profile_Cannot_Rent()
    {
        await SetUp();
        await Assert.ThrowsAsync<ForbiddenException>(() => Rentals.StartAsync(_admin, _scooter));
    }

    [Fact]
    public async Task History_Shows_Own_Rentals_Only_Newest_First()
    {
        await SetUp();
        var a = await NewCustomer();
        var b = await NewCustomer("anna_k", "+7 925 000-11-22");

        await Rentals.StartAsync(a, _scooter);
        _env.Clock.Advance(TimeSpan.FromMinutes(5));
        await Rentals.FinishAsync(a, _center.Id, 1);
        _env.Clock.Advance(TimeSpan.FromMinutes(1));
        await Rentals.StartAsync(a, _bike);
        _env.Clock.Advance(TimeSpan.FromMinutes(5));
        await Rentals.FinishAsync(a, _center.Id, 1);
        await Rentals.StartAsync(b, _scooter);

        var history = await Rentals.HistoryAsync(a);
        Assert.Equal(2, history.Count);
        Assert.True(history[0].StartedAt > history[1].StartedAt);
        Assert.Single(await Rentals.HistoryAsync(b));
    }

    [Fact]
    public async Task Revenue_Report_Groups_By_Vehicle_Kind()
    {
        await SetUp();
        var user = await NewCustomer(topUp: 2000);

        await Rentals.StartAsync(user, _scooter);
        _env.Clock.Advance(TimeSpan.FromMinutes(10));
        await Rentals.FinishAsync(user, _center.Id, 1);                            // 120
        await Rentals.StartAsync(user, _bike);
        _env.Clock.Advance(TimeSpan.FromMinutes(20));
        await Rentals.FinishAsync(user, _center.Id, 1);                            // 120

        var report = await Admin.RevenueAsync(_admin);
        Assert.Equal(2, report.Count);
        Assert.Equal(120m, report.Single(r => r.Kind == "Электросамокат").Revenue);
        Assert.Equal(120m, report.Single(r => r.Kind == "Велосипед").Revenue);
    }

    [Fact]
    public async Task Only_Admin_Can_Use_Admin_Operations()
    {
        await SetUp();
        var user = await NewCustomer();
        await Assert.ThrowsAsync<ForbiddenException>(() => Admin.AddStationAsync(user, "Новая", 5));
        await Assert.ThrowsAsync<ForbiddenException>(() => Admin.RevenueAsync(user));
        await Assert.ThrowsAsync<ForbiddenException>(() => Admin.AuditAsync(user, 10));
        await Assert.ThrowsAsync<ForbiddenException>(() => Admin.AccountsAsync(user));
        await Assert.ThrowsAsync<ForbiddenException>(() => Admin.MaintenanceAsync(user, _scooter));
    }

    [Fact]
    public async Task Cannot_Add_Vehicle_To_A_Full_Station_Or_With_Duplicate_Code()
    {
        await SetUp();
        await Admin.AddVehicleAsync(_admin, NewVehicleKind.Bicycle, "B-010", "X", _campus.Id, 7);   // вместимость 1
        await Assert.ThrowsAsync<DomainException>(
            () => Admin.AddVehicleAsync(_admin, NewVehicleKind.Bicycle, "B-011", "X", _campus.Id, 7));
        await Assert.ThrowsAsync<ConflictException>(
            () => Admin.AddVehicleAsync(_admin, NewVehicleKind.Bicycle, "b-001", "X", _center.Id, 7));  // код нормализуется
    }

    [Fact]
    public async Task Top_Up_Is_Limited()
    {
        await SetUp();
        var user = await NewCustomer(topUp: 0);
        await Assert.ThrowsAsync<ValidationException>(() => Wallet.TopUpAsync(user, 0));
        await Assert.ThrowsAsync<ValidationException>(() => Wallet.TopUpAsync(user, -10));
        await Assert.ThrowsAsync<ValidationException>(() => Wallet.TopUpAsync(user, 50_001));
        await Wallet.TopUpAsync(user, 50_000);
    }

    [Fact]
    public async Task Domain_Events_Are_Logged_By_Observer()
    {
        await SetUp();
        var user = await NewCustomer();
        await Rentals.StartAsync(user, _scooter);
        await Rentals.FinishAsync(user, _center.Id, 1);

        var log = await Admin.AuditAsync(_admin, 100);
        Assert.Contains(log, e => e.Action == "rental-started");
        Assert.Contains(log, e => e.Action == "rental-finished");
    }

    [Fact]
    public async Task Revenue_Report_Covers_Only_The_Requested_Window()
    {
        await SetUp();
        var user = await NewCustomer(topUp: 2000);
        await Rentals.StartAsync(user, _scooter);
        _env.Clock.Advance(TimeSpan.FromMinutes(10));
        await Rentals.FinishAsync(user, _center.Id, 1);

        Assert.Single(await Admin.RevenueAsync(_admin));                           // за последние 30 дней — есть
        _env.Clock.Advance(TimeSpan.FromDays(40));
        Assert.Empty(await Admin.RevenueAsync(_admin));                            // через 40 дней — вышла из окна
        Assert.Single(await Admin.RevenueAsync(_admin, days: 90));                 // а в окне 90 дней — снова видна
    }

    [Fact]
    public async Task Top_Up_Is_Refused_When_No_Payment_Gateway_Is_Connected()
    {
        await SetUp();
        var user = await NewCustomer(topUp: 0);
        var wallet = new ScooterRental.Application.Rentals.WalletService(
            _env.Get<IRepository<ScooterRental.Domain.Rentals.Customer>>(), _env.Get<ScooterRental.Application.Accounts.AuditService>(),
            _env.Get<IUnitOfWork>(), new ScooterRental.Application.Rentals.WalletOptions(false));
        await Assert.ThrowsAsync<ConflictException>(() => wallet.TopUpAsync(user, 100));
    }

    [Fact]
    public async Task Implausible_Distance_Is_Rejected_And_Nothing_Changes()
    {
        await SetUp();
        var user = await NewCustomer();
        await Rentals.StartAsync(user, _scooter);
        _env.Clock.Advance(TimeSpan.FromMinutes(6));                               // за 6 минут на самокате — не больше 3,5 км

        await Assert.ThrowsAsync<DomainException>(() => Rentals.FinishAsync(user, _center.Id, 20));

        Assert.NotNull(await Rentals.ActiveAsync(user));                           // аренда осталась активной
        Assert.Equal(VehicleStatus.Rented, (await VehicleAsync(_scooter)).Status);
        await Rentals.FinishAsync(user, _center.Id, 2);                            // реалистичное значение проходит
    }

    [Fact]
    public async Task Audit_Shows_Who_Rented_And_Who_Topped_Up()
    {
        await SetUp();
        var user = await NewCustomer();                                            // логин ivan_petrov
        await Rentals.StartAsync(user, _scooter);
        await Rentals.FinishAsync(user, _center.Id, 0.1);

        var log = await Admin.AuditAsync(_admin, 100);
        Assert.All(log.Where(e => e.Action is "rental-started" or "rental-finished" or "top-up"),
            e => Assert.Equal("ivan_petrov", e.Login));
    }
}
