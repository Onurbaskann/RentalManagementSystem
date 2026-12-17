using KiraTakip.Models.Dtos.Pricing;

namespace KiraTakip.Services.Interfaces.Pricing;

public interface IReferenceRateService
{
    Task<List<ReferenceRateDto>> GetListAsync(ListReferenceRatesInput input);
    Task<ReferenceRateDto?> GetAsync(GetReferenceRateInput input);
    Task<decimal?> GetKdvRateAsync();
    Task<decimal?> GetTufeRateAsync(GetTufeRateInput input);
    Task<int> SaveAsync(SaveReferenceRateInput input);
    Task DeleteAsync(DeleteReferenceRateInput input);
}
