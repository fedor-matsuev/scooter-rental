using Microsoft.Extensions.DependencyInjection;
using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Accounts;
using ScooterRental.Application.Admin;
using ScooterRental.Application.Rentals;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Common;
using ScooterRental.Domain.Identity;
using ScooterRental.Domain.Rentals;
using ScooterRental.Domain.Tariffs;

namespace ScooterRental.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Корень композиции для слоя приложения. Хранилища, хешер, SMS, капча и лимитер регистрирует
    /// инфраструктура (или тесты — своими заглушками).
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection s, AccountOptions? accountOptions = null,
        OtpOptions? otpOptions = null)
    {
        var account = accountOptions ?? new AccountOptions();
        s.AddSingleton(account);
        s.AddSingleton(otpOptions ?? new OtpOptions());
        s.AddSingleton<PasswordPolicy>();
        s.AddSingleton<ITariffCatalog, DefaultTariffCatalog>();

        // «состояние в памяти»: должны жить столько же, сколько процесс
        s.AddSingleton<OtpService>();
        s.AddSingleton<ResetTokenStore>();
        s.AddSingleton<LoginDecoy>();
        s.AddSingleton(sp => new LoginThrottle(sp.GetRequiredService<TimeProvider>(),
            account.LockoutAfterFailures, account.LockoutDuration));

        s.AddScoped<AuditService>();
        s.AddScoped<SessionService>();
        s.AddScoped<AccountService>();
        s.AddScoped<RentalService>();
        s.AddScoped<WalletService>();
        s.AddScoped<FleetQueries>();
        s.AddScoped<AdminService>();
        s.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        s.AddScoped<IDomainEventHandler, AuditEventHandler>();
        return s;
    }
}

/// <summary>Наблюдатель: превращает доменные события аренды в записи журнала.</summary>
public sealed class AuditEventHandler : IDomainEventHandler
{
    private readonly AuditService _audit;
    private readonly IRepository<UserAccount> _accounts;

    public AuditEventHandler(AuditService audit, IRepository<UserAccount> accounts)
    {
        _audit = audit;
        _accounts = accounts;
    }

    public async Task HandleAsync(IDomainEvent domainEvent, CancellationToken ct)
    {
        switch (domainEvent)
        {
            case RentalStarted started:
                _audit.Write("rental-started", await AccountOf(started.CustomerId, ct), $"rental={started.RentalId}");
                break;
            case RentalFinished finished:
                _audit.Write("rental-finished", await AccountOf(finished.CustomerId, ct),
                    $"rental={finished.RentalId}; cost={finished.Cost}");
                break;
        }
    }

    // событие знает клиента, а журнал ведётся по аккаунтам: у каждого клиента ровно один аккаунт
    private async Task<Guid?> AccountOf(Guid customerId, CancellationToken ct)
        => (await _accounts.FirstOrDefaultAsync(a => a.CustomerId == customerId, ct))?.Id;
}
