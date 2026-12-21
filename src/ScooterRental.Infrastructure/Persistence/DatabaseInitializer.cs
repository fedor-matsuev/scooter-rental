using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Fleet;
using ScooterRental.Domain.Identity;

namespace ScooterRental.Infrastructure.Persistence;

/// <summary>
/// Разовая инициализация: схема создаётся под ролью-владельцем (scooter_migrator), а рабочее приложение
/// подключается под ролью scooter_app, у которой нет прав на изменение схемы.
/// Схема применяется миграциями EF Core (Persistence/Migrations): новая версия схемы = новая миграция.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task MigrateAsync(IConfiguration config, CancellationToken ct = default)
    {
        var connection = config.GetConnectionString("Migrator")
            ?? throw new InvalidOperationException("Не задана строка ConnectionStrings:Migrator (user-secrets)");
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options;
        await using var db = new AppDbContext(options);
        // миграции EF Core: схема создаётся и обновляется версионно, история хранится в __EFMigrationsHistory
        await db.Database.MigrateAsync(ct);
    }

    public static async Task SeedAsync(IServiceProvider services, IConfiguration config, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var accounts = sp.GetRequiredService<IRepository<UserAccount>>();
        var stations = sp.GetRequiredService<IRepository<Station>>();
        var vehicles = sp.GetRequiredService<IRepository<Vehicle>>();
        var hasher = sp.GetRequiredService<IPasswordHasher>();
        var uow = sp.GetRequiredService<IUnitOfWork>();
        var clock = sp.GetRequiredService<TimeProvider>();

        var login = UserAccount.NormalizeLogin(config["Admin:Login"] ?? "admin");
        if (await accounts.FirstOrDefaultAsync(a => a.Login == login, ct) is null)
        {
            var password = config["Admin:Password"];
            var generated = string.IsNullOrWhiteSpace(password);
            if (generated) password = Tokens.NewToken(18);              // 24 символа, показываем один раз
            sp.GetRequiredService<PasswordPolicy>().EnsureValid(password, login);

            var phone = PhoneNumber.Normalize(config["Admin:Phone"] ?? "+79990000000");
            accounts.Add(UserAccount.CreateAdmin(login, phone, hasher.Hash(password!), clock.GetUtcNow()));
            Console.WriteLine($"Создан администратор «{login}».");
            if (generated) Console.WriteLine($"Пароль (показан один раз, сохраните): {password}");
        }

        if (!string.Equals(config["Seed:Demo"], "false", StringComparison.OrdinalIgnoreCase)
            && (await stations.ListAsync(null, ct)).Count == 0)
        {
            var center = new Station("Центр", 12);
            var campus = new Station("МАДИ", 10);
            stations.Add(center);
            stations.Add(campus);

            void Add(Station st, Vehicle v) { st.Dock(); vehicles.Add(v); }
            Add(center, new ElectricScooter("S-001", "Xiaomi Pro 4", center.Id));
            Add(center, new ElectricScooter("S-002", "Xiaomi Pro 4", center.Id));
            Add(center, new Bicycle("B-001", "Stels Navigator", center.Id, 21));
            Add(campus, new ElectricScooter("S-003", "Ninebot Max G2", campus.Id));
            Add(campus, new Bicycle("B-002", "Merida Crossway", campus.Id, 24));
            Add(campus, new Bicycle("B-003", "Merida Crossway", campus.Id, 24));
            Console.WriteLine("Добавлены демонстрационные станции и транспорт.");
        }

        await uow.SaveChangesAsync(ct);
    }
}
