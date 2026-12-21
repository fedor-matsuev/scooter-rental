using ScooterRental.Domain.Common;

namespace ScooterRental.Domain.Fleet;

public enum VehicleStatus { Available = 0, Rented = 1, Maintenance = 2 }
public enum VehicleKind { Bicycle = 0, ElectricScooter = 1 }

/// <summary>
/// Абстрактный транспорт. Наследники переопределяют правила аренды (полиморфизм),
/// а сервис аренды работает только с этим типом и не знает о конкретных видах.
/// </summary>
public abstract class Vehicle : AggregateRoot
{
    protected Vehicle() { }                               // для ORM

    protected Vehicle(string code, string model, Guid stationId)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 20)
            throw new DomainException("Инвентарный номер: 1–20 символов");
        if (string.IsNullOrWhiteSpace(model) || model.Trim().Length > 60)
            throw new DomainException("Модель: 1–60 символов");
        Code = code.Trim().ToUpperInvariant();
        Model = model.Trim();
        StationId = stationId;
    }

    public string Code { get; private set; } = "";
    public string Model { get; private set; } = "";
    public VehicleStatus Status { get; private set; } = VehicleStatus.Available;

    /// <summary>Станция, на которой стоит транспорт; null, пока он в аренде.</summary>
    public Guid? StationId { get; private set; }

    public abstract VehicleKind Kind { get; }
    public abstract string TypeName { get; }

    /// <summary>Предельная реалистичная скорость; по ней отсекаются нереальные значения пройденного пути.</summary>
    public abstract double MaxSpeedKmh { get; }

    /// <summary>Расстояние не может превышать путь на максимальной скорости за время поездки (+1 км допуск на погрешность).</summary>
    public void EnsurePlausibleRide(Distance ride, TimeSpan duration)
    {
        var limit = MaxSpeedKmh * Math.Max(0, duration.TotalHours) + 1.0;
        if (ride.Km > limit)
            throw new DomainException("Указанное расстояние нереалистично для времени поездки. Проверьте данные");
    }

    /// <summary>Можно ли сейчас взять в аренду. Наследники добавляют свои условия.</summary>
    public virtual bool CanBeRented => Status == VehicleStatus.Available && StationId is not null;

    public string DisplayName => $"{TypeName} {Code} ({Model})";

    public void Take()
    {
        if (!CanBeRented) throw new DomainException($"Транспорт {Code} сейчас недоступен для аренды");
        Status = VehicleStatus.Rented;
        StationId = null;
        Touch();
    }

    public void Return(Guid stationId, Distance ride)
    {
        if (Status != VehicleStatus.Rented) throw new DomainException($"Транспорт {Code} не находится в аренде");
        StationId = stationId;
        Status = VehicleStatus.Available;
        OnRideCompleted(ride);                            // хук для наследников
        Touch();
    }

    public void SendToMaintenance()
    {
        if (Status == VehicleStatus.Rented)
            throw new DomainException("Нельзя снять с линии транспорт, который сейчас в аренде");
        Status = VehicleStatus.Maintenance;
        Touch();
    }

    public void FinishMaintenance()
    {
        if (Status != VehicleStatus.Maintenance)
            throw new DomainException($"Транспорт {Code} не находится на обслуживании");
        Status = VehicleStatus.Available;
        Touch();
    }

    protected virtual void OnRideCompleted(Distance ride) { }

    protected void SetStatus(VehicleStatus status) => Status = status;
}

public sealed class Bicycle : Vehicle
{
    private Bicycle() { }

    public Bicycle(string code, string model, Guid stationId, int gears) : base(code, model, stationId)
    {
        if (gears is < 1 or > 30) throw new DomainException("Число передач: от 1 до 30");
        Gears = gears;
    }

    public int Gears { get; private set; }

    public override VehicleKind Kind => VehicleKind.Bicycle;
    public override string TypeName => "Велосипед";
    public override double MaxSpeedKmh => 40;
}

public sealed class ElectricScooter : Vehicle
{
    public const int MinChargePercent = 15;     // ниже этого заряда аренда запрещена
    public const int DrainPercentPerKm = 4;

    private ElectricScooter() { }

    public ElectricScooter(string code, string model, Guid stationId) : base(code, model, stationId) { }

    public int ChargePercent { get; private set; } = 100;

    public override VehicleKind Kind => VehicleKind.ElectricScooter;
    public override string TypeName => "Электросамокат";
    public override double MaxSpeedKmh => 25;

    public override bool CanBeRented => base.CanBeRented && ChargePercent >= MinChargePercent;

    protected override void OnRideCompleted(Distance ride)
    {
        var drain = (int)Math.Ceiling(ride.Km * DrainPercentPerKm);
        ChargePercent = Math.Max(0, ChargePercent - drain);
        if (ChargePercent < MinChargePercent) SetStatus(VehicleStatus.Maintenance);   // самокат уезжает на зарядку
    }

    public void Recharge()
    {
        if (Status == VehicleStatus.Rented) throw new DomainException("Нельзя заряжать самокат во время аренды");
        var wasLow = ChargePercent < MinChargePercent;           // на обслуживании из-за разряда, а не из-за поломки
        ChargePercent = 100;
        if (Status == VehicleStatus.Maintenance && wasLow) SetStatus(VehicleStatus.Available);
        Touch();
    }
}
