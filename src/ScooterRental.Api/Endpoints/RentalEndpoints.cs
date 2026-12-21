using ScooterRental.Api.Security;
using ScooterRental.Application.Admin;
using ScooterRental.Application.Rentals;

namespace ScooterRental.Api.Endpoints;

public static class RentalEndpoints
{
    public static void MapRentalEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api").RequireAuthorization();

        g.MapGet("/stations", async (FleetQueries q, HttpContext ctx) => Results.Ok(await q.StationsAsync(ctx.RequestAborted)));
        g.MapGet("/vehicles", async (FleetQueries q, HttpContext ctx) => Results.Ok(await q.VehiclesAsync(ctx.RequestAborted)));

        g.MapPost("/wallet/topup", async (TopUpRequest r, WalletService wallet, HttpContext ctx)
            => Results.Ok(await wallet.TopUpAsync(ctx.User.ToContext(), r.Amount, ctx.RequestAborted)));

        g.MapGet("/rentals", async (RentalService rentals, HttpContext ctx)
            => Results.Ok(await rentals.HistoryAsync(ctx.User.ToContext(), ctx.RequestAborted)));

        // нет активной поездки — 204 без тела, а не 200 с пустым телом (QA-10)
        g.MapGet("/rentals/active", async (RentalService rentals, HttpContext ctx)
            => await rentals.ActiveAsync(ctx.User.ToContext(), ctx.RequestAborted) is { } active
                ? Results.Ok(active) : Results.NoContent());

        g.MapPost("/rentals", async (StartRentalRequest r, RentalService rentals, HttpContext ctx)
            => Results.Ok(await rentals.StartAsync(ctx.User.ToContext(), r.VehicleId, ctx.RequestAborted)));

        g.MapPost("/rentals/finish", async (FinishRentalRequest r, RentalService rentals, HttpContext ctx)
            => Results.Ok(await rentals.FinishAsync(ctx.User.ToContext(), r.StationId, r.DistanceKm, ctx.RequestAborted)));
    }

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin").RequireAuthorization("Admin");   // роль проверяется и здесь, и в сервисе

        g.MapPost("/stations", async (AddStationRequest r, AdminService admin, HttpContext ctx)
            => Results.Ok(await admin.AddStationAsync(ctx.User.ToContext(), r.Name, r.Capacity, ctx.RequestAborted)));

        g.MapPost("/vehicles", async (AddVehicleRequest r, AdminService admin, HttpContext ctx)
            => Results.Ok(new
            {
                id = await admin.AddVehicleAsync(ctx.User.ToContext(), r.Kind, r.Code, r.Model, r.StationId, r.Gears,
                    ctx.RequestAborted)
            }));

        g.MapPost("/vehicles/{id:guid}/maintenance", async (Guid id, AdminService admin, HttpContext ctx) =>
        {
            await admin.MaintenanceAsync(ctx.User.ToContext(), id, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        g.MapPost("/vehicles/{id:guid}/service-done", async (Guid id, AdminService admin, HttpContext ctx) =>
        {
            await admin.FinishMaintenanceAsync(ctx.User.ToContext(), id, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        g.MapPost("/vehicles/{id:guid}/recharge", async (Guid id, AdminService admin, HttpContext ctx) =>
        {
            await admin.RechargeAsync(ctx.User.ToContext(), id, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        g.MapGet("/accounts", async (AdminService admin, HttpContext ctx)
            => Results.Ok(await admin.AccountsAsync(ctx.User.ToContext(), ctx.RequestAborted)));

        g.MapPost("/accounts/{id:guid}/block", async (Guid id, BlockRequest r, AdminService admin, HttpContext ctx) =>
        {
            await admin.SetBlockedAsync(ctx.User.ToContext(), id, r.Blocked, ctx.RequestAborted);
            return Results.Ok(new { ok = true });
        });

        g.MapGet("/revenue", async (AdminService admin, HttpContext ctx, int? days)
            => Results.Ok(await admin.RevenueAsync(ctx.User.ToContext(), days ?? 30, ctx.RequestAborted)));

        g.MapGet("/audit", async (AdminService admin, HttpContext ctx, int? count)
            => Results.Ok(await admin.AuditAsync(ctx.User.ToContext(), count ?? 50, ctx.RequestAborted)));
    }
}
