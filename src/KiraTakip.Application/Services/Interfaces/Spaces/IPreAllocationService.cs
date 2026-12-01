using KiraTakip.Models.Dtos.Space;

namespace KiraTakip.Services.Interfaces.Spaces;

public interface IPreAllocationService
{
    Task<PagedResult<PreAllocationDto>> GetPageAsync(TableQuery query, PreAllocationFilter filter);
    Task<PreAllocationDto> GetByIdAsync(int id);
    Task<List<SpaceOptionDto>> GetCreatableSpacesAsync();
    Task<int> CreateAsync(CreatePreAllocationInput input);
    Task ExtendAsync(int id, DateTime newHoldUntil);
    Task CancelAsync(int id, string? reason);
}
