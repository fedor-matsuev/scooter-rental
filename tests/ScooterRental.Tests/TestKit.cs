using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using ScooterRental.Application;
using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Accounts;
using ScooterRental.Application.Admin;
using ScooterRental.Application.Common;
using ScooterRental.Application.Security;
using ScooterRental.Domain.Identity;
using ScooterRental.Infrastructure.InMemory;
using ScooterRental.Infrastructure.Security;

namespace ScooterRental.Tests;

/// <summary>Управляемые часы: тесты не ждут реального времени и полностью детерминированы.</summary>
/// <summary>Адреса клиентов для тестов (в одной подсети /24, но с разными ключами).</summary>
public static class TestClients
{
    public static readonly ClientAddress Default = ClientAddress.Parse("10.0.0.1");
    public static readonly ClientAddress C1 = ClientAddress.Parse("10.0.0.11");
    public static readonly ClientAddress Attacker = ClientAddress.Parse("10.0.0.66");
    public static readonly ClientAddress RealUser = ClientAddress.Parse("10.0.0.77");
}

public sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>«SMS-шлюз» для тестов: запоминает сообщения, из которых тест достаёт код.</summary>
public sealed class FakeSmsSender : ISmsSender
{
    public List<(string Phone, string Text)> Sent { get; } = new();

    public void Send(string phone, string text) => Sent.Add((phone, text));

    public string LastCode()
        => Regex.Match(Sent.Last().Text, @"\b\d{6}\b").Value;
}

/// <summary>Капча, которую можно задать вручную: любой ответ верен, пока не включён строгий режим.</summary>
public sealed class FakeCaptcha : ICaptchaService
{
    public bool Strict { get; set; }
    private readonly HashSet<Guid> _issued = new();

    public CaptchaChallenge Issue()
    {
        var id = Guid.NewGuid();
        _issued.Add(id);
        return new CaptchaChallenge(id, "data:image/png;base64,");
    }

    public bool Verify(Guid id, string? answer) => !Strict || (_issued.Remove(id) && answer == "ok");
}

/// <summary>Собирает приложение целиком через DI — так тесты заодно проверяют и корень композиции.</summary>
public sealed class Env
{
    public ServiceProvider Root { get; }
    public ManualTimeProvider Clock { get; } = new();
    public FakeSmsSender Sms { get; } = new();
    public FakeCaptcha Captcha { get; } = new();
    public string Admin { get; } = "admin";
    public string AdminPassword { get; } = "Admin-pass-2026-x";

    public Env()
    {
        var s = new ServiceCollection();
        s.AddSingleton<TimeProvider>(Clock);
        s.AddSingleton<ISmsSender>(Sms);
        s.AddSingleton<ICaptchaService>(Captcha);
        s.AddSingleton<IPasswordHasher>(new Pbkdf2PasswordHasher(iterations: 1_000));   // быстро: в тестах не нужна стойкость
        s.AddSingleton<IRateLimiter, SlidingWindowRateLimiter>();
        s.AddSingleton(typeof(IRepository<>), typeof(InMemoryRepository<>));
        s.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
        s.AddApplication();
        Root = s.BuildServiceProvider();
    }

    public T Get<T>() where T : notnull => Root.GetRequiredService<T>();

    public AccountService Accounts => Get<AccountService>();

    /// <summary>Регистрирует и подтверждает клиента, возвращает логин.</summary>
    public async Task<string> RegisterCustomerAsync(string login = "ivan_petrov", string phone = "+7 916 123-45-67",
        string password = "correct-horse-battery")
    {
        var challenge = await Accounts.RegisterAsync("Иван Петров", login, password, phone,
            new CaptchaAnswer(Guid.NewGuid(), "x"), TestClients.Default);
        await Accounts.ConfirmRegistrationAsync(challenge, Sms.LastCode());
        return login;
    }

    /// <summary>Создаёт администратора напрямую в хранилище (как это делает начальная инициализация).</summary>
    public async Task<UserContext> CreateAdminAsync()
    {
        var admin = UserAccount.CreateAdmin(Admin, "+79990000000", Get<IPasswordHasher>().Hash(AdminPassword),
            Clock.GetUtcNow());
        Get<IRepository<UserAccount>>().Add(admin);
        await Get<IUnitOfWork>().SaveChangesAsync();
        return new UserContext(admin.Id, Role.Admin, null, Guid.NewGuid());
    }

    public async Task<UserContext> LoginAsync(string login, string password)
    {
        var res = await Accounts.LoginAsync(login, password, TestClients.Default);
        var info = res.Session!;
        return new UserContext(info.AccountId, info.Role, info.CustomerId, info.SessionId);
    }
}
