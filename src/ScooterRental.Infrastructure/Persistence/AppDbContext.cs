using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Fleet;
using ScooterRental.Domain.Identity;
using ScooterRental.Domain.Rentals;

namespace ScooterRental.Infrastructure.Persistence;

/// <summary>
/// Отображение домена на PostgreSQL (паттерн Data Mapper по Фаулеру): доменные классы ничего не знают
/// об EF, всё соответствие описано здесь. Целостность дублируется ограничениями БД — это второй рубеж защиты.
/// </summary>
public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var b = modelBuilder;
        var money = new ValueConverter<Money, decimal>(m => m.Amount, d => new Money(d));
        // для необязательной суммы (стоимость незавершённой аренды): EF не передаёт NULL в конвертер
        var moneyOrNull = new ValueConverter<Money?, decimal>(m => m!.Amount, d => new Money(d));
        const string notFinished = "\"FinishedAt\" IS NULL";

        Root<Station>(b, "stations", e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_stations_capacity", "\"Capacity\" BETWEEN 1 AND 200");
                t.HasCheckConstraint("ck_stations_occupied", "\"Occupied\" BETWEEN 0 AND \"Capacity\"");
            });
        });

        Root<Vehicle>(b, "vehicles", e =>
        {
            e.HasDiscriminator<string>("vehicle_type")
                .HasValue<Bicycle>("bicycle")
                .HasValue<ElectricScooter>("scooter");
            e.Property(x => x.Code).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Model).HasMaxLength(60).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.StationId);
            e.HasOne<Station>().WithMany().HasForeignKey(x => x.StationId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_vehicles_type", "vehicle_type IN ('bicycle', 'scooter')");
                t.HasCheckConstraint("ck_vehicles_status", "\"Status\" IN ('Available', 'Rented', 'Maintenance')");
                // в аренде ⇔ не стоит на станции: транспорт не может «висеть» одновременно и там, и там
                t.HasCheckConstraint("ck_vehicles_rented_has_no_station",
                    "(\"Status\" = 'Rented') = (\"StationId\" IS NULL)");
                t.HasCheckConstraint("ck_vehicles_charge", "\"ChargePercent\" IS NULL OR \"ChargePercent\" BETWEEN 0 AND 100");
                t.HasCheckConstraint("ck_vehicles_gears", "\"Gears\" IS NULL OR \"Gears\" BETWEEN 1 AND 30");
            });
        });
        b.Entity<ElectricScooter>().Property(x => x.ChargePercent).HasColumnName("ChargePercent");
        b.Entity<Bicycle>().Property(x => x.Gears).HasColumnName("Gears");

        Root<Customer>(b, "customers", e =>
        {
            e.Property(x => x.FullName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Phone).HasMaxLength(16).IsRequired();
            e.Property(x => x.Balance).HasConversion(money).HasColumnType("numeric(12,2)");
            e.Property(x => x.Debt).HasConversion(money).HasColumnType("numeric(12,2)");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_customers_balance", "\"Balance\" >= 0");
                t.HasCheckConstraint("ck_customers_debt", "\"Debt\" >= 0");
            });
        });

        Root<Rental>(b, "rentals", e =>
        {
            e.Property(x => x.TariffCode).HasMaxLength(40).IsRequired();
            e.Property(x => x.Cost).HasConversion(moneyOrNull).HasColumnType("numeric(12,2)");
            e.HasOne<Station>().WithMany().HasForeignKey(x => x.ReturnStationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            // инвариант на уровне БД: у клиента не больше одной активной аренды, транспорт арендован не более одного раза
            e.HasIndex(x => x.CustomerId).IsUnique().HasFilter(notFinished).HasDatabaseName("ux_rentals_active_customer");
            e.HasIndex(x => x.VehicleId).IsUnique().HasFilter(notFinished).HasDatabaseName("ux_rentals_active_vehicle");
            e.HasIndex(x => x.StartedAt);
            e.ToTable(t =>
            {
                // завершённая аренда заполнена целиком, активная — пуста: «полузавершённых» строк не бывает
                t.HasCheckConstraint("ck_rentals_finished_consistent",
                    "(\"FinishedAt\" IS NULL) = (\"Cost\" IS NULL) AND (\"FinishedAt\" IS NULL) = (\"DistanceKm\" IS NULL)"
                    + " AND (\"FinishedAt\" IS NULL) = (\"ReturnStationId\" IS NULL)");
                t.HasCheckConstraint("ck_rentals_period", "\"FinishedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\"");
                t.HasCheckConstraint("ck_rentals_cost", "\"Cost\" IS NULL OR \"Cost\" >= 0");
                t.HasCheckConstraint("ck_rentals_distance", "\"DistanceKm\" IS NULL OR \"DistanceKm\" BETWEEN 0 AND 200");
            });
        });

        Root<UserAccount>(b, "accounts", e =>
        {
            e.Property(x => x.FullName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Login).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.Login).IsUnique();
            e.Property(x => x.Phone).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Phone).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(200).IsRequired();
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.CustomerId).IsUnique().HasFilter("\"CustomerId\" IS NOT NULL");
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_accounts_role", "\"Role\" IN ('Customer', 'Admin')");
                t.HasCheckConstraint("ck_accounts_status", "\"Status\" IN ('PendingPhone', 'Active', 'Blocked', 'Deleted')");
                t.HasCheckConstraint("ck_accounts_login", "\"Login\" ~ '^[a-z0-9_]{3,32}$'");
                t.HasCheckConstraint("ck_accounts_phone", "\"Status\" = 'Deleted' OR \"Phone\" ~ '^\\+79[0-9]{9}$'");
                // активный клиент обязан иметь профиль с балансом; администратор — нет
                t.HasCheckConstraint("ck_accounts_customer_profile",
                    "\"Role\" = 'Admin' OR \"Status\" = 'PendingPhone' OR \"CustomerId\" IS NOT NULL");
            });
        });

        b.Entity<UserSession>(e =>
        {
            e.ToTable("sessions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.AccountId);
            e.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_sessions_expiry", "\"ExpiresAt\" > \"CreatedAt\""));
        });

        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_log");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Action).HasMaxLength(60).IsRequired();
            e.Property(x => x.Details).HasMaxLength(500);
            e.HasIndex(x => x.At);
        });
    }

    private static void Root<T>(ModelBuilder b, string table, Action<EntityTypeBuilder<T>> configure)
        where T : AggregateRoot
    {
        var e = b.Entity<T>();
        e.ToTable(table);
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Property(x => x.Version).IsConcurrencyToken();       // оптимистичная блокировка
        e.Ignore(x => x.DomainEvents);
        configure(e);
    }
}
