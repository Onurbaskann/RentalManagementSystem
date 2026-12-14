using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Payments;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

// F3 R4b: sözleşmeli tahakkukta Charge.SpaceId boştur; kapsam, filtre, mağaza ve silme koruması sözleşme alanlarından okunur.
// F4 G1: kapsam "sözleşmenin tüm alanları" kuralıdır; liste alan filtresi "herhangi bir alan" olarak kalır.
[Collection("Database collection")]
public sealed class LeaseChargeSpaceReadTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private ChargeService Service(PermissionScopeContext scope)
        => new(
            new ChargeRepository(Ctx),
            new PaymentAllocationRepository(Ctx),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new ChargeLineItemRepository(Ctx),
            scope,
            new UnitOfWork(Ctx), TestBusinessClock.Create());

    private sealed record MultiAreaCharge(Charge Charge, ChargeLineItem LineItem, LeaseArea AreaA1, LeaseArea AreaB);

    private async Task<MultiAreaCharge> AddMultiAreaChargeAsync(ScopeMatrix matrix)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var lease = new Lease
        {
            LeaseNo = $"TEST-MA-{uid}",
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
        var areaA1 = lease.Areas.Single(area => area.SpaceId == matrix.ChildA1.Id);
        var areaB = lease.Areas.Single(area => area.SpaceId == matrix.RootB.Id);

        var charge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = matrix.A1.Tenant.Id,
            SpaceId = null,
            LeaseId = lease.Id,
            SourceType = ChargeSourceType.Lease,
            PeriodStart = new DateTime(2026, 3, 1),
            PeriodEnd = new DateTime(2026, 3, 31),
            DueDate = new DateTime(2026, 4, 5),
            ExpectedAmount = 300m,
            TotalAmount = 300m,
            Status = ChargeStatus.Pending,
            LineItems =
            [
                new ChargeLineItem
                {
                    ChargeTypeId = matrix.ChargeType.Id,
                    Description = "Çok alanlı kalem",
                    Amount = 300m,
                    TotalAmount = 300m,
                    Details =
                    [
                        new ChargeLineItemDetail
                        {
                            LeaseAreaId = areaA1.Id, CalculationMethod = CalculationMethod.Fixed,
                            UnitValue = 100m, Multiplier = 1m, Amount = 100m
                        },
                        new ChargeLineItemDetail
                        {
                            LeaseAreaId = areaB.Id, CalculationMethod = CalculationMethod.Fixed,
                            UnitValue = 200m, Multiplier = 1m, Amount = 200m
                        }
                    ]
                }
            ]
        };
        Ctx.Charges.Add(charge);
        await Ctx.SaveChangesAsync();
        return new MultiAreaCharge(charge, charge.LineItems.Single(), areaA1, areaB);
    }

    [Fact]
    public async Task Scope_AllLeaseAreasInScope_SeesLeaseChargeInListPageAndDetails()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);
        var scope = TestScopes.For(matrix.RootA.Path, matrix.RootB.Path);
        var service = Service(scope);

        Assert.Contains(multi.Charge.Id, (await service.GetListAsync(new GetChargesInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 1000 }));
        Assert.Contains(multi.Charge.Id, page.Items.Select(item => item.Id));
        var details = await service.GetDetailsAsync(new GetChargeDetailsInput(multi.Charge.Id));
        Assert.Equal(multi.Charge.Id, details!.Id);
        Assert.Equal(2, details.Spaces.Count);

        var debt = await new ChargeLineItemRepository(Ctx)
            .GetTenantDebtDistributionAsync(matrix.A1.Tenant.Id, scope.SpaceScope);
        Assert.Equal(1300m, debt.Sum(slice => slice.Amount));
    }

    [Fact]
    public async Task Scope_OnlySomeLeaseAreasInScope_HidesLeaseCharge()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);
        var service = Service(matrix.ScopeA());

        Assert.DoesNotContain(multi.Charge.Id, (await service.GetListAsync(new GetChargesInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(multi.Charge.Id, page.Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => service.GetDetailsAsync(new GetChargeDetailsInput(multi.Charge.Id)), ErrorType.Forbidden, "CHARGE_FORBIDDEN");

        var debt = await new ChargeLineItemRepository(Ctx)
            .GetTenantDebtDistributionAsync(matrix.A1.Tenant.Id, matrix.ScopeA().SpaceScope);
        Assert.Equal(1000m, debt.Sum(slice => slice.Amount));
    }

    [Fact]
    public async Task Scope_NoLeaseAreaInScope_HidesLeaseCharge()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);
        var service = Service(matrix.ScopeNumericPrefix());

        Assert.DoesNotContain(multi.Charge.Id, (await service.GetListAsync(new GetChargesInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetChargesPageInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(multi.Charge.Id, page.Items.Select(item => item.Id));
        await ScopeAssert.RejectsAsync(
            () => service.GetDetailsAsync(new GetChargeDetailsInput(multi.Charge.Id)), ErrorType.Forbidden, "CHARGE_FORBIDDEN");

        var a2Scope = TestScopes.For(matrix.ChildA2.Path);
        var debt = await new ChargeLineItemRepository(Ctx).GetTenantDebtDistributionAsync(matrix.A1.Tenant.Id, a2Scope.SpaceScope);
        Assert.Empty(debt);
    }

    [Fact]
    public async Task Filter_SpaceId_MatchesLeaseChargeByEitherArea()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);
        var repository = new ChargeRepository(Ctx);
        var scope = matrix.ScopeGlobal().SpaceScope;

        foreach (var spaceId in new[] { matrix.ChildA1.Id, matrix.RootB.Id })
        {
            var page = await repository.GetPagedListAsync(new TableQuery { Size = 1000 }, null, scope, spaceId);
            Assert.Contains(multi.Charge.Id, page.Items.Select(item => item.Id));
        }

        var other = await repository.GetPagedListAsync(new TableQuery { Size = 1000 }, null, scope, matrix.ChildA2.Id);
        Assert.DoesNotContain(multi.Charge.Id, other.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Projection_LeaseCharge_UsesFirstAreaAndCountsAreas()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);

        var page = await new ChargeRepository(Ctx).GetPagedListAsync(
            new TableQuery { Size = 1000 }, null, matrix.ScopeGlobal().SpaceScope);

        var row = page.Items.Single(item => item.Id == multi.Charge.Id);
        Assert.Equal(matrix.ChildA1.Id, row.SpaceId);
        Assert.Equal(matrix.ChildA1.Name, row.SpaceName);
        Assert.Equal(2, row.AreaCount);
        Assert.EndsWith("(+1 alan)", row.SpaceDisplay);
    }

    [Fact]
    public async Task Details_LeaseCharge_FillsBreakdownThatSumsToLineItem()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);

        var details = await Service(matrix.ScopeGlobal()).GetDetailsAsync(new GetChargeDetailsInput(multi.Charge.Id));

        var item = Assert.Single(details!.LineItems);
        Assert.Equal(2, item.Details.Count);
        Assert.Equal(item.Amount, item.Details.Sum(detail => detail.Amount));
        Assert.Equal(
            new[] { multi.AreaA1.Id, multi.AreaB.Id }.Order(),
            item.Details.Select(detail => detail.LeaseAreaId).Order());
    }

    [Fact]
    public async Task PaymentBalance_LeaseCharge_ResolvesStoreOfAreaSpecificRouting()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);
        var generalAccountId = await PaymentLineItemTestHelper.CreateStoreAccountAsync(Ctx);
        var areaAccountId = await PaymentLineItemTestHelper.CreateStoreAccountAsync(Ctx);
        var generalStoreId = await Ctx.StoreAccounts.Where(account => account.Id == generalAccountId)
            .Select(account => account.StoreId).SingleAsync();
        var areaStoreId = await Ctx.StoreAccounts.Where(account => account.Id == areaAccountId)
            .Select(account => account.StoreId).SingleAsync();
        Ctx.PaymentStoreRoutings.AddRange(
            new PaymentStoreRouting { ChargeTypeId = matrix.ChargeType.Id, StoreId = generalStoreId },
            new PaymentStoreRouting { ChargeTypeId = matrix.ChargeType.Id, SpaceId = matrix.ChildA1.Id, StoreId = areaStoreId });
        await Ctx.SaveChangesAsync();

        var balance = await new ChargeLineItemRepository(Ctx).GetPaymentBalanceAsync(multi.LineItem.Id);

        Assert.Equal(matrix.ChildA1.Id, balance!.SpaceIdForRouting);
        var resolved = await new PaymentStoreResolver(new PaymentStoreRoutingRepository(Ctx))
            .ResolveAsync(new ResolvePaymentStoreInput(balance.ChargeTypeId, balance.SpaceIdForRouting));
        Assert.Equal(areaStoreId, resolved.StoreId);
        Assert.NotEqual(generalStoreId, resolved.StoreId);
    }

    [Fact]
    public async Task SpaceHistory_CountsLeaseChargeDetailEvenWhenLeaseAreaIsDeleted()
    {
        var matrix = await SeedAsync();
        var multi = await AddMultiAreaChargeAsync(matrix);
        var repository = new SpaceRepository(Ctx, TestBusinessClock.Create());
        var used = await SpaceTestSeed.AddRootAsync(Ctx, $"Detaylı alan {Guid.NewGuid():N}");
        var untouched = await SpaceTestSeed.AddRootAsync(Ctx, $"Boş alan {Guid.NewGuid():N}");
        var area = new LeaseArea { LeaseId = multi.Charge.LeaseId!.Value, SpaceId = used.Id, RentedArea = 1m, SnapshotPath = used.Path };
        Ctx.LeaseAreas.Add(area);
        await Ctx.SaveChangesAsync();
        Ctx.Set<ChargeLineItemDetail>().Add(new ChargeLineItemDetail
        {
            ChargeLineItemId = multi.LineItem.Id, LeaseAreaId = area.Id, CalculationMethod = CalculationMethod.Fixed,
            UnitValue = 1m, Multiplier = 1m, Amount = 1m
        });
        area.IsDeleted = true;
        await Ctx.SaveChangesAsync();

        Assert.True(await repository.HasHistoryAsync(used.Id));
        Assert.False(await repository.HasHistoryAsync(untouched.Id));
    }
}
