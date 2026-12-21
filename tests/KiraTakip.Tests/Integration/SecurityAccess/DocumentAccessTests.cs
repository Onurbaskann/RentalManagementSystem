using System.Reflection;
using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Tests.Integration.Security;
using KiraTakip.Web.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.SecurityAccess;

[Collection("Database collection")]
public sealed class DocumentAccessTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string OutOfScope = "Document.OutOfScope";
    private const string TenantOutOfScope = "Document.TenantOutOfScope";
    private const string Forbidden = "Document.Forbidden";

    private static readonly string[] InternalViewAndModify =
    [
        PermissionCatalog.Tenant.Module, PermissionCatalog.Lease.Module, PermissionCatalog.Payment.Module,
        PermissionCatalog.Tenant.Save, PermissionCatalog.Lease.Edit, PermissionCatalog.Payment.UploadReceipt
    ];

    private static readonly string[] InternalViewOnly =
    [
        PermissionCatalog.Tenant.Module, PermissionCatalog.Lease.Module, PermissionCatalog.Payment.Module
    ];

    private static readonly string[] PortalView =
    [
        PermissionCatalog.TenantPortal.Lease.Module, PermissionCatalog.TenantPortal.Payment.Module,
        PermissionCatalog.TenantPortal.Charge.Module
    ];

    private DocumentService Internal(PermissionScopeContext scope, params string[] permissions)
        => AccessServices.Documents(Ctx, scope, new AccessUserContext(), permissions.Length == 0 ? InternalViewAndModify : permissions);

    private DocumentService Portal(PermissionScopeContext scope, int tenantId, params string[] permissions)
        => AccessServices.Documents(Ctx, scope, new AccessUserContext("portal-user", tenantId), permissions);

    private async Task<(DocumentType Tenant, DocumentType Lease, DocumentType Payment)> TypesAsync()
        => (await AccessSeed.AddDocumentTypeAsync(Ctx, DocumentOwnerType.Tenant),
            await AccessSeed.AddDocumentTypeAsync(Ctx, DocumentOwnerType.Lease),
            await AccessSeed.AddDocumentTypeAsync(Ctx, DocumentOwnerType.Payment));

    private static UploadDocumentInput Upload(DocumentOwnerType owner, int ownerId, int typeId)
        => new(owner, ownerId, typeId, "belge.pdf", "application/pdf", [1, 2, 3]);

    [Fact]
    public async Task GetList_LeaseDocument_InScopeReturnsOutOfScopeForbidden()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var own = await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.A1.Lease.Id);
        await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.B.Lease.Id);
        var service = Internal(matrix.ScopeA());

        var list = await service.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, matrix.A1.Lease.Id));

        Assert.Equal([own.Id], list.Select(document => document.Id).ToList());
        await ScopeAssert.RejectsAsync(
            () => service.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, matrix.B.Lease.Id)),
            ErrorType.Forbidden, OutOfScope);
    }

    [Fact]
    public async Task GetList_PaymentDocument_FollowsLeaseSpaceScope()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var own = await AccessSeed.AddDocumentAsync(Ctx, types.Payment, DocumentOwnerType.Payment, matrix.A2.Payment.Id);
        await AccessSeed.AddDocumentAsync(Ctx, types.Payment, DocumentOwnerType.Payment, matrix.A1.Payment.Id);
        var service = Internal(matrix.ScopeA());

        var list = await service.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Payment, matrix.A2.Payment.Id));

        Assert.Equal([own.Id], list.Select(document => document.Id).ToList());
        var narrow = Internal(matrix.ScopeA1());
        await ScopeAssert.RejectsAsync(
            () => narrow.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Payment, matrix.A2.Payment.Id)),
            ErrorType.Forbidden, OutOfScope);
    }

    [Fact]
    public async Task GetList_NumericPrefixScope_DoesNotCoverLongerRootPaths()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.Prefix.Lease.Id);
        var service = Internal(matrix.ScopeNumericPrefix());

        await ScopeAssert.RejectsAsync(
            () => service.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, matrix.Prefix.Lease.Id)),
            ErrorType.Forbidden, OutOfScope);
    }

    [Fact]
    public async Task GetList_TenantDocument_FollowsD2TenantScope()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var own = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, matrix.A1.Tenant.Id);
        var other = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, matrix.B.Tenant.Id);
        var narrow = Internal(matrix.ScopeA1());
        var global = Internal(matrix.ScopeGlobal());

        var list = await narrow.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Tenant, matrix.A1.Tenant.Id));

        Assert.Equal([own.Id], list.Select(document => document.Id).ToList());
        await ScopeAssert.RejectsAsync(
            () => narrow.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Tenant, matrix.B.Tenant.Id)),
            ErrorType.Forbidden, OutOfScope);
        var globalList = await global.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Tenant, matrix.B.Tenant.Id));
        Assert.Equal([other.Id], globalList.Select(document => document.Id).ToList());
    }

    [Fact]
    public async Task GetList_TenantDocument_ReservationOnlyTenantClosedToNarrowOpenToGlobal()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, tenant, matrix.ChildA1);
        var document = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, tenant.Id);
        var request = new GetDocumentsInput(DocumentOwnerType.Tenant, tenant.Id);

        await ScopeAssert.RejectsAsync(() => Internal(matrix.ScopeA1()).GetListAsync(request), ErrorType.Forbidden, OutOfScope);
        await ScopeAssert.RejectsAsync(() => Internal(matrix.ScopeA()).GetListAsync(request), ErrorType.Forbidden, OutOfScope);
        var list = await Internal(matrix.ScopeGlobal()).GetListAsync(request);
        Assert.Equal([document.Id], list.Select(item => item.Id).ToList());
    }

    [Theory]
    [InlineData(LeaseStatus.Terminated)]
    [InlineData(LeaseStatus.Ended)]
    public async Task GetList_TenantDocument_ClosedLeaseTenantVisibleToNarrowUser(LeaseStatus closedStatus)
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "K");
        await AccessSeed.AddLeaseAsync(Ctx, tenant, closedStatus, matrix.ChildA1);
        var document = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, tenant.Id);

        var list = await Internal(matrix.ScopeA1())
            .GetListAsync(new GetDocumentsInput(DocumentOwnerType.Tenant, tenant.Id));

        Assert.Equal([document.Id], list.Select(item => item.Id).ToList());
        await ScopeAssert.RejectsAsync(
            () => Internal(matrix.ScopeB()).GetListAsync(new GetDocumentsInput(DocumentOwnerType.Tenant, tenant.Id)),
            ErrorType.Forbidden, OutOfScope);
    }

    [Fact]
    public async Task GetLists_MixedLeaseOwners_ReturnsOnlyAuthorizedWithSameKeyCount()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var sites = new[] { matrix.A1, matrix.A2, matrix.B, matrix.Prefix };
        foreach (var site in sites)
            await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, site.Lease.Id);
        var ownerIds = sites.Select(site => site.Lease.Id).ToList();

        var result = await Internal(matrix.ScopeA())
            .GetListsAsync(new GetDocumentsForOwnersInput(DocumentOwnerType.Lease, ownerIds));

        Assert.Equal(ownerIds.Order(), result.Keys.Order());
        Assert.Single(result[matrix.A1.Lease.Id]);
        Assert.Single(result[matrix.A2.Lease.Id]);
        Assert.Empty(result[matrix.B.Lease.Id]);
        Assert.Empty(result[matrix.Prefix.Lease.Id]);
    }

    [Fact]
    public async Task GetLists_MixedTenantOwners_HidesReservationOnlyAndOtherBranchTenants()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var reservationOnly = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, reservationOnly, matrix.ChildA1);
        var tenantIds = new[] { matrix.A1.Tenant.Id, matrix.A2.Tenant.Id, reservationOnly.Id, matrix.B.Tenant.Id };
        foreach (var tenantId in tenantIds)
            await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, tenantId);

        var result = await Internal(matrix.ScopeA1())
            .GetListsAsync(new GetDocumentsForOwnersInput(DocumentOwnerType.Tenant, tenantIds));

        Assert.Equal(tenantIds.Order(), result.Keys.Order());
        Assert.Single(result[matrix.A1.Tenant.Id]);
        Assert.Empty(result[matrix.A2.Tenant.Id]);
        Assert.Empty(result[reservationOnly.Id]);
        Assert.Empty(result[matrix.B.Tenant.Id]);
    }

    [Fact]
    public async Task GetLists_OwnerTypeWithoutPermission_Forbidden()
    {
        var matrix = await SeedAsync();
        var service = Internal(matrix.ScopeGlobal(), PermissionCatalog.Lease.Module);

        await ScopeAssert.RejectsAsync(
            () => service.GetListsAsync(new GetDocumentsForOwnersInput(DocumentOwnerType.Payment, [matrix.A1.Payment.Id])),
            ErrorType.Forbidden, Forbidden);
    }

    [Fact]
    public async Task Download_OutOfScopeDocument_ForbiddenAndInScopeReturnsContent()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var own = await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.A1.Lease.Id);
        var other = await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.B.Lease.Id);
        var service = Internal(matrix.ScopeA1());

        var result = await service.DownloadAsync(new DownloadDocumentInput(own.Id));

        Assert.Equal(new byte[] { 1, 2, 3 }, result.Content);
        await ScopeAssert.RejectsAsync(
            () => service.DownloadAsync(new DownloadDocumentInput(other.Id)), ErrorType.Forbidden, OutOfScope);
        Assert.False(await AccessSeed.IsDocumentDeletedAsync(Ctx, other.Id));
    }

    [Fact]
    public async Task Download_ReservationOnlyTenantDocument_ForbiddenForNarrowUser()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, tenant, matrix.ChildA1);
        var document = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, tenant.Id);

        await ScopeAssert.RejectsAsync(
            () => Internal(matrix.ScopeA1()).DownloadAsync(new DownloadDocumentInput(document.Id)),
            ErrorType.Forbidden, OutOfScope);
    }

    [Fact]
    public async Task Delete_OutOfScopeDocument_ForbiddenAndRowUnchanged()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var other = await AccessSeed.AddDocumentAsync(Ctx, types.Payment, DocumentOwnerType.Payment, matrix.B.Payment.Id);
        var own = await AccessSeed.AddDocumentAsync(Ctx, types.Payment, DocumentOwnerType.Payment, matrix.A1.Payment.Id);
        var service = Internal(matrix.ScopeA1());

        await ScopeAssert.RejectsAsync(
            () => service.DeleteAsync(new DeleteDocumentInput(other.Id)), ErrorType.Forbidden, OutOfScope);
        Assert.False(await AccessSeed.IsDocumentDeletedAsync(Ctx, other.Id));

        await service.DeleteAsync(new DeleteDocumentInput(own.Id));
        Assert.True(await AccessSeed.IsDocumentDeletedAsync(Ctx, own.Id));
    }

    [Fact]
    public async Task Delete_ReservationOnlyTenantDocument_ForbiddenForNarrowUser()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var tenant = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, tenant, matrix.ChildA1);
        var document = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, tenant.Id);

        await ScopeAssert.RejectsAsync(
            () => Internal(matrix.ScopeA1()).DeleteAsync(new DeleteDocumentInput(document.Id)),
            ErrorType.Forbidden, OutOfScope);
        Assert.False(await AccessSeed.IsDocumentDeletedAsync(Ctx, document.Id));
    }

    [Fact]
    public async Task Upload_OutOfScopeOwners_ForbiddenAndNoDocumentRowCreated()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var reservationOnly = await AccessSeed.AddTenantAsync(Ctx, "R");
        await AccessSeed.AddReservationAsync(Ctx, matrix, reservationOnly, matrix.ChildA1);
        var service = Internal(matrix.ScopeA1());

        await ScopeAssert.RejectsAsync(
            () => service.UploadAsync(Upload(DocumentOwnerType.Lease, matrix.B.Lease.Id, types.Lease.Id)),
            ErrorType.Forbidden, OutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.UploadAsync(Upload(DocumentOwnerType.Payment, matrix.A2.Payment.Id, types.Payment.Id)),
            ErrorType.Forbidden, OutOfScope);
        await ScopeAssert.RejectsAsync(
            () => service.UploadAsync(Upload(DocumentOwnerType.Tenant, reservationOnly.Id, types.Tenant.Id)),
            ErrorType.Forbidden, OutOfScope);

        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, matrix.B.Lease.Id));
        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Payment, matrix.A2.Payment.Id));
        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Tenant, reservationOnly.Id));
    }

    [Fact]
    public async Task Upload_InScopeOwner_CreatesDocumentAndViewOnlyPermissionIsForbidden()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();

        await Internal(matrix.ScopeA1()).UploadAsync(Upload(DocumentOwnerType.Lease, matrix.A1.Lease.Id, types.Lease.Id));

        Assert.Equal(1, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, matrix.A1.Lease.Id));
        var viewOnly = Internal(matrix.ScopeGlobal(), InternalViewOnly);
        await ScopeAssert.RejectsAsync(
            () => viewOnly.UploadAsync(Upload(DocumentOwnerType.Lease, matrix.A2.Lease.Id, types.Lease.Id)),
            ErrorType.Forbidden, Forbidden);
        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, matrix.A2.Lease.Id));
    }

    [Fact]
    public async Task UploadLeaseDraft_OnlyUploadDraftDocumentPermission_UploadsToOwnInScopeDraft()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var draft = await AccessSeed.AddLeaseAsync(Ctx, matrix.A1.Tenant, LeaseStatus.Draft, matrix.ChildA1);
        await AccessSeed.SetLeaseCreatorAsync(Ctx, draft.Id, "access-actor");
        var service = Internal(matrix.ScopeA1(), PermissionCatalog.Lease.UploadDraftDocument);

        await service.UploadLeaseDraftDocumentAsync(Upload(DocumentOwnerType.Lease, draft.Id, types.Lease.Id));

        Assert.Equal(1, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, draft.Id));
        await ScopeAssert.RejectsAsync(
            () => service.UploadAsync(Upload(DocumentOwnerType.Lease, draft.Id, types.Lease.Id)),
            ErrorType.Forbidden, Forbidden);
        Assert.Equal(1, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, draft.Id));
    }

    [Fact]
    public async Task UploadLeaseDraft_SameTypeAddKeepsBoth_ReplaceChangesOnlySelected()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var draft = await AccessSeed.AddLeaseAsync(Ctx, matrix.A1.Tenant, LeaseStatus.Draft, matrix.ChildA1);
        await AccessSeed.SetLeaseCreatorAsync(Ctx, draft.Id, "access-actor");
        var service = Internal(matrix.ScopeA1(), PermissionCatalog.Lease.UploadDraftDocument);
        var add = Upload(DocumentOwnerType.Lease, draft.Id, types.Lease.Id) with { InvalidateOld = false };

        await service.UploadLeaseDraftDocumentAsync(add);
        await service.UploadLeaseDraftDocumentAsync(add);
        Ctx.ChangeTracker.Clear();
        var valid = await Ctx.Belgeler
            .Where(item => item.OwnerType == DocumentOwnerType.Lease && item.OwnerId == draft.Id && !item.IsInvalid)
            .OrderBy(item => item.Id).Select(item => item.Id).ToListAsync();
        Assert.Equal(2, valid.Count);

        await service.UploadLeaseDraftDocumentAsync(add with { ReplaceDocumentId = valid[0] });

        Ctx.ChangeTracker.Clear();
        var after = await Ctx.Belgeler
            .Where(item => item.OwnerType == DocumentOwnerType.Lease && item.OwnerId == draft.Id)
            .ToListAsync();
        Assert.Equal(3, after.Count);
        Assert.True(after.Single(item => item.Id == valid[0]).IsInvalid);
        Assert.False(after.Single(item => item.Id == valid[1]).IsInvalid);
        Assert.Equal(2, after.Count(item => !item.IsInvalid));
    }

    [Fact]
    public async Task UploadLeaseDraft_OutOfScopeOtherCreatorOrMissingPermission_Rejected()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var outOfScopeDraft = await AccessSeed.AddLeaseAsync(Ctx, matrix.B.Tenant, LeaseStatus.Draft, matrix.RootB);
        var foreignDraft = await AccessSeed.AddLeaseAsync(Ctx, matrix.A1.Tenant, LeaseStatus.Draft, matrix.ChildA1);
        await AccessSeed.SetLeaseCreatorAsync(Ctx, outOfScopeDraft.Id, "access-actor");
        await AccessSeed.SetLeaseCreatorAsync(Ctx, foreignDraft.Id, "someone-else");
        var service = Internal(matrix.ScopeA1(), PermissionCatalog.Lease.UploadDraftDocument);

        await ScopeAssert.RejectsAsync(
            () => service.UploadLeaseDraftDocumentAsync(Upload(DocumentOwnerType.Lease, outOfScopeDraft.Id, types.Lease.Id)),
            ErrorType.NotFound, "Document.OwnerNotFound");
        await ScopeAssert.RejectsAsync(
            () => service.UploadLeaseDraftDocumentAsync(Upload(DocumentOwnerType.Lease, foreignDraft.Id, types.Lease.Id)),
            ErrorType.Forbidden, Forbidden);
        var withoutPermission = Internal(matrix.ScopeA1(), PermissionCatalog.Lease.Module);
        await ScopeAssert.RejectsAsync(
            () => withoutPermission.UploadLeaseDraftDocumentAsync(Upload(DocumentOwnerType.Lease, foreignDraft.Id, types.Lease.Id)),
            ErrorType.Forbidden, Forbidden);

        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, outOfScopeDraft.Id));
        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, foreignDraft.Id));
    }

    [Fact]
    public async Task UploadLeaseDraft_ApproverOnForeignDraft_Uploads()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var foreignDraft = await AccessSeed.AddLeaseAsync(Ctx, matrix.A1.Tenant, LeaseStatus.Draft, matrix.ChildA1);
        await AccessSeed.SetLeaseCreatorAsync(Ctx, foreignDraft.Id, "someone-else");
        var service = Internal(matrix.ScopeA1(), PermissionCatalog.Lease.UploadDraftDocument, PermissionCatalog.Lease.Approve);

        await service.UploadLeaseDraftDocumentAsync(Upload(DocumentOwnerType.Lease, foreignDraft.Id, types.Lease.Id));

        Assert.Equal(1, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, foreignDraft.Id));
    }

    [Fact]
    public async Task UploadLeaseDraft_ApproverOnForeignRevisionRequested_Forbidden()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var foreignDraft = await AccessSeed.AddLeaseAsync(Ctx, matrix.A1.Tenant, LeaseStatus.RevisionRequested, matrix.ChildA1);
        await AccessSeed.SetLeaseCreatorAsync(Ctx, foreignDraft.Id, "someone-else");
        var service = Internal(matrix.ScopeA1(), PermissionCatalog.Lease.UploadDraftDocument, PermissionCatalog.Lease.Approve);

        await ScopeAssert.RejectsAsync(
            () => service.UploadLeaseDraftDocumentAsync(Upload(DocumentOwnerType.Lease, foreignDraft.Id, types.Lease.Id)),
            ErrorType.Forbidden, Forbidden);

        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Lease, foreignDraft.Id));
    }

    [Fact]
    public async Task Portal_LeaseAndPaymentDocuments_OnlyOwnTenantReadable()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var ownLease = await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.A1.Lease.Id);
        var ownPayment = await AccessSeed.AddDocumentAsync(Ctx, types.Payment, DocumentOwnerType.Payment, matrix.A1.Payment.Id);
        await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.A2.Lease.Id);
        await AccessSeed.AddDocumentAsync(Ctx, types.Payment, DocumentOwnerType.Payment, matrix.A2.Payment.Id);
        var portal = Portal(TestScopes.ForUser("portal-user", matrix.RootA.Path), matrix.A1.Tenant.Id, PortalView);

        var lease = await portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, matrix.A1.Lease.Id));
        var payment = await portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Payment, matrix.A1.Payment.Id));

        Assert.Equal([ownLease.Id], lease.Select(document => document.Id).ToList());
        Assert.Equal([ownPayment.Id], payment.Select(document => document.Id).ToList());
        await ScopeAssert.RejectsAsync(
            () => portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, matrix.A2.Lease.Id)),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Payment, matrix.A2.Payment.Id)),
            ErrorType.Forbidden, TenantOutOfScope);
    }

    [Fact]
    public async Task Portal_OwnTenantLeaseInOutOfScopeSpace_ReadsRejectedByAreaScope()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var secondLease = await AccessSeed.AddLeaseAsync(Ctx, matrix.A1.Tenant, LeaseStatus.Active, matrix.ChildA2);
        var inside = await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, matrix.A1.Lease.Id);
        var outside = await AccessSeed.AddDocumentAsync(Ctx, types.Lease, DocumentOwnerType.Lease, secondLease.Id);
        var portal = Portal(TestScopes.ForUser("portal-user", matrix.ChildA1.Path), matrix.A1.Tenant.Id, PortalView);

        var list = await portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, matrix.A1.Lease.Id));
        var download = await portal.DownloadAsync(new DownloadDocumentInput(inside.Id));

        Assert.Equal([inside.Id], list.Select(document => document.Id).ToList());
        Assert.Equal(new byte[] { 1, 2, 3 }, download.Content);
        await ScopeAssert.RejectsAsync(
            () => portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Lease, secondLease.Id)),
            ErrorType.Forbidden, OutOfScope);
        await ScopeAssert.RejectsAsync(
            () => portal.DownloadAsync(new DownloadDocumentInput(outside.Id)),
            ErrorType.Forbidden, OutOfScope);
        var lists = await portal.GetListsAsync(new GetDocumentsForOwnersInput(
            DocumentOwnerType.Lease, [matrix.A1.Lease.Id, secondLease.Id]));
        Assert.Single(lists[matrix.A1.Lease.Id]);
        Assert.Empty(lists[secondLease.Id]);
    }

    [Fact]
    public async Task Portal_CompanyDocument_OnlyOwnTenantWithoutInternalScope()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var own = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, matrix.A1.Tenant.Id);
        var foreign = await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, matrix.A2.Tenant.Id);
        var portal = Portal(
            TestScopes.ForUser("portal-user"),
            matrix.A1.Tenant.Id,
            PermissionCatalog.Tenant.Module);

        var list = await portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Tenant, matrix.A1.Tenant.Id));

        Assert.Equal([own.Id], list.Select(document => document.Id).ToList());
        await ScopeAssert.RejectsAsync(
            () => portal.GetListAsync(new GetDocumentsInput(DocumentOwnerType.Tenant, matrix.A2.Tenant.Id)),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => portal.DownloadAsync(new DownloadDocumentInput(foreign.Id)),
            ErrorType.Forbidden, TenantOutOfScope);
    }

    [Fact]
    public async Task Portal_GetLists_MixedOwnAndForeignTenants_ReturnsOnlyOwn()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var tenantIds = new[] { matrix.A1.Tenant.Id, matrix.A2.Tenant.Id, matrix.B.Tenant.Id };
        foreach (var tenantId in tenantIds)
            await AccessSeed.AddDocumentAsync(Ctx, types.Tenant, DocumentOwnerType.Tenant, tenantId);
        var portal = Portal(
            TestScopes.ForUser("portal-user"),
            matrix.A1.Tenant.Id,
            PermissionCatalog.Tenant.Module);

        var result = await portal.GetListsAsync(new GetDocumentsForOwnersInput(DocumentOwnerType.Tenant, tenantIds));

        Assert.Equal(tenantIds.Order(), result.Keys.Order());
        Assert.Single(result[matrix.A1.Tenant.Id]);
        Assert.Empty(result[matrix.A2.Tenant.Id]);
        Assert.Empty(result[matrix.B.Tenant.Id]);
    }

    [Fact]
    public async Task Portal_ModifyOperations_ForeignTenantRejectedAndRowsUnchanged()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var foreign = await AccessSeed.AddDocumentAsync(Ctx, types.Payment, DocumentOwnerType.Payment, matrix.A2.Payment.Id);
        var portal = Portal(
            TestScopes.ForUser("portal-user", matrix.RootA.Path),
            matrix.A1.Tenant.Id,
            PermissionCatalog.Payment.UploadReceipt);

        await ScopeAssert.RejectsAsync(
            () => portal.UploadAsync(Upload(DocumentOwnerType.Payment, matrix.A2.Payment.Id, types.Payment.Id)),
            ErrorType.Forbidden, TenantOutOfScope);
        await ScopeAssert.RejectsAsync(
            () => portal.DeleteAsync(new DeleteDocumentInput(foreign.Id)), ErrorType.Forbidden, TenantOutOfScope);

        Assert.False(await AccessSeed.IsDocumentDeletedAsync(Ctx, foreign.Id));
        Assert.Equal(1, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Payment, matrix.A2.Payment.Id));
    }

    [Fact]
    public async Task Portal_OnlyReportPermission_CannotUseGenericUploadButCreationAttachSucceeds()
    {
        var matrix = await SeedAsync();
        var types = await TypesAsync();
        var portal = Portal(TestScopes.ForUser("portal-user"), matrix.A1.Tenant.Id, PermissionCatalog.TenantPortal.Payment.Report);

        await ScopeAssert.RejectsAsync(
            () => portal.UploadAsync(Upload(DocumentOwnerType.Payment, matrix.A1.Payment.Id, types.Payment.Id)),
            ErrorType.Forbidden, Forbidden);
        Assert.Equal(0, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Payment, matrix.A1.Payment.Id));

        var creation = AccessServices.Documents(
            Ctx, TestScopes.Uninitialized(), new AccessUserContext("portal-user", matrix.A1.Tenant.Id));
        await creation.AttachToCreatedRecordAsync(Upload(DocumentOwnerType.Payment, matrix.A1.Payment.Id, types.Payment.Id));

        Assert.Equal(1, await AccessSeed.DocumentCountAsync(Ctx, DocumentOwnerType.Payment, matrix.A1.Payment.Id));
    }

    [Theory]
    [InlineData(typeof(LeaseController), nameof(LeaseController.UploadDraftDocument), PermissionCatalog.Lease.UploadDraftDocument)]
    [InlineData(typeof(TenantChargeController), nameof(TenantChargeController.ReportPayment), PermissionCatalog.TenantPortal.Payment.Report)]
    public void Controller_DocumentWriteEndpoint_IsGuardedByItsOwnPermissionPolicy(Type controller, string action, string policy)
    {
        var method = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(candidate => candidate.Name == action && candidate.GetCustomAttribute<HttpPostAttribute>() != null);

        var authorize = method.GetCustomAttributes<AuthorizeAttribute>().Select(attribute => attribute.Policy);

        Assert.Contains(policy, authorize);
    }
}
