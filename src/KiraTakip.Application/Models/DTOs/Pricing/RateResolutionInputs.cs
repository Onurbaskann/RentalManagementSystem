using KiraTakip.Services.Interfaces.Pricing;

namespace KiraTakip.Models.Dtos.Pricing;

public sealed record ResolveRateInput(
    int? LeaseId, int? TenantId, int SpaceId, int ChargeTypeId, DateTime Period);

public sealed record ResolveSpaceRateInput(int SpaceId, int TenantCategoryId, int ChargeTypeId, DateTime Period);

public sealed record ResolveSpaceRateForFreezeInput(int SpaceId, int TenantCategoryId, int ChargeTypeId, int FreezeYear);

public sealed record ResolveRatesBatchInput(IReadOnlyCollection<RateResolutionRequest> Requests);
