using ScooterRental.Domain.Common;
using ScooterRental.Domain.Fleet;

namespace ScooterRental.Domain.Tariffs;

/// <summary>Стратегия расчёта стоимости поездки (GoF: Strategy; Эванс: Policy).</summary>
public interface ITariff
{
    /// <summary>Неизменяемый код версии тарифа; хранится в аренде, чтобы цена не «плавала».</summary>
    string Code { get; }
    string Name { get; }

    /// <summary>Сколько нужно иметь на балансе, чтобы начать поездку.</summary>
    Money MinimumBalance { get; }

    Money Calculate(TimeSpan duration);
}

/// <summary>Плата за разблокировку + поминутная оплата.</summary>
public sealed class PerMinuteTariff : ITariff
{
    private readonly Money _unlock;
    private readonly Money _perMinute;

    public PerMinuteTariff(string code, string name, Money unlock, Money perMinute)
    {
        Code = code;
        Name = name;
        _unlock = unlock;
        _perMinute = perMinute;
    }

    public string Code { get; }
    public string Name { get; }
    public Money MinimumBalance => _unlock + _perMinute * 10m;

    public Money Calculate(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) throw new DomainException("Длительность поездки не может быть отрицательной");
        var minutes = (decimal)Math.Ceiling(duration.TotalMinutes);
        return _unlock + _perMinute * minutes;
    }
}

/// <summary>Фиксированная цена за первый час, дальше — поминутно.</summary>
public sealed class FixedHourTariff : ITariff
{
    private readonly Money _hourPrice;
    private readonly Money _extraPerMinute;

    public FixedHourTariff(string code, string name, Money hourPrice, Money extraPerMinute)
    {
        Code = code;
        Name = name;
        _hourPrice = hourPrice;
        _extraPerMinute = extraPerMinute;
    }

    public string Code { get; }
    public string Name { get; }
    public Money MinimumBalance => _hourPrice;

    public Money Calculate(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero) throw new DomainException("Длительность поездки не может быть отрицательной");
        var minutes = (decimal)Math.Ceiling(duration.TotalMinutes);
        return minutes <= 60m ? _hourPrice : _hourPrice + _extraPerMinute * (minutes - 60m);
    }
}

/// <summary>Каталог тарифов (GoF: Factory Method). Подбирает тариф по виду транспорта.</summary>
public interface ITariffCatalog
{
    ITariff ForVehicle(Vehicle vehicle);
    ITariff ByCode(string code);
}

public sealed class DefaultTariffCatalog : ITariffCatalog
{
    private readonly Dictionary<string, ITariff> _byCode;

    public DefaultTariffCatalog()
    {
        ITariff[] all =
        {
            new PerMinuteTariff("scooter-minute-v1", "Самокат: разблокировка 30 ₽ + 9 ₽/мин",
                Money.Rub(30), Money.Rub(9)),
            new FixedHourTariff("bike-hour-v1", "Велосипед: 120 ₽ за час, далее 3 ₽/мин",
                Money.Rub(120), Money.Rub(3)),
        };
        _byCode = all.ToDictionary(t => t.Code);
    }

    public ITariff ForVehicle(Vehicle vehicle) => vehicle.Kind switch
    {
        VehicleKind.ElectricScooter => _byCode["scooter-minute-v1"],
        VehicleKind.Bicycle => _byCode["bike-hour-v1"],
        _ => throw new DomainException($"Для вида транспорта «{vehicle.TypeName}» нет тарифа")
    };

    public ITariff ByCode(string code)
        => _byCode.TryGetValue(code, out var t) ? t : throw new DomainException($"Неизвестный тариф «{code}»");
}
