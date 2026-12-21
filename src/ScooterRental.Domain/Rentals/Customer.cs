using ScooterRental.Domain.Common;

namespace ScooterRental.Domain.Rentals;

/// <summary>Клиент сервиса: баланс и долг. Все денежные правила живут здесь, а не в сервисах.</summary>
public sealed class Customer : AggregateRoot
{
    private Customer() { }

    public Customer(string fullName, string phone)
    {
        if (string.IsNullOrWhiteSpace(fullName)) throw new DomainException("Укажите имя клиента");
        FullName = fullName.Trim();
        Phone = phone;
    }

    public string FullName { get; private set; } = "";
    public string Phone { get; private set; } = "";
    public Money Balance { get; private set; } = Money.Zero;
    public Money Debt { get; private set; } = Money.Zero;

    /// <summary>Пополнение: сначала гасится долг, остаток уходит на баланс.</summary>
    public void TopUp(Money amount)
    {
        if (!amount.IsPositive) throw new DomainException("Сумма пополнения должна быть больше нуля");
        var total = Balance + amount;
        var repay = Money.Min(Debt, total);
        Debt -= repay;
        Balance = total - repay;
        Touch();
    }

    /// <summary>Списание за поездку: чего не хватило на балансе, записывается в долг.</summary>
    public void Charge(Money cost)
    {
        var paid = Money.Min(cost, Balance);
        Balance -= paid;
        Debt += cost - paid;
        Touch();
    }

    public void Rename(string fullName)
    {
        FullName = fullName;
        Touch();
    }

    /// <summary>Обезличивание при удалении аккаунта; баланс и долг остаются для учёта.</summary>
    public void Anonymize()
    {
        FullName = "Удалённый пользователь";
        Phone = "";
        Touch();
    }

    public void EnsureCanRent(Money minimumBalance)
    {
        if (Debt.IsPositive) throw new DomainException($"У вас есть задолженность {Debt}. Пополните баланс");
        if (Balance < minimumBalance)
            throw new DomainException($"Недостаточно средств: нужно не менее {minimumBalance}, на счёте {Balance}");
    }
}
