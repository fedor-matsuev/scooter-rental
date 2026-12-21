using ScooterRental.Application.Abstractions;
using ScooterRental.Application.Common;
using ScooterRental.Domain.Fleet;

namespace ScooterRental.Application.Rentals;

/// <summary>Чтение парка и станций (отдельно от сценариев изменения — упрощённый CQRS).</summary>
public sealed class FleetQueries
{
    private readonly IRepository<Vehicle> _vehicles;
    private readonly IRepository<Station> _stations;

    public FleetQueries(IRepository<Vehicle> vehicles, IRepository<Station> stations)
    {
        _vehicles = vehicles;
        _stations = stations;
    }

    public async Task<IReadOnlyList<StationDto>> StationsAsync(CancellationToken ct = default)
        => (await _stations.ListAsync(null, ct)).OrderBy(s => s.Name)
            .Select(s => new StationDto(s.Id, s.Name, s.Capacity, s.Occupied)).ToList();

    public async Task<IReadOnlyList<VehicleDto>> VehiclesAsync(CancellationToken ct = default)
    {
        var stations = (await _stations.ListAsync(null, ct)).ToDictionary(s => s.Id);
        return (await _vehicles.ListAsync(null, ct)).OrderBy(v => v.Code).Select(v => new VehicleDto(
            v.Id, v.Code, v.Model, v.TypeName, v.Status.ToString(),
            v is ElectricScooter s ? s.ChargePercent : null,
            v.StationId,
            v.StationId is { } sid && stations.TryGetValue(sid, out var st) ? st.Name : null)).ToList();
    }
}
