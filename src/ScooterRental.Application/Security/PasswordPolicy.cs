using ScooterRental.Application.Common;

namespace ScooterRental.Application.Security;

/// <summary>
/// Политика паролей по NIST SP 800-63B: длина важнее сложности, правила состава
/// («обязательно цифра и спецсимвол») не применяются, зато есть проверка по списку слабых паролей.
/// </summary>
public sealed class PasswordPolicy
{
    public const int MinLength = 12;     // NIST Rev.4: 15, если пароль — единственный фактор
    public const int MaxLength = 128;

    // В реальной системе здесь подгружается список утёкших паролей (например, топ-100 000).
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "password1234", "123456789012", "qwerty123456", "qwertyuiop[]",
        "iloveyou1234", "admin1234567", "парольпароль", "йцукенгшщзх",
        "111111111111", "000000000000", "123456789123"
    };

    public IReadOnlyList<string> Validate(string? password, string? login = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
        {
            errors.Add($"Пароль должен быть не короче {MinLength} символов");
        }
        else if (password.Length > MaxLength)
        {
            errors.Add($"Пароль не должен быть длиннее {MaxLength} символов");
        }
        else
        {
            if (Common.Contains(password) || password.Distinct().Count() < 4)
                errors.Add("Слишком простой пароль, придумайте другой");
            if (!string.IsNullOrEmpty(login) && login.Length >= 3
                && password.Contains(login, StringComparison.OrdinalIgnoreCase))
                errors.Add("Пароль не должен содержать логин");
        }
        return errors;
    }

    public void EnsureValid(string? password, string? login = null)
    {
        var errors = Validate(password, login);
        if (errors.Count > 0) throw new ValidationException(errors);
    }
}
