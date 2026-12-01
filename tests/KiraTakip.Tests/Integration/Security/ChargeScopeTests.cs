using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Repositories;
using KiraTakip.Data;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Identity;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class ChargeScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime Today = new(2026, 6, 1);

    private ChargeService Service(PermissionScopeContext scope)
        => new(
            new ChargeRepository(Ctx),
            new PaymentAllocationRepository(Ctx),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new ChargeLineItemRepository(Ctx),
            scope,
            new UnitOfWork(Ctx), TestBusinessClock.Create());

    private static TenantChargeQueryInput TenantQuery()
        => new(1, 100, null, null, null, null, null);

    [Fact]
    public async Task List_GlobalUser_SeesAllCharges()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeGlobal());
        var expected = matrix.Sites.Select(site => site.Charge.Id).ToArray();

        ScopeAssert.Contains((await service.GetListAsync(new GetChargesInput())).Select(item => item.Id), expected);
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 1000 }));
        ScopeAssert.Contains(page.Items.Select(item => item.Id), expected);
    }

    [Fact]
    public async Task List_RootScope_SeesOnlySubtreeNotSiblingOrNumericPrefixRoot()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());
        var expected = new[] { matrix.A1.Charge.Id, matrix.A2.Charge.Id };

        ScopeAssert.Exactly((await service.GetListAsync(new GetChargesInput())).Select(item => item.Id), expected);
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 100 }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), expected);
        Assert.Equal(expected.Length, page.Total);
    }

    [Fact]
    public async Task List_LeafScope_HidesSiblingBranch()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA1());

        ScopeAssert.Exactly((await service.GetListAsync(new GetChargesInput())).Select(item => item.Id), matrix.A1.Charge.Id);
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 100 }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), matrix.A1.Charge.Id);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_ZeroRootScope_SeesNothing()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeNone());

        Assert.Empty(await service.GetListAsync(new GetChargesInput()));
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 100 }));
        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task GetDetails_InScope_ReturnsCharge_OutOfScopeIsForbidden()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());

        var visible = await service.GetDetailsAsync(new GetChargeDetailsInput(matrix.A2.Charge.Id));
        Assert.Equal(matrix.A2.Charge.Id, visible!.Id);
        foreach (var hidden in new[] { matrix.B.Charge.Id, matrix.Prefix.Charge.Id })
            await ScopeAssert.RejectsAsync(
                () => service.GetDetailsAsync(new GetChargeDetailsInput(hidden)), ErrorType.Forbidden, "CHARGE_FORBIDDEN");
    }

    [Fact]
    public async Task GetDetails_LeafScopeAndZeroRoot_RejectOutsideScope()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1()).GetDetailsAsync(new GetChargeDetailsInput(matrix.A2.Charge.Id)),
            ErrorType.Forbidden, "CHARGE_FORBIDDEN");
        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeNone()).GetDetailsAsync(new GetChargeDetailsInput(matrix.A1.Charge.Id)),
            ErrorType.Forbidden, "CHARGE_FORBIDDEN");
    }

    [Fact]
    public async Task GetDetails_GlobalUser_SeesAnyCharge()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeGlobal());

        foreach (var site in matrix.Sites)
            Assert.Equal(site.Charge.Id, (await service.GetDetailsAsync(new GetChargeDetailsInput(site.Charge.Id)))!.Id);
    }

    [Fact]
    public async Task TenantChargeIndex_OwnTenant_ShowsOnlyOwnChargesAndTotals()
    {
        var matrix = await SeedAsync();

        var data = await Service(matrix.ScopeGlobal()).GetTenantChargeIndexAsync(
            new GetTenantChargeIndexInput(matrix.A1.Tenant.Id, Today, TenantQuery()));

        ScopeAssert.Exactly(data.Charges.Items.Select(item => item.Id), matrix.A1.Charge.Id);
        Assert.Equal(1000m, data.TotalChargeAmount);
        Assert.Equal(1000m, data.RemainingDebtAmount);
    }

    [Fact]
    public async Task TenantChargeIndex_SameScopeOtherTenant_DoesNotSeeForeignCharges()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());

        var own = await service.GetTenantChargeIndexAsync(
            new GetTenantChargeIndexInput(matrix.A1.Tenant.Id, Today, TenantQuery()));
        var outsideScope = await service.GetTenantChargeIndexAsync(
            new GetTenantChargeIndexInput(matrix.B.Tenant.Id, Today, TenantQuery()));

        ScopeAssert.Exactly(own.Charges.Items.Select(item => item.Id), matrix.A1.Charge.Id);
        Assert.Empty(outsideScope.Charges.Items);
        Assert.Equal(0m, outsideScope.TotalChargeAmount);
        Assert.Equal(0m, outsideScope.RemainingDebtAmount);
    }

    [Fact]
    public async Task TenantChargeIndex_ZeroRootScope_SeesNothing()
    {
        var matrix = await SeedAsync();

        var data = await Service(matrix.ScopeNone()).GetTenantChargeIndexAsync(
            new GetTenantChargeIndexInput(matrix.A1.Tenant.Id, Today, TenantQuery()));

        Assert.Empty(data.Charges.Items);
        Assert.Equal(0m, data.TotalChargeAmount);
    }

    [Fact]
    public async Task TenantChargeDetails_OtherTenantId_IsNotFound()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeGlobal());

        var own = await service.GetTenantDetailsAsync(new GetTenantChargeDetailsInput(matrix.A1.Charge.Id, matrix.A1.Tenant.Id));
        Assert.Equal(matrix.A1.Charge.Id, own.Id);

        await ScopeAssert.RejectsAsync(
            () => service.GetTenantDetailsAsync(new GetTenantChargeDetailsInput(matrix.A1.Charge.Id, matrix.A2.Tenant.Id)),
            ErrorType.NotFound, "TENANT_CHARGE_NOT_FOUND");
    }

    [Fact]
    public async Task TenantChargeDetails_OutOfScopeCharge_IsNotFound()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1()).GetTenantDetailsAsync(
                new GetTenantChargeDetailsInput(matrix.B.Charge.Id, matrix.B.Tenant.Id)),
            ErrorType.NotFound, "TENANT_CHARGE_NOT_FOUND");
    }

    [Fact]
    public async Task NumericPrefixScope_HidesPrefixRootCharges()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeNumericPrefix());
        var hidden = matrix.Prefix.Charge.Id;

        Assert.DoesNotContain(hidden, (await service.GetListAsync(new GetChargesInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(hidden, page.Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => service.GetDetailsAsync(new GetChargeDetailsInput(hidden)), ErrorType.Forbidden, "CHARGE_FORBIDDEN");
    }
}
