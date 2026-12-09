using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Services.Interfaces.Leases;

public interface ILeaseExpirationService
{
    Task<List<int>> FindCandidatesAsync(FindLeaseExpirationCandidatesInput input);
    Task<bool> ExpireAsync(ExpireLeaseInput input);
}
