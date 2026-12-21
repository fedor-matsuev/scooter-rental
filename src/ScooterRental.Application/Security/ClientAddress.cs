using System.Net;
using System.Net.Sockets;

namespace ScooterRental.Application.Security;

/// <summary>
/// Адрес клиента как объект-значение (вместо «голой» строки, которая гуляла по сервисам).
/// Инкапсулирует два правила: как адрес сравнивается для ограничений частоты (<see cref="Key"/>)
/// и как он записывается в журнал (<see cref="Masked"/>).
/// IP-адрес — персональные данные, поэтому в журнал попадает только усечённая форма: IPv4 до /24, IPv6 до /48.
/// Для ограничений IPv6 берётся по /64: иначе у владельца одной подсети миллиарды адресов и лимиты обходятся.
/// </summary>
public sealed record ClientAddress
{
    public static readonly ClientAddress Unknown = new("unknown", "unknown");

    private ClientAddress(string key, string masked)
    {
        Key = key;
        Masked = masked;
    }

    /// <summary>Нормализованный ключ для лимитов и блокировок (IPv4 целиком, IPv6 — подсеть /64).</summary>
    public string Key { get; }

    /// <summary>Усечённая форма для журнала аудита; по ней человека не определить.</summary>
    public string Masked { get; }

    public static ClientAddress From(IPAddress? address)
    {
        if (address is null) return Unknown;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();   // ::ffff:1.2.3.4 — это тот же клиент, что 1.2.3.4

        var bytes = address.GetAddressBytes();
        switch (address.AddressFamily)
        {
            case AddressFamily.InterNetwork:
                return new ClientAddress(address.ToString(), $"{bytes[0]}.{bytes[1]}.{bytes[2]}.0/24");
            case AddressFamily.InterNetworkV6:
                return new ClientAddress(Prefix(bytes, 8) + "/64", Prefix(bytes, 6) + "/48");
            default:
                return Unknown;
        }
    }

    /// <summary>Разбор текста; всё, что не является IP-адресом, превращается в <see cref="Unknown"/>.</summary>
    public static ClientAddress Parse(string? text)
        => IPAddress.TryParse(text, out var address) ? From(address) : Unknown;

    private static string Prefix(byte[] bytes, int keep)
    {
        var copy = new byte[16];
        Array.Copy(bytes, copy, keep);                                   // остальное — нули
        return new IPAddress(copy).ToString();
    }

    public override string ToString() => Masked;
}
