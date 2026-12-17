using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Common;

namespace KiraTakip.Repositories.Interfaces.Pricing;

public interface IReferenceRateRepository : IRepositoryBase<ReferenceRate>
{
    Task<List<ReferenceRate>> GetListAsync(ReferenceRateType? type);
    Task<ReferenceRate?> FindAsync(ReferenceRateType type, int? year, int? month);
}
