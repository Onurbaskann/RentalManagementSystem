using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.ChargeType;

namespace KiraTakip.Services.Interfaces.Charges;

public interface IChargeTypeService
{
    Task<List<ChargeTypeListItemDto>> GetListAsync();
    Task<PagedResult<ChargeTypeListItemDto>> GetPagedListAsync(TableQuery query);
    Task<KiraTakip.Models.Entities.ChargeType?> GetByIdAsync(GetChargeTypeByIdInput input);
    Task<int> GetNextSortOrderAsync();
    Task<int> CreateAsync(CreateInput input);
    Task UpdateAsync(EditInput input);
    Task<bool> ToggleStatusAsync(ToggleChargeTypeStatusInput input);
    Task ChangeSortOrderAsync(ChangeChargeTypeSortOrderInput input);
}
