using KiraTakip.Data;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Pricing;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Pricing;

public class ReferenceRateRepository(ApplicationDbContext ctx) : RepositoryBase<ReferenceRate>(ctx), IReferenceRateRepository
{
    public Task<List<ReferenceRate>> GetListAsync(ReferenceRateType? type)
        => _dbSet.AsNoTracking()
            .Where(r => type == null || r.RateType == type)
            .OrderBy(r => r.RateType)
            .ThenByDescending(r => r.Year)
            .ThenByDescending(r => r.Month)
            .ToListAsync();

    public Task<ReferenceRate?> FindAsync(ReferenceRateType type, int? year, int? month)
        => _dbSet.FirstOrDefaultAsync(r => r.RateType == type && r.Year == year && r.Month == month);
}
