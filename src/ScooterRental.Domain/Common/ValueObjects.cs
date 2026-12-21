using System.Globalization;
using System.Text;

namespace ScooterRental.Domain.Common;

/// <summary>
/// Объект-значение «Деньги» (Фаулер, паттерн Money): неизменяемый, всегда округлён до копеек,
/// не бывает отрицательным. Арифметика с отрицательным результатом — ошибка предметной области.
/// </summary>
public sealed record Money : IComparable<Money>
{
    public static readonly Money Zero = new(0m);

    public decimal Amount { get; }

    public Money(decimal amount)
    {
        if (amount < 0) throw new DomainException("Денежная сумма не может быть отрицательной");
        Amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
    }

    public static Money Rub(decimal amount) => new(amount);

    public bool IsZero => Amount == 0m;
    public bool IsPositive => Amount > 0m;

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);
    public static Money operator -(Money a, Money b) => new(a.Amount - b.Amount);
    public static Money operator *(Money a, decimal factor) => new(a.Amount * factor);

    public static bool operator <(Money a, Money b) => a.Amount < b.Amount;
    public static bool operator >(Money a, Money b) => a.Amount > b.Amount;
    public static bool operator <=(Money a, Money b) => a.Amount <= b.Amount;
    public static bool operator >=(Money a, Money b) => a.Amount >= b.Amount;

    public static Money Min(Money a, Money b) => a <= b ? a : b;

    public int CompareTo(Money? other) => other is null ? 1 : Amount.CompareTo(other.Amount);

    public override string ToString() => Amount.ToString("F2", CultureInfo.InvariantCulture) + " ₽";
}

/// <summary>Расстояние поездки в километрах, допустимый диапазон 0…200.</summary>
public sealed record Distance
{
    public const double MaxKm = 200;

    public double Km { get; }

    public Distance(double km)
    {
        if (double.IsNaN(km) || double.IsInfinity(km) || km < 0 || km > MaxKm)
            throw new DomainException($"Расстояние должно быть от 0 до {MaxKm} км");
        Km = Math.Round(km, 2);
    }
}

/// <summary>Нормализация мобильных номеров РФ к виду +79XXXXXXXXX.</summary>
public static class PhoneNumber
{
    public static string? TryNormalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 25) return null;

        var digits = new StringBuilder();
        foreach (var c in input)
        {
            if (c is >= '0' and <= '9') digits.Append(c);
            else if (c is ' ' or '+' or '-' or '(' or ')') continue;
            else return null;                       // буквы и прочие символы недопустимы
        }

        var d = digits.ToString();
        if (d.Length == 11 && (d[0] == '7' || d[0] == '8')) d = "7" + d[1..];
        else if (d.Length == 10) d = "7" + d;
        else return null;

        return d[1] == '9' ? "+" + d : null;        // только мобильные номера
    }

    public static string Normalize(string? input)
        => TryNormalize(input)
           ?? throw new DomainException("Введите мобильный номер РФ в формате +7 9XX XXX-XX-XX");

    public static string Mask(string phone)
        => phone.Length < 8 ? "***" : phone[..5] + "***" + phone[^2..];
}
