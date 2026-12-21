using ScooterRental.Domain.Common;
using ScooterRental.Domain.Fleet;
using ScooterRental.Domain.Rentals;
using ScooterRental.Domain.Tariffs;
using Xunit;

namespace ScooterRental.Tests;

public class MoneyTests
{
    [Fact]
    public void Rounds_To_Kopecks() => Assert.Equal(10.01m, Money.Rub(10.005m).Amount);

    [Fact]
    public void Negative_Amount_Is_Rejected() => Assert.Throws<DomainException>(() => Money.Rub(-1));

    [Fact]
    public void Subtraction_Below_Zero_Is_Rejected() => Assert.Throws<DomainException>(() => Money.Rub(1) - Money.Rub(2));

    [Fact]
    public void Money_Is_Compared_By_Value() => Assert.Equal(Money.Rub(5), Money.Rub(5.00m));
}

public class PhoneNumberTests
{
    [Theory]
    [InlineData("+7 (916) 123-45-67", "+79161234567")]
    [InlineData("89161234567", "+79161234567")]
    [InlineData("9161234567", "+79161234567")]
    public void Normalizes_Equivalent_Spellings(string input, string expected)
        => Assert.Equal(expected, PhoneNumber.Normalize(input));

    [Theory]
    [InlineData("12345")]
    [InlineData("+7 495 123-45-67")]          // городской номер
    [InlineData("+7916abc4567")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_Invalid(string? input) => Assert.Null(PhoneNumber.TryNormalize(input));
}

public class TariffTests
{
    private readonly DefaultTariffCatalog _catalog = new();

    [Theory]
    [InlineData(0.0, 30.0)]
    [InlineData(1.0, 39.0)]
    [InlineData(10.0, 120.0)]
    [InlineData(10.1, 129.0)]                 // неполная минута округляется вверх
    public void Scooter_Tariff_Is_Unlock_Plus_Per_Minute(double minutes, double expected)
    {
        var scooter = new ElectricScooter("S-1", "Model", Guid.NewGuid());
        var cost = _catalog.ForVehicle(scooter).Calculate(TimeSpan.FromMinutes(minutes));
        Assert.Equal((decimal)expected, cost.Amount);
    }

    [Theory]
    [InlineData(5.0, 120.0)]
    [InlineData(60.0, 120.0)]
    [InlineData(61.0, 123.0)]
    [InlineData(90.0, 210.0)]
    public void Bicycle_Tariff_Has_Fixed_First_Hour(double minutes, double expected)
    {
        var bike = new Bicycle("B-1", "Model", Guid.NewGuid(), 21);
        Assert.Equal((decimal)expected, _catalog.ForVehicle(bike).Calculate(TimeSpan.FromMinutes(minutes)).Amount);
    }

    [Fact]
    public void Negative_Duration_Is_Rejected()
        => Assert.Throws<DomainException>(() => _catalog.ByCode("scooter-minute-v1").Calculate(TimeSpan.FromMinutes(-1)));

    [Fact]
    public void Unknown_Tariff_Code_Is_Rejected() => Assert.Throws<DomainException>(() => _catalog.ByCode("nope"));
}

public class VehicleTests
{
    private readonly Guid _station = Guid.NewGuid();

    [Fact]
    public void Scooter_Drains_Battery_And_Goes_To_Charge_When_Low()
    {
        var s = new ElectricScooter("S-1", "M", _station);
        s.Take();
        s.Return(_station, new Distance(22));            // 22 км × 4 % = 88 % → остаётся 12 % (< 15)
        Assert.Equal(12, s.ChargePercent);
        Assert.Equal(VehicleStatus.Maintenance, s.Status);
        Assert.False(s.CanBeRented);
    }

    [Fact]
    public void Battery_Never_Goes_Below_Zero()
    {
        var s = new ElectricScooter("S-1", "M", _station);
        s.Take();
        s.Return(_station, new Distance(150));
        Assert.Equal(0, s.ChargePercent);
    }

    [Fact]
    public void Recharge_Returns_Low_Scooter_To_Service()
    {
        var s = new ElectricScooter("S-1", "M", _station);
        s.Take();
        s.Return(_station, new Distance(22));
        s.Recharge();
        Assert.Equal(100, s.ChargePercent);
        Assert.Equal(VehicleStatus.Available, s.Status);
    }

    [Fact]
    public void Recharge_Does_Not_Release_A_Broken_Scooter()
    {
        var s = new ElectricScooter("S-1", "M", _station);
        s.SendToMaintenance();                           // сломан, заряд полный
        s.Recharge();
        Assert.Equal(VehicleStatus.Maintenance, s.Status);
    }

    [Fact]
    public void Rented_Vehicle_Cannot_Be_Taken_Twice()
    {
        var b = new Bicycle("B-1", "M", _station, 21);
        b.Take();
        Assert.Throws<DomainException>(() => b.Take());
    }

    [Fact]
    public void Vehicle_In_Rent_Cannot_Go_To_Maintenance()
    {
        var b = new Bicycle("B-1", "M", _station, 21);
        b.Take();
        Assert.Throws<DomainException>(() => b.SendToMaintenance());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(201)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Distance_Outside_Range_Is_Rejected(double km) => Assert.Throws<DomainException>(() => new Distance(km));

    [Fact]
    public void Every_Change_Increments_Version()
    {
        var b = new Bicycle("B-1", "M", _station, 21);
        var before = b.Version;
        b.Take();
        Assert.Equal(before + 1, b.Version);
    }
}

public class StationTests
{
    [Fact]
    public void Capacity_Is_An_Invariant()
    {
        var st = new Station("Центр", 1);
        st.Dock();
        Assert.Throws<DomainException>(() => st.Dock());
    }

    [Fact]
    public void Cannot_Undock_From_Empty_Station() => Assert.Throws<DomainException>(() => new Station("X", 5).Undock());
}

public class CustomerTests
{
    [Fact]
    public void TopUp_Repays_Debt_First()
    {
        var c = new Customer("Иван", "+79161234567");
        c.Charge(Money.Rub(100));                        // баланс 0 → долг 100
        c.TopUp(Money.Rub(150));
        Assert.Equal(Money.Zero, c.Debt);
        Assert.Equal(Money.Rub(50), c.Balance);
    }

    [Fact]
    public void Charge_Takes_Balance_Then_Creates_Debt()
    {
        var c = new Customer("Иван", "+79161234567");
        c.TopUp(Money.Rub(40));
        c.Charge(Money.Rub(100));
        Assert.Equal(Money.Zero, c.Balance);
        Assert.Equal(Money.Rub(60), c.Debt);
    }

    [Fact]
    public void Customer_With_Debt_Cannot_Rent()
    {
        var c = new Customer("Иван", "+79161234567");
        c.Charge(Money.Rub(10));
        Assert.Throws<DomainException>(() => c.EnsureCanRent(Money.Rub(1)));
    }

    [Fact]
    public void TopUp_Must_Be_Positive()
    {
        var c = new Customer("Иван", "+79161234567");
        Assert.Throws<DomainException>(() => c.TopUp(Money.Zero));
    }
}
