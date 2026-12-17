using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Identity;

namespace KiraTakip.Tests;

internal sealed class ReservationTestUserContext(
    string? userId,
    string? displayName = "Talep Sahibi",
    string? emailAddress = "talep.sahibi@test.local",
    int? tenantId = null) : ICurrentUserContext
{
    public string? UserId => userId;
    public string? DisplayName => displayName;
    public string? EmailAddress => emailAddress;
    public UserType? UserType => tenantId.HasValue
        ? KiraTakip.Models.Enums.UserType.Tenant
        : KiraTakip.Models.Enums.UserType.Internal;
    public int? TenantId => tenantId;
    public bool IsKiraciUser => tenantId.HasValue;
    public bool IsSuperAdmin => false;
}
