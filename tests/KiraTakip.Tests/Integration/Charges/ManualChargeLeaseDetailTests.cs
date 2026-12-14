using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.ManualCharge;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Payments;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Charges;

// F3 K57: sözleşmeli elle borç sözleşme faturası gibi davranır (Charge.SpaceId boş, tek detay satırı);
// sözleşmesiz elle borç alanı doğrudan taşır.
[Collection("Database collection")]
public sealed class ManualChargeLeaseDetailTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime DueDate = new(2026, 9, 15);

    private ManualChargeService Service(PermissionScopeContext scope)
        => new(
            new ChargeRepository(Ctx),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new ChargeTypeRepository(Ctx),
            new SpaceRepository(Ctx, TestBusinessClock.Create()),
            new TenantRepository(Ctx, TestBusinessClock.Create()),
            scope,
            new SpaceLockRepository(Ctx),
            new UnitOfWork(Ctx));

    private sealed record TwoAreaLease(Lease Lease, LeaseArea FirstArea, LeaseArea SecondArea);

    private async Task<TwoAreaLease> AddTwoAreaLeaseAsync(ScopeMatrix matrix)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-MC-{Guid.NewGuid():N}"[..20],
            TenantId = matrix.A1.Tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Active,
            Areas =
            [
                new LeaseArea { SpaceId = matrix.ChildA1.Id, RentedArea = 40m, SnapshotName = "A1", SnapshotPath = matrix.ChildA1.Path },
                new LeaseArea { SpaceId = matrix.RootB.Id, RentedArea = 60m, SnapshotName = "B", SnapshotPath = matrix.RootB.Path }
            ]
        };
        Ctx.Leases.Add(lease);
        await Ctx.SaveChangesAsync();
        return new TwoAreaLease(
            lease,
            lease.Areas.Single(area => area.SpaceId == matrix.ChildA1.Id),
            lease.Areas.Single(area => area.SpaceId == matrix.RootB.Id));
    }

    private CreateManualChargeInput Input(ScopeMatrix matrix, int tenantId, int? leaseId, int spaceId)
        => new(tenantId, leaseId, spaceId, matrix.ChargeType.Id, "Elle borç", 100m, true, 20m, DueDate, null);

    private Task<Charge> LoadManualChargeAsync(int? leaseId, int tenantId)
        => Ctx.Charges
            .Include(charge => charge.LineItems).ThenInclude(item => item.Details)
            .SingleAsync(charge => charge.SourceType == ChargeSourceType.Manual
                && charge.TenantId == tenantId
                && charge.LeaseId == leaseId);

    [Fact]
    public async Task Create_LeaseSecondArea_WritesNullChargeSpaceAndSingleDetailOfThatArea()
    {
        var matrix = await SeedAsync();
        var data = await AddTwoAreaLeaseAsync(matrix);

        await Service(matrix.ScopeGlobal()).CreateAsync(
            Input(matrix, matrix.A1.Tenant.Id, data.Lease.Id, matrix.RootB.Id));

        var charge = await LoadManualChargeAsync(data.Lease.Id, matrix.A1.Tenant.Id);
        Assert.Null(charge.SpaceId);
        var item = Assert.Single(charge.LineItems);
        var detail = Assert.Single(item.Details);
        Assert.Equal(data.SecondArea.Id, detail.LeaseAreaId);
        Assert.Null(detail.LeaseRateId);
        Assert.Equal(CalculationMethod.Fixed, detail.CalculationMethod);
        Assert.Equal(1m, detail.Multiplier);
        Assert.Equal(item.KdvRate, detail.KdvRate);
        Assert.Equal(item.Amount, item.Details.Sum(row => row.Amount));
        Assert.Equal(item.KdvAmount, item.Details.Sum(row => row.KdvAmount));
        Assert.Equal(100m, item.Amount);
        Assert.True(item.KdvAmount > 0m);
    }

    [Fact]
    public async Task Create_SpaceNotInLease_RejectsWithoutWritingAnything()
    {
        var matrix = await SeedAsync();
        var data = await AddTwoAreaLeaseAsync(matrix);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => Service(matrix.ScopeGlobal()).CreateAsync(
            Input(matrix, matrix.A1.Tenant.Id, data.Lease.Id, matrix.ChildA2.Id)));

        Assert.Equal("MANUAL_CHARGE_LEASE_SPACE_MISMATCH", exception.Code);
        Assert.False(await Ctx.Charges.AnyAsync(charge => charge.LeaseId == data.Lease.Id));
    }

    [Fact]
    public async Task Create_OutOfScopeTerminatedLease_ReturnsSameErrorAsMissingLeaseAndWritesNothing()
    {
        var matrix = await SeedAsync();
        var data = await AddTwoAreaLeaseAsync(matrix);
        data.Lease.Status = LeaseStatus.Terminated;
        await Ctx.SaveChangesAsync();
        var outOfScope = Service(TestScopes.For(matrix.ChildA2.Path));
        var chargeCount = await Ctx.Charges.CountAsync();

        var hidden = await Assert.ThrowsAnyAsync<BusinessException>(() => outOfScope.CreateAsync(
            Input(matrix, matrix.A1.Tenant.Id, data.Lease.Id, matrix.ChildA2.Id)));
        var missing = await Assert.ThrowsAnyAsync<BusinessException>(() => outOfScope.CreateAsync(
            Input(matrix, matrix.A1.Tenant.Id, int.MaxValue, matrix.ChildA2.Id)));

        Assert.Equal("MANUAL_CHARGE_LEASE_NOT_FOUND", hidden.Code);
        Assert.Equal(missing.Code, hidden.Code);
        Assert.Equal(missing.Message, hidden.Message);
        Assert.Equal(chargeCount, await Ctx.Charges.CountAsync());
    }

    [Fact]
    public async Task Create_WithoutLease_KeepsChargeSpaceAndWritesNoDetail()
    {
        var matrix = await SeedAsync();

        await Service(matrix.ScopeGlobal()).CreateAsync(
            Input(matrix, matrix.A2.Tenant.Id, null, matrix.ChildA2.Id));

        var charge = await LoadManualChargeAsync(null, matrix.A2.Tenant.Id);
        Assert.Equal(matrix.ChildA2.Id, charge.SpaceId);
        Assert.Empty(Assert.Single(charge.LineItems).Details);
    }

    [Fact]
    public async Task Visibility_OnlyScopeCoveringAllLeaseAreasSeesTheChargeInListAndCanCancel()
    {
        var matrix = await SeedAsync();
        var data = await AddTwoAreaLeaseAsync(matrix);
        await Service(matrix.ScopeGlobal()).CreateAsync(
            Input(matrix, matrix.A1.Tenant.Id, data.Lease.Id, matrix.ChildA1.Id));
        var chargeId = (await LoadManualChargeAsync(data.Lease.Id, matrix.A1.Tenant.Id)).Id;
        var query = new GetManualChargesPageInput(new TableQuery { Size = 1000 }, LeaseId: data.Lease.Id);

        var bothRoots = TestScopes.For(matrix.RootA.Path, matrix.RootB.Path);
        var visible = await Service(bothRoots).GetPageAsync(query);
        var row = visible.Items.Single(item => item.Id == chargeId);
        Assert.Equal(matrix.ChildA1.Name, row.SpaceName);
        Assert.Equal(2, row.AreaCount);
        Assert.EndsWith("(+1 alan)", row.SpaceDisplay);

        Assert.DoesNotContain(chargeId, (await Service(matrix.ScopeB()).GetPageAsync(query)).Items.Select(item => item.Id));
        var hidden = Service(TestScopes.For(matrix.ChildA2.Path));
        Assert.DoesNotContain(chargeId, (await hidden.GetPageAsync(query)).Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => hidden.CancelAsync(new CancelManualChargeInput(chargeId, "Kapsam dışı")),
            ErrorType.NotFound,
            "MANUAL_CHARGE_NOT_FOUND");

        await Service(bothRoots).CancelAsync(new CancelManualChargeInput(chargeId, "Kapsamda"));
        Assert.Equal(ChargeStatus.Cancelled, (await LoadManualChargeAsync(data.Lease.Id, matrix.A1.Tenant.Id)).Status);
    }

    [Fact]
    public async Task PaymentBalance_LeaseManualCharge_ResolvesStoreOfDetailArea()
    {
        var matrix = await SeedAsync();
        var data = await AddTwoAreaLeaseAsync(matrix);
        await Service(matrix.ScopeGlobal()).CreateAsync(
            Input(matrix, matrix.A1.Tenant.Id, data.Lease.Id, matrix.RootB.Id));
        var lineItemId = (await LoadManualChargeAsync(data.Lease.Id, matrix.A1.Tenant.Id)).LineItems.Single().Id;
        var generalAccountId = await PaymentLineItemTestHelper.CreateStoreAccountAsync(Ctx);
        var areaAccountId = await PaymentLineItemTestHelper.CreateStoreAccountAsync(Ctx);
        var generalStoreId = await Ctx.StoreAccounts.Where(account => account.Id == generalAccountId)
            .Select(account => account.StoreId).SingleAsync();
        var areaStoreId = await Ctx.StoreAccounts.Where(account => account.Id == areaAccountId)
            .Select(account => account.StoreId).SingleAsync();
        Ctx.PaymentStoreRoutings.AddRange(
            new PaymentStoreRouting { ChargeTypeId = matrix.ChargeType.Id, StoreId = generalStoreId },
            new PaymentStoreRouting { ChargeTypeId = matrix.ChargeType.Id, SpaceId = matrix.RootB.Id, StoreId = areaStoreId });
        await Ctx.SaveChangesAsync();

        var balance = await new ChargeLineItemRepository(Ctx).GetPaymentBalanceAsync(lineItemId);

        Assert.Equal(matrix.RootB.Id, balance!.SpaceIdForRouting);
        var resolved = await new PaymentStoreResolver(new PaymentStoreRoutingRepository(Ctx))
            .ResolveAsync(new ResolvePaymentStoreInput(balance.ChargeTypeId, balance.SpaceIdForRouting));
        Assert.Equal(areaStoreId, resolved.StoreId);
    }
}
