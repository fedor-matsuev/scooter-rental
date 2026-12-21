using ScooterRental.Domain.Common;

namespace ScooterRental.Domain.Fleet;

/// <summary>
/// Станция проката (парковка). Агрегат сам следит за своей вместимостью:
/// инвариант «0 ≤ занято ≤ вместимость» невозможно нарушить снаружи.
/// </summary>
public sealed class Station : AggregateRoot
{
    private Station() { }

    public Station(string name, int capacity)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 80)
            throw new DomainException("Название станции: 1–80 символов");
        if (capacity is < 1 or > 200) throw new DomainException("Вместимость станции: от 1 до 200");
        Name = name.Trim();
        Capacity = capacity;
    }

    public string Name { get; private set; } = "";
    public int Capacity { get; private set; }
    public int Occupied { get; private set; }

    public bool HasFreeSlot => Occupied < Capacity;

    /// <summary>Поставить транспорт на станцию.</summary>
    public void Dock()
    {
        if (!HasFreeSlot) throw new DomainException($"На станции «{Name}» нет свободных мест");
        Occupied++;
        Touch();
    }

    /// <summary>Забрать транспорт со станции.</summary>
    public void Undock()
    {
        if (Occupied <= 0) throw new DomainException($"На станции «{Name}» нет транспорта");
        Occupied--;
        Touch();
    }
}
