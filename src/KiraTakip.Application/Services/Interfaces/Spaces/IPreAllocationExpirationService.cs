using KiraTakip.Models.Dtos.Space;

namespace KiraTakip.Services.Interfaces.Spaces;

public interface IPreAllocationExpirationService
{
    Task<List<int>> FindCandidatesAsync(FindPreAllocationExpirationCandidatesInput input);
    Task<bool> ExpireAsync(ExpirePreAllocationInput input);
}
