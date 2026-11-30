using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;

namespace KiraTakip.Tests;

internal sealed class PaymentTestDocumentAccessPolicy : IDocumentAccessPolicy
{
    public Task<DocumentAccessContext> GetAsync(
        DocumentOperation operation,
        CancellationToken cancellationToken = default)
        => Task.FromResult(new DocumentAccessContext(
            [DocumentOwnerType.Tenant, DocumentOwnerType.Payment, DocumentOwnerType.Lease]));
}

internal sealed class PaymentTestUserContext(string userId = "test-user") : ICurrentUserContext
{
    public string? UserId => userId;
    public UserType? UserType => KiraTakip.Models.Enums.UserType.Internal;
    public int? TenantId => null;
    public bool IsKiraciUser => false;
    public bool IsSuperAdmin => false;
}
