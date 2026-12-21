using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Accounts;
using ScooterRental.Application.Common;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Fleet;
using ScooterRental.Domain.Identity;
using ScooterRental.Domain.Rentals;

namespace ScooterRental.Application.Admin;

public enum NewVehicleKind { Bicycle, ElectricScooter }

/// <summary>Сценарии администратора. Каждый метод начинается с проверки роли и пишет запись в журнал.</summary>
public sealed class AdminService
{
    private readonly IRepository<Station> _stations;
    private readonly IRepository<Vehicle> _vehicles;
    private readonly IRepository<Rental> _rentals;
    private readonly IRepository<UserAccount> _accounts;
    private readonly SessionService _sessions;
    private readonly AuditService _audit;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public AdminService(IRepository<Station> stations, IRepository<Vehicle> vehicles, IRepository<Rental> rentals,
        IRepository<UserAccount> accounts, SessionService sessions, AuditService audit, IUnitOfWork uow,
        TimeProvider clock)
    {
        _stations = stations; _vehicles = vehicles; _rentals = rentals; _accounts = accounts;
        _sessions = sessions; _audit = audit; _uow = uow; _clock = clock;
    }

    public async Task<StationDto> AddStationAsync(UserContext admin, string? name, int capacity, CancellationToken ct = default)
    {
        admin.RequireAdmin();
        var station = new Station(name ?? "", capacity);
        var key = station.Name.ToUpperInvariant();
#pragma warning disable CA1862, CA1304, CA1311 // EF Core переводит ToUpper() в SQL upper(); сравнение с StringComparison не транслируется
        if (await _stations.FirstOrDefaultAsync(s => s.Name.ToUpper() == key, ct) is not null)   // «центр» = «Центр» (QA-05)
#pragma warning restore CA1862, CA1304, CA1311
            throw new ConflictException("Станция с таким названием уже есть");
        _stations.Add(station);
        _audit.Write("station-added", admin.AccountId, station.Name);
        await _uow.SaveChangesAsync(ct);
        return new StationDto(station.Id, station.Name, station.Capacity, station.Occupied);
    }

    public async Task<Guid> AddVehicleAsync(UserContext admin, NewVehicleKind kind, string? code, string? model,
        Guid stationId, int gears, CancellationToken ct = default)
    {
        admin.RequireAdmin();
        var station = await _stations.FindAsync(stationId, ct) ?? throw new NotFoundException("Станция не найдена");
        Vehicle vehicle = kind == NewVehicleKind.Bicycle
            ? new Bicycle(code ?? "", model ?? "", stationId, gears)
            : new ElectricScooter(code ?? "", model ?? "", stationId);

        if (await _vehicles.FirstOrDefaultAsync(v => v.Code == vehicle.Code, ct) is not null)
            throw new ConflictException("Транспорт с таким инвентарным номером уже есть");

        station.Dock();                                     // бросит исключение, если мест нет
        _vehicles.Add(vehicle);
        _audit.Write("vehicle-added", admin.AccountId, vehicle.Code);
        await _uow.SaveChangesAsync(ct);
        return vehicle.Id;
    }

    public Task MaintenanceAsync(UserContext admin, Guid vehicleId, CancellationToken ct = default)
        => ChangeVehicleAsync(admin, vehicleId, "vehicle-maintenance", v => v.SendToMaintenance(), ct);

    public Task FinishMaintenanceAsync(UserContext admin, Guid vehicleId, CancellationToken ct = default)
        => ChangeVehicleAsync(admin, vehicleId, "vehicle-service-done", v => v.FinishMaintenance(), ct);

    public Task RechargeAsync(UserContext admin, Guid vehicleId, CancellationToken ct = default)
        => ChangeVehicleAsync(admin, vehicleId, "vehicle-recharged", v =>
        {
            if (v is not ElectricScooter s) throw new DomainException("Заряжать можно только электросамокаты");
            s.Recharge();
        }, ct);

    public async Task<IReadOnlyList<AccountDto>> AccountsAsync(UserContext admin, CancellationToken ct = default)
    {
        admin.RequireAdmin();
        return (await _accounts.ListAsync(null, ct)).OrderBy(a => a.Login)
            .Select(a => new AccountDto(a.Id, a.FullName, a.Login, PhoneNumber.Mask(a.Phone), a.Role.ToString(),
                a.Status.ToString())).ToList();
    }

    public async Task SetBlockedAsync(UserContext admin, Guid accountId, bool blocked, CancellationToken ct = default)
    {
        admin.RequireAdmin();
        var account = await _accounts.FindAsync(accountId, ct) ?? throw new NotFoundException("Аккаунт не найден");
        if (blocked)
        {
            account.Block();
            await _sessions.RevokeAllAsync(account.Id, null, ct);       // заблокированный выходит мгновенно
        }
        else account.Unblock();
        _audit.Write(blocked ? "account-blocked" : "account-unblocked", admin.AccountId, account.Login);
        await _uow.SaveChangesAsync(ct);
    }

    /// <summary>Выручка по видам транспорта за последние <paramref name="days"/> дней (1–365): отчёт не читает всю историю.</summary>
    public async Task<IReadOnlyList<RevenueRow>> RevenueAsync(UserContext admin, int days = 30, CancellationToken ct = default)
    {
        admin.RequireAdmin();
        var from = _clock.GetUtcNow().AddDays(-Math.Clamp(days, 1, 365));
        var finished = await _rentals.ListAsync(r => r.FinishedAt != null && r.FinishedAt >= from, ct);
        var ids = finished.Select(r => r.VehicleId).Distinct().ToList();
        var vehicles = (await _vehicles.ListAsync(v => ids.Contains(v.Id), ct)).ToDictionary(v => v.Id);

        return finished
            .Where(r => vehicles.ContainsKey(r.VehicleId))
            .GroupBy(r => vehicles[r.VehicleId].TypeName)
            .Select(g => new RevenueRow(g.Key, g.Count(), g.Sum(r => r.Cost!.Amount)))
            .OrderBy(r => r.Kind).ToList();
    }

    public async Task<IReadOnlyList<AuditDto>> AuditAsync(UserContext admin, int count, CancellationToken ct = default)
    {
        admin.RequireAdmin();
        var tail = await _audit.TailAsync(count, ct);
        // логин подставляется при чтении: в самом журнале хранится только идентификатор аккаунта
        var ids = tail.Where(e => e.AccountId != null).Select(e => e.AccountId!.Value).Distinct().ToList();
        var logins = (await _accounts.ListAsync(a => ids.Contains(a.Id), ct)).ToDictionary(a => a.Id, a => a.Login);
        return tail.Select(e => e with { Login = e.AccountId is { } id ? logins.GetValueOrDefault(id) : null }).ToList();
    }

    private async Task ChangeVehicleAsync(UserContext admin, Guid vehicleId, string action, Action<Vehicle> change,
        CancellationToken ct)
    {
        admin.RequireAdmin();
        var vehicle = await _vehicles.FindAsync(vehicleId, ct) ?? throw new NotFoundException("Транспорт не найден");
        change(vehicle);
        _audit.Write(action, admin.AccountId, vehicle.Code);
        await _uow.SaveChangesAsync(ct);
    }
}
