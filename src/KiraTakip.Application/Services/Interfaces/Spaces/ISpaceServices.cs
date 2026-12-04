using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;

namespace KiraTakip.Services.Interfaces.Spaces;

public interface ISpaceService
{
    Task<List<SpaceTreeRow>> GetRootsAsync();
    Task<SpaceRootPageDto> GetRootPageAsync(TableQuery query);
    Task<bool> CanCreateRootAsync();
    Task<List<SpaceOccupancyNodeDto>> GetOccupancyNodesAsync();
    Task<List<SpaceOptionDto>> GetActiveOptionsAsync();
    Task<SpaceTreeNodeDto> GetTreeAsync(int spaceId);
    Task<SpaceDetailDto> GetDetailAsync(int spaceId);
    Task<SpaceReservationRuleDto?> GetReservationRuleAsync(int spaceId);
    Task<List<SpaceDescendantReservationRuleDto>> GetDescendantReservationRulesAsync(int spaceId);
    Task<SpaceEditLockInfoDto> GetEditLockInfoAsync(int spaceId);
    Task<List<SpaceHistoryDto>> GetHistoryAsync(int spaceId);
    Task<SpaceSaveResult> CreateAsync(CreateSpaceInput input);
    Task<SpaceSaveResult> UpdateAsync(UpdateSpaceInput input);
    Task<SpaceAddressInput?> GetAddressAsync(int spaceId);
    Task UpdateAddressAsync(int spaceId, SpaceAddressInput address);
    Task DeactivateAsync(int spaceId);
    Task ActivateAsync(int spaceId);
    Task<SpaceDeletePreviewDto> GetDeletePreviewAsync(int spaceId);
    Task DeleteAsync(int spaceId);
}

public interface ISpaceTypeService
{
    Task<List<SpaceTypeDto>> GetListAsync();
    Task<int> CreateAsync(SpaceTypeInput input);
    Task UpdateAsync(int id, SpaceTypeInput input);
    Task<bool> ToggleStatusAsync(int id);
    Task<SpaceTypeDeleteResult> DeleteAsync(int id);
}

public interface ISpaceAttributeService
{
    Task<List<SpaceAttributeDto>> GetListAsync();
    Task<int> CreateAsync(SpaceAttributeInput input);
    Task UpdateAsync(int id, SpaceAttributeInput input);
    Task<bool> ToggleStatusAsync(int id);
    Task DeleteAsync(int id);
    Task<List<SpaceAttributeValueDto>> GetValuesAsync(int spaceId);
    Task SaveValuesAsync(int spaceId, IReadOnlyList<SpaceAttributeValueInput> values);
    Task<List<SpaceAttributeDto>> GetTypeSuggestionsAsync(int spaceTypeId);
}

public interface ISpaceRateService
{
    Task<List<SpaceRateDto>> GetListAsync(int spaceId);
    Task<List<SpaceDescendantRateDto>> GetDescendantRatesAsync(int spaceId);
    Task<int> SaveAsync(SpaceRateInput input);
    Task DeleteAsync(int expectedSpaceId, int rateId);
}
