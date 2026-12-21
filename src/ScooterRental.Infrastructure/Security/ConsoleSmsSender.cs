using ScooterRental.Application.Abstractions;
using ScooterRental.Domain.Common;

namespace ScooterRental.Infrastructure.Security;

/// <summary>
/// ТОЛЬКО ДЛЯ РАЗРАБОТКИ: «отправляет» SMS в консоль сервера, чтобы код можно было увидеть без реального шлюза.
/// В промышленной системе реализуется <see cref="ISmsSender"/> для SMS-шлюза; остальной код не меняется.
/// </summary>
public sealed class ConsoleSmsSender : ISmsSender
{
    public void Send(string phone, string text)
        => Console.WriteLine($"[SMS → {PhoneNumber.Mask(phone)}] {text}");
}
