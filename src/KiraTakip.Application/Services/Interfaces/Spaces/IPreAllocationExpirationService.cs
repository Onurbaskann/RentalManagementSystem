namespace KiraTakip.Services.Interfaces.Spaces;

public interface IPreAllocationExpirationService
{
    Task<List<int>> FindCandidatesAsync(int batchSize);
    Task<bool> ExpireAsync(int preAllocationId);
}
