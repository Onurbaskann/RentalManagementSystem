using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Tenants;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class TenantScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private TenantService Service(PermissionScopeContext scope)
        => new(new TenantRepository(Ctx, TestBusinessClock.Create()), null!, null!, null!, null!, scope, null!, null!, TestBusinessClock.Create());

    private static SaveTenantInput NewTenantInput() => new(
        null, "KRC-SCOPE", "Kapsam Kiracı", null, "1234567890", "Test VD", null,
        "5551112233", "kapsam@test.local", "Adres", 1, 1, []);

    private Task<bool> IsDeletedAsync(int tenantId)
        => Ctx.Tenants.IgnoreQueryFilters().Where(tenant => tenant.Id == tenantId)
            .Select(tenant => tenant.IsDeleted).SingleAsync();

    [Fact]
    public async Task List_GlobalUser_SeesAllTenants()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeGlobal());
        var expected = matrix.Sites.Select(site => site.Tenant.Id).ToArray();

        ScopeAssert.Contains((await service.GetAllAsync()).Select(item => item.Id), expected);
        // Sayfa boyutu en fazla 200; veritabanındaki kiracı sayısından bağımsız olsun diye matrisin ekiyle aranır.
        var suffix = matrix.Sites[0].Tenant.TenantNo.Split('-')[1];
        var page = await service.GetPagedAsync(new GetPagedTenantsInput(new TableQuery { Size = 100, Q = suffix }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), expected);
    }

    [Fact]
    public async Task List_RootScope_SeesOnlyTenantsWithLeaseInSubtree()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());
        var expected = new[] { matrix.A1.Tenant.Id, matrix.A2.Tenant.Id };

        ScopeAssert.Exactly((await service.GetAllAsync()).Select(item => item.Id), expected);
        var page = await service.GetPagedAsync(new GetPagedTenantsInput(new TableQuery { Size = 100 }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), expected);
        Assert.Equal(expected.Length, page.Total);
    }

    [Fact]
    public async Task List_LeafScope_HidesSiblingBranch()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA1());

        ScopeAssert.Exactly((await service.GetAllAsync()).Select(item => item.Id), matrix.A1.Tenant.Id);
        var page = await service.GetPagedAsync(new GetPagedTenantsInput(new TableQuery { Size = 100 }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), matrix.A1.Tenant.Id);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_ZeroRootScope_SeesNothing()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeNone());

        Assert.Empty(await service.GetAllAsync());
        var page = await service.GetPagedAsync(new GetPagedTenantsInput(new TableQuery { Size = 100 }));
        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task List_ReservationOnlyTenant_IsHiddenFromNarrowUser()
    {
        var matrix = await SeedAsync();
        Ctx.Reservations.Add(new Reservation
        {
            ReservationNo = $"TEST-{Guid.NewGuid():N}"[..20],
            SpaceId = matrix.ChildA1.Id,
            ChargeTypeId = matrix.ChargeType.Id,
            TenantId = matrix.B.Tenant.Id,
            StartDate = new DateTime(2026, 11, 1, 9, 0, 0),
            EndDate = new DateTime(2026, 11, 1, 10, 0, 0),
            TotalDurationMinutes = 60,
            Status = ReservationStatus.PendingApproval,
            Title = "Yalnız rezervasyonlu"
        });
        await Ctx.SaveChangesAsync();

        var visible = (await Service(matrix.ScopeA1()).GetAllAsync()).Select(item => item.Id);

        ScopeAssert.Exactly(visible, matrix.A1.Tenant.Id);
    }

    [Fact]
    public async Task List_TenantWithClosedLeaseInScope_IsVisibleToNarrowUser()
    {
        var matrix = await SeedAsync();
        Ctx.Leases.Add(new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = matrix.B.Tenant.Id,
            StartDate = new DateTime(2024, 1, 1),
            EndDate = new DateTime(2024, 12, 31),
            Status = LeaseStatus.Ended,
            Areas = [new LeaseArea { SpaceId = matrix.ChildA1.Id, RentedArea = 10m, SnapshotPath = matrix.ChildA1.Path }]
        });
        await Ctx.SaveChangesAsync();

        var visible = (await Service(matrix.ScopeA1()).GetAllAsync()).Select(item => item.Id);

        ScopeAssert.Exactly(visible, matrix.A1.Tenant.Id, matrix.B.Tenant.Id);
    }

    [Fact]
    public async Task GetDetails_InScope_ReturnsTenant_OutOfScopeIsForbidden()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());

        Assert.Equal(matrix.A2.Tenant.Id, (await service.GetDetailsAsync(new GetTenantDetailsInput(matrix.A2.Tenant.Id))).Id);
        foreach (var hidden in new[] { matrix.B.Tenant.Id, matrix.Prefix.Tenant.Id })
            await ScopeAssert.RejectsAsync(
                () => service.GetDetailsAsync(new GetTenantDetailsInput(hidden)), ErrorType.Forbidden, "Tenant.OutOfScope");
    }

    [Fact]
    public async Task GetDetails_ZeroRootScope_IsForbidden()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeNone()).GetDetailsAsync(new GetTenantDetailsInput(matrix.A1.Tenant.Id)),
            ErrorType.Forbidden, "Tenant.OutOfScope");
    }

    [Fact]
    public async Task GetDetails_GlobalUser_SeesAnyTenant()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeGlobal());

        foreach (var site in matrix.Sites)
            Assert.Equal(site.Tenant.Id, (await service.GetDetailsAsync(new GetTenantDetailsInput(site.Tenant.Id))).Id);
    }

    [Fact]
    public async Task Delete_OutOfScopeTenant_IsNotFoundAndTenantKept()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1()).DeleteAsync(matrix.B.Tenant.Id), ErrorType.NotFound, "Tenant.NotFound");
        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeNone()).DeleteAsync(matrix.A1.Tenant.Id), ErrorType.NotFound, "Tenant.NotFound");

        Assert.False(await IsDeletedAsync(matrix.B.Tenant.Id));
        Assert.False(await IsDeletedAsync(matrix.A1.Tenant.Id));
    }

    [Fact]
    public async Task CanCreate_OnlyGlobalUser()
    {
        var matrix = await SeedAsync();

        Assert.True(Service(matrix.ScopeGlobal()).CanCreate());
        Assert.False(Service(matrix.ScopeA()).CanCreate());
        Assert.False(Service(matrix.ScopeNone()).CanCreate());
    }

    [Fact]
    public async Task CreateAndGenerateTenantNo_NarrowUser_RejectedAndDbUnchanged()
    {
        var matrix = await SeedAsync();
        var before = await Ctx.Tenants.IgnoreQueryFilters().CountAsync();

        foreach (var scope in new[] { matrix.ScopeA(), matrix.ScopeNone() })
        {
            await ScopeAssert.RejectsAsync(
                () => Service(scope).SaveAsync(NewTenantInput()), ErrorType.Forbidden, "Tenant.CreateRequiresGlobalAccess");
            await ScopeAssert.RejectsAsync(
                () => Service(scope).GenerateTenantNoAsync(), ErrorType.Forbidden, "Tenant.CreateRequiresGlobalAccess");
        }

        Assert.Equal(before, await Ctx.Tenants.IgnoreQueryFilters().CountAsync());
        Assert.False(string.IsNullOrWhiteSpace(await Service(matrix.ScopeGlobal()).GenerateTenantNoAsync()));
    }

    [Fact]
    public async Task IsInScope_GlobalAnyTenant_NarrowOnlyTenantWithLeaseInScope()
    {
        var matrix = await SeedAsync();
        var repository = new TenantRepository(Ctx, TestBusinessClock.Create());
        var leaseless = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"IS-{Guid.NewGuid():N}"[..12], Name = "Sözleşmesiz" };
        Ctx.Tenants.Add(leaseless);
        await Ctx.SaveChangesAsync();

        Assert.True(await repository.IsInScopeAsync(leaseless.Id, matrix.ScopeGlobal().SpaceScope));
        Assert.True(await repository.IsInScopeAsync(matrix.A1.Tenant.Id, matrix.ScopeA1().SpaceScope));
        Assert.False(await repository.IsInScopeAsync(matrix.A2.Tenant.Id, matrix.ScopeA1().SpaceScope));
        Assert.False(await repository.IsInScopeAsync(matrix.Prefix.Tenant.Id, matrix.ScopeA().SpaceScope));
        Assert.False(await repository.IsInScopeAsync(leaseless.Id, matrix.ScopeA().SpaceScope));
        Assert.False(await repository.IsInScopeAsync(matrix.A1.Tenant.Id, matrix.ScopeNone().SpaceScope));
    }

    [Fact]
    public async Task NumericPrefixScope_HidesPrefixRootTenants()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeNumericPrefix());
        var hidden = matrix.Prefix.Tenant.Id;

        Assert.DoesNotContain(hidden, (await service.GetAllAsync()).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetPagedTenantsInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(hidden, page.Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => service.GetDetailsAsync(new GetTenantDetailsInput(hidden)), ErrorType.Forbidden, "Tenant.OutOfScope");
        await ScopeAssert.RejectsAsync(
            () => service.DeleteAsync(hidden), ErrorType.NotFound, "Tenant.NotFound");
        Assert.False(await IsDeletedAsync(hidden));
        Assert.False(await new TenantRepository(Ctx, TestBusinessClock.Create()).IsInScopeAsync(hidden, matrix.ScopeNumericPrefix().SpaceScope));
    }
}
