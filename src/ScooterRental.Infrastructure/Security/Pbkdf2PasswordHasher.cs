using System.Security.Cryptography;
using ScooterRental.Application.Abstractions;

namespace ScooterRental.Infrastructure.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256, 600 000 итераций (минимум OWASP Password Storage Cheat Sheet для этого алгоритма),
/// соль 16 байт на каждый пароль. Argon2id предпочтительнее, но в .NET его нет «из коробки».
/// Формат строки: pbkdf2-sha256$итерации$соль$хеш — параметры хранятся рядом, поэтому их можно усиливать:
/// при следующем входе хеш тихо пересчитывается (NeedsRehash).
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const string Prefix = "pbkdf2-sha256";
    private const int SaltSize = 16;
    private const int HashSize = 32;

    private readonly int _iterations;

    public Pbkdf2PasswordHasher(int iterations = 600_000) => _iterations = iterations;

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, _iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Prefix}${_iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool Verify(string password, string stored)
    {
        if (!TryParse(stored, out var iterations, out var salt, out var expected)) return false;
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);    // сравнение за постоянное время
    }

    public bool NeedsRehash(string stored)
        => !TryParse(stored, out var iterations, out _, out _) || iterations < _iterations;

    private static bool TryParse(string stored, out int iterations, out byte[] salt, out byte[] hash)
    {
        iterations = 0;
        salt = hash = Array.Empty<byte>();
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix || !int.TryParse(parts[1], out iterations)
            || iterations is < 1 or > 10_000_000) return false;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            hash = Convert.FromBase64String(parts[3]);
            return salt.Length >= 8 && hash.Length >= 16;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
