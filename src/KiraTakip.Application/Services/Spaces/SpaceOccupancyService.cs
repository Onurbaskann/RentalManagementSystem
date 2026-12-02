using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Services.Spaces;

public class SpaceOccupancyService(
    ISpaceRepository spaceRepository,
    ILeaseRepository leaseRepository,
    IPreAllocationRepository preAllocationRepository,
    IBusinessClock clock) : ISpaceOccupancyService
{
    public async Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesAsync(IReadOnlyCollection<string> rootPaths)
    {
        if (rootPaths.Count == 0)
            return new Dictionary<int, SpaceOccupancyState>();

        var rows = await spaceRepository.GetOccupancyRowsAsync(rootPaths);
        return await GetStatesAsync(rootPaths, rows);
    }

    public async Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesAsync(
        IReadOnlyCollection<string> rootPaths, IReadOnlyList<SpaceOccupancyRow> rows)
    {
        if (rows.Count == 0)
            return new Dictionary<int, SpaceOccupancyState>();

        var now = clock.Now;
        var today = now.Date;
        var records = (await leaseRepository.GetLeaseOccupancyAsync(rootPaths, today, today))
            .Concat(await preAllocationRepository.GetActiveByPathsAsync(rootPaths, now))
            .ToList();

        return SpaceOccupancyPolicy.DetermineStates(
            rows.Select(r => (r.Id, r.Path, r.Usage, r.IsActive)).ToList(),
            records,
            today,
            now);
    }
}
