using KiraTakip.Models.Dtos.Space;

namespace KiraTakip.Services.Interfaces.Spaces;

public interface IPreAllocationService
{
    Task<PagedResult<PreAllocationDto>> GetPageAsync(GetPreAllocationsPageInput input);
    Task<PreAllocationDto> GetByIdAsync(GetPreAllocationByIdInput input);
    Task<List<SpaceOptionDto>> GetCreatableSpacesAsync();
    Task<int> CreateAsync(CreatePreAllocationInput input);
    Task ExtendAsync(ExtendPreAllocationInput input);
    Task CancelAsync(CancelPreAllocationInput input);
}
