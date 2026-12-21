using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using ScooterRental.Application.Common;
using ScooterRental.Domain.Common;

namespace ScooterRental.Api.Security;

/// <summary>
/// Единая точка превращения исключений в ответы. Наружу уходят только код и понятное сообщение;
/// трассировка стека и детали БД никогда не попадают в ответ (OWASP: обработка ошибок).
/// </summary>
public sealed class ApiExceptionHandler : IExceptionHandler
{
    private readonly ILogger<ApiExceptionHandler> _log;

    public ApiExceptionHandler(ILogger<ApiExceptionHandler> log) => _log = log;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        var ctx = httpContext;
        var ex = exception;
        var (status, code, message) = ex switch
        {
            CaptchaRequiredException e => (400, e.Code, e.Message),
            ValidationException e => (400, e.Code, e.Message),
            AuthenticationFailedException e => (401, e.Code, e.Message),
            ForbiddenException e => (403, e.Code, e.Message),
            NotFoundException e => (404, e.Code, e.Message),
            ConflictException e => (409, e.Code, e.Message),
            TooManyRequestsException e => (429, e.Code, e.Message),
            DomainException e => (422, "domain", e.Message),
            DbUpdateConcurrencyException => (409, "conflict", "Данные только что изменились. Повторите действие"),
            DbUpdateException => (409, "conflict", "Операция конфликтует с текущими данными"),
            BadHttpRequestException => (400, "bad_request", "Некорректный запрос"),
            _ => (500, "server_error", "Внутренняя ошибка сервера"),
        };

        if (status >= 500) _log.LogError(ex, "Необработанная ошибка");
        else if (_log.IsEnabled(LogLevel.Information))
            _log.LogInformation("{Type}: {Message}", ex.GetType().Name, ex.Message);

        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new { code, message }, cancellationToken);
        return true;
    }
}
