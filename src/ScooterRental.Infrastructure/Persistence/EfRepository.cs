using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using ScooterRental.Application.Abstractions;
using ScooterRental.Domain.Common;

namespace ScooterRental.Infrastructure.Persistence;

public sealed class EfRepository<T> : IRepository<T> where T : Entity
{
    private readonly AppDbContext _db;

    public EfRepository(AppDbContext db) => _db = db;

    public async Task<T?> FindAsync(Guid id, CancellationToken ct = default)
        => await _db.Set<T>().FindAsync(new object[] { id }, ct);

    public Task<T?> FirstOrDefaultAsync(Expression<Func<T, bool>> predicate, CancellationToken ct = default)
        => _db.Set<T>().FirstOrDefaultAsync(predicate, ct);

    public async Task<IReadOnlyList<T>> ListAsync(Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default)
    {
        IQueryable<T> query = _db.Set<T>();
        if (predicate is not null) query = query.Where(predicate);
        return await query.ToListAsync(ct);
    }

    public async Task<IReadOnlyList<T>> ListLatestAsync<TKey>(Expression<Func<T, TKey>> orderByDescending, int take,
        Expression<Func<T, bool>>? predicate = null, CancellationToken ct = default)
    {
        IQueryable<T> query = _db.Set<T>();
        if (predicate is not null) query = query.Where(predicate);
        return await query.OrderByDescending(orderByDescending).Take(take).ToListAsync(ct);
    }

    public void Add(T entity) => _db.Set<T>().Add(entity);

    public void Remove(T entity) => _db.Set<T>().Remove(entity);
}

public sealed class EfUnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _db;

    public EfUnitOfWork(AppDbContext db) => _db = db;

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
