using System.Linq.Expressions;
using ScooterRental.Domain.Common;

namespace ScooterRental.Application.Abstractions;

/// <summary>
/// Репозиторий (Фаулер, PoEAA; Эванс, DDD): коллекционный интерфейс доступа к агрегатам.
/// Сервисы приложения зависят от него, а не от конкретной БД (принцип инверсии зависимостей).
/// </summary>
public interface IRepository<T> where T : Entity
{
    Task<T?> FindAsync(Guid id, CancellationToken ct = default);
    Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default);
    Task<IReadOnlyList<T>> ListAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default);

    Task<IReadOnlyList<T>> ListLatestAsync<TKey>(Expression<Func<T, TKey>> orderByDescending, int take,
        Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default);

    void Add(T entity);
    void Remove(T entity);
}

/// <summary>Единица работы (Фаулер, Unit of Work): все изменения сценария сохраняются одной транзакцией.</summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string stored);
    bool NeedsRehash(string stored);
}

public interface ISmsSender
{
    void Send(string phone, string text);
}

/// <summary>Задача капчи: картинка в формате SVG (текст ответа в разметке не содержится).</summary>
/// <summary>Задача капчи: идентификатор и картинка в виде data-URI.</summary>
public sealed record CaptchaChallenge(Guid Id, string ImageDataUri);

public interface ICaptchaService
{
    CaptchaChallenge Issue();

    /// <summary>Одноразовая проверка: после первой попытки задача сгорает.</summary>
    bool Verify(Guid id, string? answer);
}

public interface IRateLimiter
{
    bool TryAcquire(string key, int max, TimeSpan window);

    /// <summary>Исчерпан ли лимит — без расходования (чтобы «обманка» вела себя так же, как настоящая отправка).</summary>
    bool IsExhausted(string key, int max, TimeSpan window);
}

/// <summary>Обработчик доменных событий (паттерн «Наблюдатель»).</summary>
public interface IDomainEventHandler
{
    Task HandleAsync(IDomainEvent domainEvent, CancellationToken ct);
}

public interface IDomainEventDispatcher
{
    Task DispatchAsync(AggregateRoot root, CancellationToken ct = default);
}

public sealed class DomainEventDispatcher : IDomainEventDispatcher
{
    private readonly IEnumerable<IDomainEventHandler> _handlers;

    public DomainEventDispatcher(IEnumerable<IDomainEventHandler> handlers) => _handlers = handlers;

    public async Task DispatchAsync(AggregateRoot root, CancellationToken ct = default)
    {
        var events = root.DomainEvents.ToList();
        root.ClearEvents();
        foreach (var e in events)
        foreach (var handler in _handlers)
            await handler.HandleAsync(e, ct);
    }
}
