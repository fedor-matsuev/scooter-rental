using System.ComponentModel.DataAnnotations.Schema;

namespace ScooterRental.Domain.Common;

/// <summary>Сущность: понятие идентичности (Эванс, «Предметно-ориентированное проектирование»).</summary>
public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.NewGuid();

    public override bool Equals(object? obj)
        => obj is Entity other && ReferenceEquals(GetType(), other.GetType()) && Id == other.Id;

    public override int GetHashCode() => Id.GetHashCode();
}

/// <summary>Маркер доменного события (паттерн «Наблюдатель»).</summary>
public interface IDomainEvent { }

/// <summary>
/// Корень агрегата: единственная точка входа для изменения группы объектов.
/// Поле <see cref="Version"/> — токен оптимистичной блокировки: два одновременных изменения
/// одной записи не пройдут оба (защита, например, от двойного списания баланса).
/// </summary>
public abstract class AggregateRoot : Entity
{
    private readonly List<IDomainEvent> _events = new();

    [NotMapped]
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _events;

    public int Version { get; private set; }

    /// <summary>Каждый изменяющий метод агрегата обязан вызвать Touch().</summary>
    protected void Touch() => Version++;

    protected void Raise(IDomainEvent domainEvent) => _events.Add(domainEvent);

    public void ClearEvents() => _events.Clear();
}

/// <summary>Нарушение бизнес-правила предметной области.</summary>
public class DomainException : Exception
{
    public DomainException(string message) : base(message) { }
}
