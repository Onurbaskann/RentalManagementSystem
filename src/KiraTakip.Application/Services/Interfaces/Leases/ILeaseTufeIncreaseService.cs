using KiraTakip.Models.Dtos.Lease;

namespace KiraTakip.Services.Interfaces.Leases;

public interface ILeaseTufeIncreaseService
{
    Task<IReadOnlyList<PendingTufeIncreaseDto>> GetPendingAsync();
    Task<int> GetPendingCountAsync();
    Task<LeaseTufeIncreasePreviewDto?> GetPreviewAsync(GetLeaseTufeIncreaseInput input);
    Task ApplyAsync(ApplyLeaseTufeIncreaseInput input);
    Task SkipAsync(SkipLeaseTufeIncreaseInput input);
}
