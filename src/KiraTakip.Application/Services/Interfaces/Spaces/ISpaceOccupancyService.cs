using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos.Space;

namespace KiraTakip.Services.Interfaces.Spaces;

public interface ISpaceOccupancyService
{
    Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesAsync(IReadOnlyCollection<string> rootPaths);
    Task<IReadOnlyDictionary<int, SpaceOccupancyState>> GetStatesAsync(
        IReadOnlyCollection<string> rootPaths, IReadOnlyList<SpaceOccupancyRow> rows);
}
