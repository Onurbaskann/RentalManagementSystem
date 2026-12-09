using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Space;

namespace KiraTakip.Services.Interfaces.Spaces;

public interface ISpaceOccupancyService
{
    Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesAsync(GetSpaceOccupancyStatesInput input);
    Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesForRowsAsync(GetSpaceOccupancyStatesForRowsInput input);
}
