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
    Task<SpaceTreeNodeDto> GetTreeAsync(GetSpaceTreeInput input);
    Task<SpaceDetailDto> GetDetailAsync(GetSpaceDetailInput input);
    Task<SpaceReservationRuleDto?> GetReservationRuleAsync(GetSpaceReservationRuleInput input);
    Task<List<SpaceDescendantReservationRuleDto>> GetDescendantReservationRulesAsync(GetSpaceDescendantReservationRulesInput input);
    Task<SpaceEditLockInfoDto> GetEditLockInfoAsync(GetSpaceEditLockInfoInput input);
    Task<List<SpaceHistoryDto>> GetHistoryAsync(GetSpaceHistoryInput input);
    Task<SpaceSaveResult> CreateAsync(CreateSpaceInput input);
    Task<SpaceSaveResult> UpdateAsync(UpdateSpaceInput input);
    Task<SpaceAddressInput?> GetAddressAsync(GetSpaceAddressInput input);
    Task UpdateAddressAsync(UpdateSpaceAddressInput input);
    Task DeactivateAsync(DeactivateSpaceInput input);
    Task ActivateAsync(ActivateSpaceInput input);
    Task<SpaceDeletePreviewDto> GetDeletePreviewAsync(GetSpaceDeletePreviewInput input);
    Task DeleteAsync(DeleteSpaceInput input);
}

public interface ISpaceTypeService
{
    Task<List<SpaceTypeDto>> GetListAsync();
    Task<int> CreateAsync(SpaceTypeInput input);
    Task UpdateAsync(UpdateSpaceTypeInput input);
    Task<bool> ToggleStatusAsync(ToggleSpaceTypeStatusInput input);
    Task<SpaceTypeDeleteResult> DeleteAsync(DeleteSpaceTypeInput input);
}

public interface ISpaceAttributeService
{
    Task<List<SpaceAttributeDto>> GetListAsync();
    Task<int> CreateAsync(SpaceAttributeInput input);
    Task UpdateAsync(UpdateSpaceAttributeInput input);
    Task<bool> ToggleStatusAsync(ToggleSpaceAttributeStatusInput input);
    Task DeleteAsync(DeleteSpaceAttributeInput input);
    Task<List<SpaceAttributeValueDto>> GetValuesAsync(GetSpaceAttributeValuesInput input);
    Task SaveValuesAsync(SaveSpaceAttributeValuesInput input);
    Task<List<SpaceAttributeDto>> GetTypeSuggestionsAsync(GetSpaceTypeAttributeSuggestionsInput input);
}

public interface ISpaceRateService
{
    Task<List<SpaceRateDto>> GetListAsync(GetSpaceRatesInput input);
    Task<List<SpaceDescendantRateDto>> GetDescendantRatesAsync(GetSpaceDescendantRatesInput input);
    Task<decimal?> GetDefaultKdvRateAsync();
    Task<int> SaveAsync(SpaceRateInput input);
    Task DeleteAsync(DeleteSpaceRateInput input);
}
