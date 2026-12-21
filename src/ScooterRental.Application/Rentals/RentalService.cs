using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Accounts;
using ScooterRental.Application.Common;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Fleet;
using ScooterRental.Domain.Rentals;
using ScooterRental.Domain.Tariffs;

namespace ScooterRental.Application.Rentals;

/// <summary>
/// Сценарии аренды. Сервис только оркестрирует: проверяет предусловия, вызывает методы агрегатов
/// и сохраняет результат одной транзакцией. Бизнес-правила живут в доменном слое.
/// </summary>
public sealed class RentalService
{
    private readonly IRepository<Customer> _customers;
    private readonly IRepository<Vehicle> _vehicles;
    private readonly IRepository<Station> _stations;
    private readonly IRepository<Rental> _rentals;
    private readonly ITariffCatalog _tariffs;
    private readonly IDomainEventDispatcher _events;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;

    public RentalService(IRepository<Customer> customers, IRepository<Vehicle> vehicles,
        IRepository<Station> stations, IRepository<Rental> rentals, ITariffCatalog tariffs,
        IDomainEventDispatcher events, IUnitOfWork uow, TimeProvider clock)
    {
        _customers = customers; _vehicles = vehicles; _stations = stations; _rentals = rentals;
        _tariffs = tariffs; _events = events; _uow = uow; _clock = clock;
    }

    public async Task<RentalDto> StartAsync(UserContext user, Guid vehicleId, CancellationToken ct = default)
    {
        var customerId = user.RequireCustomerId();
        var customer = await _customers.FindAsync(customerId, ct) ?? throw new NotFoundException("Клиент не найден");

        if (await _rentals.FirstOrDefaultAsync(r => r.CustomerId == customerId && r.FinishedAt == null, ct) is not null)
            throw new ConflictException("У вас уже есть активная аренда");

        var vehicle = await _vehicles.FindAsync(vehicleId, ct) ?? throw new NotFoundException("Транспорт не найден");
        var tariff = _tariffs.ForVehicle(vehicle);
        customer.EnsureCanRent(tariff.MinimumBalance);

        var station = vehicle.StationId is { } sid ? await _stations.FindAsync(sid, ct) : null;
        if (station is null || !vehicle.CanBeRented) throw new ConflictException($"Транспорт {vehicle.Code} сейчас недоступен");

        vehicle.Take();
        station.Undock();
        var rental = Rental.Begin(customerId, vehicle.Id, tariff.Code, _clock.GetUtcNow());
        _rentals.Add(rental);

        await _events.DispatchAsync(rental, ct);
        await _uow.SaveChangesAsync(ct);                       // одна транзакция: транспорт, станция, аренда
        return ToDto(rental, vehicle, tariff);
    }

    public async Task<RentalDto> FinishAsync(UserContext user, Guid stationId, double distanceKm,
        CancellationToken ct = default)
    {
        var customerId = user.RequireCustomerId();
        var rental = await _rentals.FirstOrDefaultAsync(r => r.CustomerId == customerId && r.FinishedAt == null, ct)
                     ?? throw new NotFoundException("Активной аренды нет");
        var customer = await _customers.FindAsync(customerId, ct) ?? throw new NotFoundException("Клиент не найден");
        var vehicle = await _vehicles.FindAsync(rental.VehicleId, ct) ?? throw new NotFoundException("Транспорт не найден");
        var station = await _stations.FindAsync(stationId, ct) ?? throw new NotFoundException("Станция не найдена");
        var tariff = _tariffs.ByCode(rental.TariffCode);

        // сначала все проверки, потом изменения: при ошибке ничего не остаётся в «полуизменённом» виде
        if (!station.HasFreeSlot) throw new ConflictException($"На станции «{station.Name}» нет свободных мест");
        var distance = new Distance(distanceKm);
        var now = _clock.GetUtcNow();
        vehicle.EnsurePlausibleRide(distance, now - rental.StartedAt);

        rental.Finish(now, station.Id, distance, tariff);
        vehicle.Return(station.Id, distance);
        station.Dock();
        customer.Charge(rental.Cost!);

        await _events.DispatchAsync(rental, ct);
        await _uow.SaveChangesAsync(ct);
        return ToDto(rental, vehicle, tariff);
    }

    public async Task<RentalDto?> ActiveAsync(UserContext user, CancellationToken ct = default)
    {
        var customerId = user.RequireCustomerId();
        var rental = await _rentals.FirstOrDefaultAsync(r => r.CustomerId == customerId && r.FinishedAt == null, ct);
        if (rental is null) return null;
        var vehicle = await _vehicles.FindAsync(rental.VehicleId, ct);
        return vehicle is null ? null : ToDto(rental, vehicle, _tariffs.ByCode(rental.TariffCode));
    }

    public async Task<IReadOnlyList<RentalDto>> HistoryAsync(UserContext user, CancellationToken ct = default)
    {
        var customerId = user.RequireCustomerId();
        var rentals = await _rentals.ListLatestAsync(r => r.StartedAt, 50, r => r.CustomerId == customerId, ct);
        var ids = rentals.Select(r => r.VehicleId).Distinct().ToList();
        var vehicles = (await _vehicles.ListAsync(v => ids.Contains(v.Id), ct)).ToDictionary(v => v.Id);
        return rentals.Select(r => ToDto(r, vehicles.GetValueOrDefault(r.VehicleId), _tariffs.ByCode(r.TariffCode))).ToList();
    }

    private static RentalDto ToDto(Rental r, Vehicle? v, ITariff tariff)
        => new(r.Id, r.VehicleId, v?.DisplayName ?? "—", tariff.Name, r.StartedAt, r.FinishedAt, r.DistanceKm,
            r.Cost?.Amount);
}

/// <summary>Кошелёк клиента: пополнение баланса (платёжный шлюз в проекте заменён заглушкой).</summary>
public sealed record WalletOptions(bool DemoTopUp);

public sealed class WalletService
{
    public static readonly Money MaxTopUp = Money.Rub(50_000);

    private readonly IRepository<Customer> _customers;
    private readonly AuditService _audit;
    private readonly IUnitOfWork _uow;
    private readonly bool _demoTopUp;

    public WalletService(IRepository<Customer> customers, AuditService audit, IUnitOfWork uow,
        WalletOptions? options = null)
    {
        _customers = customers; _audit = audit; _uow = uow;
        _demoTopUp = options?.DemoTopUp ?? true;
    }

    public async Task<ProfileBalance> TopUpAsync(UserContext user, decimal amount, CancellationToken ct = default)
    {
        // без подключённого платёжного шлюза деньги «из воздуха» разрешены только в демонстрационном режиме
        if (!_demoTopUp) throw new ConflictException("Пополнение баланса недоступно: платёжный шлюз не подключён");
        var customer = await _customers.FindAsync(user.RequireCustomerId(), ct)
                       ?? throw new NotFoundException("Клиент не найден");
        if (decimal.Round(amount, 2) <= 0 || amount > MaxTopUp.Amount)          // 0,004 ₽ после округления — ноль (QA-07)
            throw new ValidationException($"Сумма пополнения: от 1 до {MaxTopUp.Amount:0} ₽");
        customer.TopUp(Money.Rub(amount));
        _audit.Write("top-up", user.AccountId, $"{amount:0.00}");
        await _uow.SaveChangesAsync(ct);
        return new ProfileBalance(customer.Balance.Amount, customer.Debt.Amount);
    }
}

public sealed record ProfileBalance(decimal Balance, decimal Debt);
