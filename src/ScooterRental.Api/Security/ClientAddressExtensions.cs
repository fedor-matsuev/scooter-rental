using ScooterRental.Application.Security;

namespace ScooterRental.Api.Security;

public static class ClientAddressExtensions
{
    /// <summary>
    /// Единственное место, где адрес клиента берётся из запроса. Используется только адрес TCP-соединения:
    /// заголовкам X-Forwarded-For верить нельзя, их подделывает кто угодно (сервер слушает только localhost).
    /// </summary>
    public static ClientAddress GetClientAddress(this HttpContext ctx)
        => ClientAddress.From(ctx.Connection.RemoteIpAddress);
}
