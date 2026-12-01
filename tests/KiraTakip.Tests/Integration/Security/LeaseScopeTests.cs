using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Leases;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class LeaseScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private LeaseService Service(ScopeMatrix matrix, PermissionScopeContext scope)
        => new LeaseServiceTestHarness(Ctx, scope).CreateService(matrix.UserId);

    private Task<LeaseStatus> StoredStatusAsync(int leaseId)
        => Ctx.Leases.AsNoTracking().Where(lease => lease.Id == leaseId).Select(lease => lease.Status).SingleAsync();

    [Fact]
    public async Task List_GlobalUser_SeesAllLeases()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeGlobal());
        var expected = matrix.Sites.Select(site => site.Lease.Id).ToArray();

        ScopeAssert.Contains((await service.GetAllAsync(new GetLeasesInput())).Select(item => item.Id), expected);
        var page = await service.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 1000 }));
        ScopeAssert.Contains(page.Items.Select(item => item.Id), expected);
    }

    [Fact]
    public async Task List_RootScope_SeesOnlySubtreeNotSiblingOrNumericPrefixRoot()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeA());

        ScopeAssert.Exactly(
            (await service.GetAllAsync(new GetLeasesInput())).Select(item => item.Id),
            matrix.A1.Lease.Id, matrix.A2.Lease.Id, matrix.TerminatedA1.Id);
        var page = await service.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 100 }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), matrix.A1.Lease.Id, matrix.A2.Lease.Id);
        Assert.Equal(2, page.Total);
    }

    [Fact]
    public async Task List_LeafScope_HidesSiblingBranch()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeA1());

        var page = await service.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 100 }));

        ScopeAssert.Exactly(page.Items.Select(item => item.Id), matrix.A1.Lease.Id);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_ZeroRootScope_SeesNothing()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeNone());

        Assert.Empty(await service.GetAllAsync(new GetLeasesInput()));
        var page = await service.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 100 }));
        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
        Assert.Equal(0, await service.GetTerminatedCountAsync(new GetTerminatedLeaseCountInput()));
    }

    [Fact]
    public async Task TerminatedCount_NarrowScope_CountsOnlyScopedLeases()
    {
        var matrix = await SeedAsync();

        Assert.Equal(1, await Service(matrix, matrix.ScopeA()).GetTerminatedCountAsync(new GetTerminatedLeaseCountInput()));
        Assert.Equal(1, await Service(matrix, matrix.ScopeB()).GetTerminatedCountAsync(new GetTerminatedLeaseCountInput()));
        Assert.True(await Service(matrix, matrix.ScopeGlobal()).GetTerminatedCountAsync(new GetTerminatedLeaseCountInput()) >= 2);
    }

    [Fact]
    public async Task GetByTenant_NarrowScope_HidesLeasesOutsideScope()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeA());

        Assert.Empty(await service.GetByTenantAsync(new GetLeasesByTenantInput(matrix.B.Tenant.Id)));
        ScopeAssert.Exactly(
            (await service.GetByTenantAsync(new GetLeasesByTenantInput(matrix.A1.Tenant.Id))).Select(item => item.Id),
            matrix.A1.Lease.Id, matrix.TerminatedA1.Id);
    }

    [Fact]
    public async Task GetDetails_InScope_ReturnsLease_OutOfScopeIsForbidden()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeA());

        Assert.Equal(matrix.A2.Lease.Id, (await service.GetDetailsAsync(new GetLeaseDetailsInput(matrix.A2.Lease.Id))).Id);
        foreach (var hidden in new[] { matrix.B.Lease.Id, matrix.Prefix.Lease.Id })
            await ScopeAssert.RejectsAsync(
                () => service.GetDetailsAsync(new GetLeaseDetailsInput(hidden)), ErrorType.Forbidden, "Lease.OutOfScope");
    }

    [Fact]
    public async Task GetDetails_LeafScopeAndZeroRoot_RejectSiblingBranch()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix, matrix.ScopeA1()).GetDetailsAsync(new GetLeaseDetailsInput(matrix.A2.Lease.Id)),
            ErrorType.Forbidden, "Lease.OutOfScope");
        await ScopeAssert.RejectsAsync(
            () => Service(matrix, matrix.ScopeNone()).GetDetailsAsync(new GetLeaseDetailsInput(matrix.A1.Lease.Id)),
            ErrorType.Forbidden, "Lease.OutOfScope");
    }

    [Fact]
    public async Task GetDetails_GlobalUser_SeesAnyLease()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeGlobal());

        foreach (var site in matrix.Sites)
            Assert.Equal(site.Lease.Id, (await service.GetDetailsAsync(new GetLeaseDetailsInput(site.Lease.Id))).Id);
    }

    [Fact]
    public async Task Terminate_OutOfScopeLease_IsForbiddenAndStatusUnchanged()
    {
        var matrix = await SeedAsync();

        foreach (var hidden in new[] { matrix.B.Lease, matrix.Prefix.Lease })
        {
            await ScopeAssert.RejectsAsync(
                () => Service(matrix, matrix.ScopeA()).TerminateAsync(
                    new TerminateLeaseInput(hidden.Id, new DateTime(2026, 6, 1), "Yetkisiz fesih", null)),
                ErrorType.Forbidden, "Lease.OutOfScope");
            Assert.Equal(LeaseStatus.Active, await StoredStatusAsync(hidden.Id));
        }
    }

    [Fact]
    public async Task CreateDraft_OutOfScopeSpace_IsForbiddenAndDbUnchanged()
    {
        var matrix = await SeedAsync();
        var before = await Ctx.Leases.CountAsync(lease => lease.TenantId == matrix.A1.Tenant.Id);

        await ScopeAssert.RejectsAsync(
            () => Service(matrix, matrix.ScopeA()).CreateDraftAsync(DraftInput(matrix, matrix.RootB.Id, matrix.A1.Tenant.Id)),
            ErrorType.Forbidden, "Lease.OutOfScope");

        Assert.Equal(before, await Ctx.Leases.CountAsync(lease => lease.TenantId == matrix.A1.Tenant.Id));
    }

    [Fact]
    public async Task CreateDraft_OutOfScopeTenant_IsForbiddenAndDbUnchanged()
    {
        var matrix = await SeedAsync();
        var before = await Ctx.Leases.CountAsync(lease => lease.TenantId == matrix.B.Tenant.Id);

        await ScopeAssert.RejectsAsync(
            () => Service(matrix, matrix.ScopeA()).CreateDraftAsync(DraftInput(matrix, matrix.ChildA2.Id, matrix.B.Tenant.Id)),
            ErrorType.Forbidden, "Lease.TenantOutOfScope");

        Assert.Equal(before, await Ctx.Leases.CountAsync(lease => lease.TenantId == matrix.B.Tenant.Id));
    }

    [Fact]
    public async Task PortalDetails_OtherTenantId_IsNotFoundAndOwnTenantSucceeds()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeGlobal());

        var own = await service.GetTenantDetailsAsync(new GetTenantLeaseDetailsInput(matrix.A1.Lease.Id, matrix.A1.Tenant.Id));
        Assert.Equal(matrix.A1.Lease.Id, own.Id);

        await ScopeAssert.RejectsAsync(
            () => service.GetTenantDetailsAsync(new GetTenantLeaseDetailsInput(matrix.A1.Lease.Id, matrix.A2.Tenant.Id)),
            ErrorType.NotFound, "TENANT_LEASE_NOT_FOUND");
    }

    [Fact]
    public async Task PortalPage_SameScopeDifferentTenants_ShowsOnlyOwnTenantLeases()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeA());

        var page = await service.GetTenantPortalLeasesPageAsync(
            new GetTenantPortalLeasesPageInput(matrix.A1.Tenant.Id, new TableQuery { Size = 100 }));

        Assert.All(page.Items, item => Assert.Equal(matrix.A1.Tenant.Id, item.TenantId));
        ScopeAssert.Contains(page.Items.Select(item => item.Id), matrix.A1.Lease.Id);
        Assert.DoesNotContain(page.Items, item => item.Id == matrix.A2.Lease.Id);
    }

    private static CreateLeaseDraftInput DraftInput(ScopeMatrix matrix, int spaceId, int tenantId)
        => new([spaceId], tenantId, new DateTime(2027, 1, 1), new DateTime(2027, 12, 31),
            DueDateRuleType.FixedDayOfMonth, 10, "Kapsam testi", [], matrix.UserId);

    [Fact]
    public async Task NumericPrefixScope_HidesPrefixRootLeases()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix, matrix.ScopeNumericPrefix());
        var hidden = matrix.Prefix.Lease;

        Assert.DoesNotContain(hidden.Id, (await service.GetAllAsync(new GetLeasesInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetPagedLeasesInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(hidden.Id, page.Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => service.GetDetailsAsync(new GetLeaseDetailsInput(hidden.Id)), ErrorType.Forbidden, "Lease.OutOfScope");
        await ScopeAssert.RejectsAsync(
            () => service.TerminateAsync(new TerminateLeaseInput(hidden.Id, new DateTime(2026, 6, 1), "Yetkisiz fesih", null)),
            ErrorType.Forbidden, "Lease.OutOfScope");
        Assert.Equal(LeaseStatus.Active, await StoredStatusAsync(hidden.Id));
    }
}
