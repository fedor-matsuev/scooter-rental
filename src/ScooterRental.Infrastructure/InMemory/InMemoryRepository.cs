using System.Linq.Expressions;
using ScooterRental.Application.Abstractions;
using ScooterRental.Domain.Common;

namespace ScooterRental.Infrastructure.InMemory;

/// <summary>
/// Хранилище в памяти: нужно для модульных тестов и для запуска без базы данных.
/// Благодаря интерфейсу <see cref="IRepository{T}"/> сервисы приложения об этом не знают.
/// </summary>
public sealed class InMemoryRepository<T> : IRepository<T> where T : Entity
{
    private readonly List<T> _items = new();
    private readonly object _lock = new();

    public Task<T?> FindAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock) return Task.FromResult(_items.FirstOrDefault(x => x.Id == id));
    }

    public Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default)
    {
        var test = predicate.Compile();
        lock (_lock) return Task.FromResult(_items.FirstOrDefault(test));
    }

    public Task<IReadOnlyList<T>> ListAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default)
    {
        var test = predicate?.Compile();
        lock (_lock)
            return Task.FromResult<IReadOnlyList<T>>(_items.Where(x => test is null || test(x)).ToList());
    }

    public Task<IReadOnlyList<T>> ListLatestAsync<TKey>(Expression<Func<T, TKey>> orderByDescending, int take,
        Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default)
    {
        var test = predicate?.Compile();
        var key = orderByDescending.Compile();
        lock (_lock)
            return Task.FromResult<IReadOnlyList<T>>(
                _items.Where(x => test is null || test(x)).OrderByDescending(key).Take(take).ToList());
    }

    public void Add(T entity)
    {
        lock (_lock) _items.Add(entity);
    }

    public void Remove(T entity)
    {
        lock (_lock) _items.Remove(entity);
    }
}

public sealed class InMemoryUnitOfWork : IUnitOfWork
{
    public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
}
