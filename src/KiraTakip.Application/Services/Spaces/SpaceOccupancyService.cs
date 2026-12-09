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
    public async Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesAsync(GetSpaceOccupancyStatesInput input)
    {
        if (input.RootPaths.Count == 0)
            return new Dictionary<int, SpaceOccupancyState>();

        var rows = await spaceRepository.GetOccupancyRowsAsync(input.RootPaths);
        return await GetStatesForRowsAsync(new GetSpaceOccupancyStatesForRowsInput(input.RootPaths, rows));
    }

    public async Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesForRowsAsync(GetSpaceOccupancyStatesForRowsInput input)
    {
        if (input.Rows.Count == 0)
            return new Dictionary<int, SpaceOccupancyState>();

        var now = clock.Now;
        var today = now.Date;
        var records = (await leaseRepository.GetLeaseOccupancyAsync(input.RootPaths, today, today))
            .Concat(await preAllocationRepository.GetActiveByPathsAsync(input.RootPaths, now))
            .ToList();

        return SpaceOccupancyPolicy.DetermineStates(
            input.Rows.Select(r => (r.Id, r.Path, r.Usage, r.IsActive)).ToList(),
            records,
            today,
            now);
    }
}
