namespace ScooterRental.Application.Common;

/// <summary>Ошибка сценария использования. Код попадает в ответ API, сообщение показывается пользователю.</summary>
public class AppException : Exception
{
    public AppException(string code, string message) : base(message) => Code = code;
    public string Code { get; }
}

public sealed class ValidationException : AppException
{
    public ValidationException(string message) : base("validation", message) { }
    public ValidationException(IEnumerable<string> errors) : base("validation", string.Join("; ", errors)) { }
}

public sealed class AuthenticationFailedException : AppException
{
    public AuthenticationFailedException(string message) : base("auth", message) { }
}

public sealed class ForbiddenException : AppException
{
    public ForbiddenException(string message = "Недостаточно прав") : base("forbidden", message) { }
}

public sealed class NotFoundException : AppException
{
    public NotFoundException(string message) : base("not_found", message) { }
}

public sealed class ConflictException : AppException
{
    public ConflictException(string message) : base("conflict", message) { }
}

public sealed class TooManyRequestsException : AppException
{
    public TooManyRequestsException(string message) : base("too_many_requests", message) { }
}

public sealed class CaptchaRequiredException : AppException
{
    public CaptchaRequiredException() : base("captcha_required", "Решите задачу, чтобы подтвердить, что вы не робот") { }
}
