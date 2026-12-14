using KiraTakip.Models.Dtos.Store;

namespace KiraTakip.Services.Interfaces.Payments;

public interface IStoreService
{
    Task<PagedResult<StoreListItemDto>> GetPagedListAsync(TableQuery query);
    Task<StoreDetailDto?> GetDetailAsync(GetStoreDetailInput input);
    Task<int> CreateAsync(CreateStoreInput input);
    Task UpdateAsync(UpdateStoreInput input);
    Task<bool> ToggleStatusAsync(ToggleStoreStatusInput input);
    Task ReplaceAccountAsync(CreateStoreAccountVersionInput input);
    Task DeactivateAccountAsync(DeactivateStoreAccountInput input);
}
