using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ScooterRental.Application.Abstractions;
using ScooterRental.Infrastructure.InMemory;
using ScooterRental.Infrastructure.Persistence;
using ScooterRental.Infrastructure.Security;

namespace ScooterRental.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, IConfiguration config)
    {
        s.AddSingleton(TimeProvider.System);
        // демонстрационное пополнение без платёжного шлюза: в промышленной среде выключается (Payments:DemoTopUp=false)
        s.AddSingleton(new ScooterRental.Application.Rentals.WalletOptions(
            !string.Equals(config["Payments:DemoTopUp"], "false", StringComparison.OrdinalIgnoreCase)));
        s.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        s.AddSingleton<ISmsSender, ConsoleSmsSender>();
        s.AddSingleton<ICaptchaService, ImageCaptchaService>();
        s.AddSingleton<IRateLimiter, SlidingWindowRateLimiter>();

        if (string.Equals(config["Storage:Provider"], "InMemory", StringComparison.OrdinalIgnoreCase))
        {
            s.AddSingleton(typeof(IRepository<>), typeof(InMemoryRepository<>));
            s.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
        }
        else
        {
            var connection = config.GetConnectionString("App")
                ?? throw new InvalidOperationException(
                    "Не задана строка подключения ConnectionStrings:App (храните её в dotnet user-secrets, не в коде)");
            s.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
            s.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
            s.AddScoped<IUnitOfWork, EfUnitOfWork>();
        }
        return s;
    }
}
