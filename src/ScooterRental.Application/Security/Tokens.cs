using System.Security.Cryptography;
using System.Text;

namespace ScooterRental.Application.Security;

public static class Tokens
{
    /// <summary>Криптостойкий случайный токен в base64url (по умолчанию 256 бит).</summary>
    public static string NewToken(int bytes = 32)
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>В хранилище лежит только хеш токена: утечка хранилища не раскрывает рабочие токены.</summary>
    public static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
