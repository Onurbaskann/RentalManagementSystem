using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.ManualCharge;

namespace KiraTakip.Services.Interfaces.Charges;

public interface IManualChargeService
{
    Task<PagedResult<ManualChargeListItemDto>> GetPageAsync(GetManualChargesPageInput input);
    Task<int> GetCancelledCountAsync();
    Task CreateAsync(CreateManualChargeInput input);
    Task CancelAsync(CancelManualChargeInput input);
    Task<List<LeaseDropdownDto>> GetActiveLeasesAsync();
    Task<List<ChargeTypeLookupDto>> GetManualChargeTypesAsync();
    Task<List<ChargeSpaceOptionDto>> GetActiveSpacesAsync();
}
