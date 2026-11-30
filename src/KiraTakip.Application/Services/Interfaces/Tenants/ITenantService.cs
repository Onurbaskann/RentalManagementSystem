using KiraTakip.Models.Dtos;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Tenant;

namespace KiraTakip.Services.Interfaces.Tenants;

public interface ITenantService
{
    Task<List<TenantListItemDto>> GetAllAsync();
    Task<PagedResult<TenantListItemDto>> GetPagedAsync(GetPagedTenantsInput input);
    Task<TenantDetailsDto> GetDetailsAsync(GetTenantDetailsInput input);
    Task<TenantDetailsDto> GetProfileAsync(GetTenantProfileInput input);
    /// <summary>Bağımsız kiracı kaydı yalnız global erişimli kullanıcıya açıktır.</summary>
    bool CanCreate();
    Task<CreatedTenantDto> CreateAsync(CreateTenantInput input);
    Task UpdateAsync(UpdateTenantInput input);
    Task DeleteAsync(int id);
    Task<string> GenerateTenantNoAsync();
    Task<bool> IsInactiveAsync(CheckTenantInactiveInput input, CancellationToken ct = default);
}
