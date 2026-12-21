using ScooterRental.Domain.Common;
using ScooterRental.Domain.Tariffs;

namespace ScooterRental.Domain.Rentals;

public sealed record RentalStarted(Guid RentalId, Guid CustomerId, Guid VehicleId, DateTimeOffset At) : IDomainEvent;

public sealed record RentalFinished(Guid RentalId, Guid CustomerId, Guid VehicleId, Money Cost, double DistanceKm,
    DateTimeOffset At) : IDomainEvent;

/// <summary>Аренда: связывает клиента, транспорт и версию тарифа. Завершается ровно один раз.</summary>
public sealed class Rental : AggregateRoot
{
    private Rental() { }

    private Rental(Guid customerId, Guid vehicleId, string tariffCode, DateTimeOffset startedAt)
    {
        CustomerId = customerId;
        VehicleId = vehicleId;
        TariffCode = tariffCode;
        StartedAt = startedAt;
    }

    public Guid CustomerId { get; private set; }
    public Guid VehicleId { get; private set; }
    public string TariffCode { get; private set; } = "";
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public Guid? ReturnStationId { get; private set; }
    public double? DistanceKm { get; private set; }
    public Money? Cost { get; private set; }

    public bool IsActive => FinishedAt is null;

    public static Rental Begin(Guid customerId, Guid vehicleId, string tariffCode, DateTimeOffset now)
    {
        var rental = new Rental(customerId, vehicleId, tariffCode, now);
        rental.Raise(new RentalStarted(rental.Id, customerId, vehicleId, now));
        return rental;
    }

    public void Finish(DateTimeOffset now, Guid stationId, Distance distance, ITariff tariff)
    {
        if (!IsActive) throw new DomainException("Аренда уже завершена");
        if (tariff.Code != TariffCode) throw new DomainException("Тариф не соответствует аренде");
        if (now < StartedAt) throw new DomainException("Время окончания раньше времени начала");

        FinishedAt = now;
        ReturnStationId = stationId;
        DistanceKm = distance.Km;
        Cost = tariff.Calculate(now - StartedAt);
        Raise(new RentalFinished(Id, CustomerId, VehicleId, Cost, distance.Km, now));
        Touch();
    }
}
