using KiraTakip.Authorization;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;

namespace KiraTakip.Web.Authorization;

public class DocumentAccessPolicy(
    ICurrentUserPermissionService permissionService,
    ICurrentUserContext currentUserContext) : IDocumentAccessPolicy
{
    public async Task<DocumentAccessContext> GetAsync(
        DocumentOperation operation,
        CancellationToken cancellationToken = default)
    {
        var tenantId = currentUserContext.IsKiraciUser ? currentUserContext.TenantId : null;

        if (operation == DocumentOperation.UploadLeaseDraft)
        {
            var draftAllowed = await permissionService.HasPermissionAsync(
                PermissionCatalog.Lease.UploadDraftDocument,
                cancellationToken);
            var isApprover = draftAllowed && await permissionService.HasPermissionAsync(
                PermissionCatalog.Lease.Approve,
                cancellationToken);
            return new DocumentAccessContext(
                draftAllowed ? [DocumentOwnerType.Lease] : [],
                tenantId,
                isApprover);
        }

        var canEdit = operation == DocumentOperation.Modify;
        var allowedOwnerTypes = new List<DocumentOwnerType>();

        var tenantAllowed = canEdit
            ? await permissionService.HasPermissionAsync(PermissionCatalog.Tenant.Edit, cancellationToken)
            : await permissionService.HasModuleAccessAsync(PermissionCatalog.Tenant.Module, cancellationToken);
        if (tenantAllowed)
            allowedOwnerTypes.Add(DocumentOwnerType.Tenant);

        var leaseAllowed = (canEdit
                ? await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Edit, cancellationToken)
                : await permissionService.HasModuleAccessAsync(PermissionCatalog.Lease.Module, cancellationToken))
            || (!canEdit && await permissionService.HasModuleAccessAsync(
                PermissionCatalog.TenantPortal.Lease.Module, cancellationToken));
        if (leaseAllowed)
            allowedOwnerTypes.Add(DocumentOwnerType.Lease);

        var paymentAllowed = (canEdit
                ? await permissionService.HasPermissionAsync(PermissionCatalog.Payment.UploadReceipt, cancellationToken)
                : await permissionService.HasModuleAccessAsync(PermissionCatalog.Payment.Module, cancellationToken))
            || (!canEdit && (await permissionService.HasModuleAccessAsync(
                    PermissionCatalog.TenantPortal.Payment.Module, cancellationToken)
                || await permissionService.HasModuleAccessAsync(
                    PermissionCatalog.TenantPortal.Charge.Module, cancellationToken)));
        if (paymentAllowed)
            allowedOwnerTypes.Add(DocumentOwnerType.Payment);

        return new DocumentAccessContext(allowedOwnerTypes, tenantId);
    }
}
