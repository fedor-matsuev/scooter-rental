using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ScooterRental.Infrastructure.Persistence;

/// <summary>
/// Нужна только инструменту dotnet ef для генерации миграций: к базе он при этом не подключается,
/// поэтому строка подключения фиктивная и не содержит секретов.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=design-time-only").Options);
}
