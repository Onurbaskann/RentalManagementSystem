using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class FrozenRateChargeGenerationTests : IDisposable
{
    private const int RentTypeId = 1;
    private static readonly DateTime Jan = new(2026, 1, 1);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public FrozenRateChargeGenerationTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private ChargeGenerationService CreateGeneration() => new(
        new ChargeRepository(_ctx),
        new ChargeTypeRepository(_ctx),
        new UnitOfWork(_ctx),
        new RateResolverService(
            new LeaseRateRepository(_ctx),
            new SpaceRateResolver(
                new SpaceRepository(_ctx, TestBusinessClock.Create()),
                new SpaceRateRepository(_ctx),
                new RateScheduleRepository(_ctx)),
            new LeaseRepository(_ctx, TestBusinessClock.Create()),
            new TenantRepository(_ctx, TestBusinessClock.Create())),
        new LeaseRepository(_ctx, TestBusinessClock.Create()),
        new LeaseRateRepository(_ctx),
        new SpaceRepository(_ctx, TestBusinessClock.Create()),
        new TenantRepository(_ctx, TestBusinessClock.Create()),
        TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(_ctx), new TestOperationalPolicyProvider());

    private sealed record Context(Category Category, Tenant Tenant, Space Parent);

    private async Task<Context> ContextAsync(decimal parentArea = 500m)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var category = new Category { Type = CategoryType.Tenant, Name = "Kategori", Code = $"KAT_{uid}" };
        _ctx.Kategoriler.Add(category);
        await _ctx.SaveChangesAsync();
        var tenant = new Tenant { TenantNo = $"T{uid}", Name = $"Kiracı {uid}", TenantCategoryId = category.Id };
        _ctx.Tenants.Add(tenant);
        await _ctx.SaveChangesAsync();
        var parent = await SpaceTestSeed.AddRootAsync(_ctx, $"Kat {uid}", parentArea);
        return new Context(category, tenant, parent);
    }

    private async Task<ChargeType> AddTypeAsync(ChargeTypeBehavior behavior, string name)
    {
        var uid = Guid.NewGuid().ToString("N")[..8];
        var type = new ChargeType { Name = name, Code = $"T_{uid}", Behavior = behavior };
        _ctx.ChargeTypes.Add(type);
        await _ctx.SaveChangesAsync();
        return type;
    }

    private async Task<Lease> LeaseAsync(
        Context context, DateTime start, DateTime end, params (Space Space, decimal Rented)[] spaces)
    {
        var lease = new Lease
        {
            LeaseNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = context.Tenant.Id,
            StartDate = start,
            EndDate = end,
            Status = LeaseStatus.Active
        };
        _ctx.Leases.Add(lease);
        await _ctx.SaveChangesAsync();
        foreach (var (space, rented) in spaces)
        {
            _ctx.LeaseAreas.Add(new LeaseArea
            {
                LeaseId = lease.Id,
                SpaceId = space.Id,
                RentedArea = rented,
                SnapshotArea = space.Area,
                SnapshotPath = space.Path
            });
        }

        await _ctx.SaveChangesAsync();
        return lease;
    }

    private async Task<int> AreaIdAsync(Lease lease, Space space)
        => await _ctx.LeaseAreas
            .Where(area => area.LeaseId == lease.Id && area.SpaceId == space.Id)
            .Select(area => area.Id)
            .SingleAsync();

    private async Task<LeaseRate> RowAsync(
        Context context, Lease lease, Space space, int chargeTypeId, DateTime from,
        CalculationMethod method, decimal unit, decimal kdv = 0m, bool frozen = true)
    {
        var row = new LeaseRate
        {
            LeaseId = lease.Id,
            LeaseAreaId = await AreaIdAsync(lease, space),
            ChargeTypeId = chargeTypeId,
            EffectiveFrom = from,
            TenantCategoryId = context.Category.Id,
            Source = LeaseRateSource.LeaseSpecific,
            CalculationMethod = method,
            UnitValue = unit,
            KdvRate = kdv,
            FrozenAt = frozen ? new DateTime(2026, 1, 1) : null
        };
        _ctx.SozlesmeTarifeler.Add(row);
        await _ctx.SaveChangesAsync();
        return row;
    }

    private async Task<List<Charge>> GenerateAsync(Lease lease)
    {
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        return await ChargesAsync(lease);
    }

    private Task<List<Charge>> ChargesAsync(Lease lease)
        => _ctx.Charges.AsNoTracking()
            .Include(charge => charge.LineItems).ThenInclude(item => item.Details)
            .Where(charge => charge.LeaseId == lease.Id)
            .OrderBy(charge => charge.PeriodStart).ThenBy(charge => charge.Id)
            .ToListAsync();

    [Fact]
    public async Task SingleArea_FullMonth_ShouldWriteOneDetailFromFrozenRow()
    {
        var context = await ContextAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 1, 31), (space, 20m));
        var row = await RowAsync(context, lease, space, RentTypeId, Jan, CalculationMethod.M2, 100m, 20m);

        var charge = Assert.Single(await GenerateAsync(lease));

        Assert.Null(charge.SpaceId);
        Assert.Equal(2000m, charge.ExpectedAmount);
        Assert.Equal(400m, charge.KdvAmount);
        Assert.Equal(2400m, charge.TotalAmount);
        var item = Assert.Single(charge.LineItems);
        Assert.Equal(LineItemSourceType.LeaseRateOverride, item.SourceType);
        Assert.Equal(100m, item.UnitValue);
        Assert.Equal(20m, item.Multiplier);
        var detail = Assert.Single(item.Details);
        Assert.Equal(row.Id, detail.LeaseRateId);
        Assert.Equal(row.LeaseAreaId, detail.LeaseAreaId);
        Assert.Equal(2000m, detail.Amount);
    }

    [Fact]
    public async Task SingleArea_ProRataFirstAndLastMonth_ShouldMatchPolicyAmounts()
    {
        var context = await ContextAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var start = new DateTime(2026, 1, 15);
        var end = new DateTime(2026, 3, 10);
        var lease = await LeaseAsync(context, start, end, (space, 60m));
        await RowAsync(context, lease, space, RentTypeId, Jan, CalculationMethod.Fixed, 3000m, 20m);

        var charges = await GenerateAsync(lease);

        Assert.Equal(3, charges.Count);
        foreach (var charge in charges)
        {
            var multiplier = ChargeProrationPolicy.CalculatePeriodMultiplier(charge.PeriodStart, start, end);
            var expected = ChargeAmountPolicy.Calculate(3000m, multiplier, 20m);
            Assert.Equal(expected.Amount, charge.ExpectedAmount);
            Assert.Equal(expected.VatAmount, charge.KdvAmount);
        }

        Assert.True(charges[0].ExpectedAmount < 3000m);
        Assert.Equal(3000m, charges[1].ExpectedAmount);
        Assert.True(charges[2].ExpectedAmount < 3000m);
    }

    [Theory]
    [InlineData(false, 6000)]
    [InlineData(true, 2000)]
    public async Task SingleArea_FixedSpaceRateRow_ShouldApplyRentedAreaShareOnlyInLeaseGroup(bool inGroup, decimal expected)
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync(ChargeTypeBehavior.MonthlyFixed, "Aidat");
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var spaceRate = await SpaceTestSeed.AddRateAsync(_ctx, context.Parent, context.Category.Id, type.Id, 6000m);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 1, 31), (space, 20m));
        if (inGroup)
        {
            var group = new LeaseGroup { SpaceId = space.Id };
            _ctx.LeaseGroups.Add(group);
            await _ctx.SaveChangesAsync();
            lease.LeaseGroupId = group.Id;
        }

        _ctx.SozlesmeTarifeler.Add(new LeaseRate
        {
            LeaseId = lease.Id,
            LeaseAreaId = await AreaIdAsync(lease, space),
            ChargeTypeId = type.Id,
            EffectiveFrom = Jan,
            TenantCategoryId = context.Category.Id,
            Source = LeaseRateSource.SpaceRate,
            SourceSpaceId = context.Parent.Id,
            SourceSpaceRateId = spaceRate.Id,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = 6000m,
            KdvRate = 0m,
            FrozenAt = Jan
        });
        await _ctx.SaveChangesAsync();

        var item = Assert.Single(Assert.Single(await GenerateAsync(lease)).LineItems);

        Assert.Equal(expected, item.Amount);
        Assert.Equal(LineItemSourceType.SpaceRate, item.SourceType);
    }

    [Fact]
    public async Task FrozenPrice_ShouldNotFollowLaterSpaceRateChange()
    {
        var context = await ContextAsync();
        var kat = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Kat 1", 500);
        var ofis = await SpaceTestSeed.AddChildAsync(_ctx, kat, "Ofis", 80);
        var rate = await SpaceTestSeed.AddRateAsync(
            _ctx, kat, context.Category.Id, RentTypeId, 400m, CalculationMethod.M2);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 1, 31), (ofis, 80m));
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);

        rate.UnitValue = 500m;
        await _ctx.SaveChangesAsync();
        var item = Assert.Single(Assert.Single(await GenerateAsync(lease)).LineItems);

        Assert.Equal(32000m, item.Amount);
        Assert.Equal(400m, item.UnitValue);
    }

    [Fact]
    public async Task NotChargedRow_ShouldProduceNoLineEvenWithGeneralRateOfAnotherYear()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync(ChargeTypeBehavior.MonthlyFixed, "Aidat");
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 1, 31), (space, 60m));
        await RowAsync(context, lease, space, RentTypeId, Jan, CalculationMethod.Fixed, 1000m);
        _ctx.SozlesmeTarifeler.Add(new LeaseRate
        {
            LeaseId = lease.Id,
            LeaseAreaId = await AreaIdAsync(lease, space),
            ChargeTypeId = type.Id,
            EffectiveFrom = Jan,
            TenantCategoryId = context.Category.Id,
            Source = LeaseRateSource.NotCharged,
            FrozenAt = Jan
        });
        _ctx.GenelTarifeler.Add(new RateSchedule
        {
            TenantCategoryId = context.Category.Id,
            Year = 2025,
            ChargeTypeId = type.Id,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = 700m,
            KdvRate = 0m,
            IsActive = true
        });
        await _ctx.SaveChangesAsync();

        var charge = Assert.Single(await GenerateAsync(lease));

        var item = Assert.Single(charge.LineItems);
        Assert.Equal(RentTypeId, item.ChargeTypeId);
    }

    [Fact]
    public async Task MultiArea_ShouldComposeSingleLineWithTwoDetails()
    {
        var context = await ContextAsync();
        var ofis = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis 102", 80);
        var masa = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Masa 2", 10);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 1, 31), (ofis, 80m), (masa, 10m));
        await RowAsync(context, lease, ofis, RentTypeId, Jan, CalculationMethod.M2, 400m, 20m);
        await RowAsync(context, lease, masa, RentTypeId, Jan, CalculationMethod.M2, 250m, 20m);

        var charge = Assert.Single(await GenerateAsync(lease));

        Assert.Null(charge.SpaceId);
        var item = Assert.Single(charge.LineItems);
        Assert.Equal(34500m, item.Amount);
        Assert.Equal(6900m, item.KdvAmount);
        Assert.Null(item.CalculationMethod);
        Assert.Null(item.UnitValue);
        Assert.Null(item.Multiplier);
        Assert.Equal(2, item.Details.Count);
        Assert.Equal(item.Amount, item.Details.Sum(detail => detail.Amount));
        Assert.Equal(item.KdvAmount, item.Details.Sum(detail => detail.KdvAmount));
        Assert.Equal(34500m, charge.ExpectedAmount);
    }

    [Fact]
    public async Task RateRows_ShouldSwitchFromTheirEffectiveMonth()
    {
        var context = await ContextAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (space, 60m));
        await RowAsync(context, lease, space, RentTypeId, new DateTime(2026, 3, 1), CalculationMethod.Fixed, 400m);
        await RowAsync(context, lease, space, RentTypeId, new DateTime(2026, 6, 1), CalculationMethod.Fixed, 450m);

        var charges = await GenerateAsync(lease);

        Assert.DoesNotContain(charges, c => c.PeriodStart < new DateTime(2026, 3, 1));
        Assert.Equal(400m, charges.Single(c => c.PeriodStart == new DateTime(2026, 5, 1)).ExpectedAmount);
        Assert.Equal(450m, charges.Single(c => c.PeriodStart == new DateTime(2026, 6, 1)).ExpectedAmount);
        Assert.Equal(450m, charges.Single(c => c.PeriodStart == new DateTime(2026, 12, 1)).ExpectedAmount);
    }

    [Fact]
    public async Task FirstMonthOneTime_ShouldAppearOnlyInStartMonth()
    {
        var context = await ContextAsync();
        var entry = await AddTypeAsync(ChargeTypeBehavior.FirstMonthOneTime, "Giriş");
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 3, 31), (space, 60m));
        await RowAsync(context, lease, space, RentTypeId, Jan, CalculationMethod.Fixed, 1000m);
        await RowAsync(context, lease, space, entry.Id, Jan, CalculationMethod.Fixed, 500m);

        var charges = await GenerateAsync(lease);

        Assert.Equal(3, charges.Count);
        Assert.Equal(2, charges[0].LineItems.Count);
        Assert.All(charges.Skip(1), charge => Assert.DoesNotContain(charge.LineItems, i => i.ChargeTypeId == entry.Id));
    }

    [Fact]
    public async Task Regeneration_ShouldRefillReplacedPeriodButNotPlainCancelledOne()
    {
        var context = await ContextAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 3, 31), (space, 60m));
        await RowAsync(context, lease, space, RentTypeId, Jan, CalculationMethod.Fixed, 1000m);
        var first = await GenerateAsync(lease);
        var january = await _ctx.Charges.SingleAsync(c => c.Id == first[0].Id);
        january.Status = ChargeStatus.Cancelled;
        january.IsReplacedByRegeneration = true;
        var february = await _ctx.Charges.SingleAsync(c => c.Id == first[1].Id);
        february.Status = ChargeStatus.Cancelled;
        await _ctx.SaveChangesAsync();

        var charges = await GenerateAsync(lease);

        Assert.Equal(2, charges.Count(c => c.PeriodStart == Jan));
        Assert.Equal(1, charges.Count(c => c.PeriodStart == new DateTime(2026, 2, 1)));
        Assert.Equal(1, charges.Count(c => c.PeriodStart == new DateTime(2026, 3, 1)));
    }

    private async Task<(LeaseServiceTestHarness Harness, LeaseServiceTestHarness.Seed Seed, Lease Lease)> ActiveLeaseAsync(
        DateTime end)
    {
        var harness = new LeaseServiceTestHarness(_ctx);
        var seed = await harness.SeedAsync(area: 50);
        var lease = await harness.LoadLeaseAsync(await harness.CreateService(seed.ApplicantId).CreateDraftAsync(new CreateLeaseDraftInput(
            [seed.SpaceId], seed.TenantId, Jan, end, 9, "Test",
            harness.Rates(seed))));
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, lease.Id);
        await CreateGeneration().GenerateForLeaseAsync(new GenerateLeaseChargesInput(lease.Id));
        return (harness, seed, lease);
    }

    [Fact]
    public async Task Extend_WithRateUpdate_ShouldWriteNewFrozenRowFromNextMonthAndChargeNewPrice()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 15));

        await harness.CreateService(seed.ReviewerId, KiraTakip.Authorization.PermissionCatalog.Lease.OverrideRate).ExtendAsync(new ExtendLeaseInput(
            lease.Id, new DateTime(2026, 6, 30), false, 0, null, null,
            [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1500, CalculationMethod.Fixed, 20)],
            await ExtensionDecisions.ForLeaseAsync(
                _ctx, lease.Id, new DateTime(2026, 6, 30), [seed.RentChargeTypeId])));

        var rows = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(r => r.LeaseId == lease.Id && r.ChargeTypeId == seed.RentChargeTypeId)
            .OrderBy(r => r.EffectiveFrom).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(1000m, rows[0].UnitValue);
        Assert.Equal(new DateTime(2026, 4, 1), rows[1].EffectiveFrom);
        Assert.Equal(1500m, rows[1].UnitValue);
        Assert.Equal(LeaseRateSource.LeaseSpecific, rows[1].Source);
        Assert.NotNull(rows[1].FrozenAt);

        var charges = await ChargesAsync(lease);
        Assert.All(
            charges.Where(c => c.PeriodStart >= new DateTime(2026, 4, 1)),
            c => Assert.Equal(1500m, c.ExpectedAmount));
        Assert.Equal(4, charges.Count(c => c.PeriodStart < new DateTime(2026, 4, 1)));
        Assert.Equal(3, charges.Count(c => c.PeriodStart >= new DateTime(2026, 4, 1)));
        Assert.All(
            charges.Where(c => c.PeriodStart < new DateTime(2026, 3, 1)),
            c => Assert.Equal(1000m, c.ExpectedAmount));
        var march = charges.Where(c => c.PeriodStart == new DateTime(2026, 3, 1)).ToList();
        var shortMarch = Assert.Single(march, c => c.IsReplacedByRegeneration);
        Assert.Equal(ChargeStatus.Cancelled, shortMarch.Status);
        var fullMarch = Assert.Single(march, c => !c.IsReplacedByRegeneration);
        Assert.Equal(shortMarch.Id, fullMarch.ReplacesChargeId);
        Assert.Equal(new DateTime(2026, 3, 31), fullMarch.PeriodEnd);
        Assert.Equal(1000m, fullMarch.ExpectedAmount);
    }

    [Fact]
    public async Task Extend_RateOverrideWithoutPermissionFromReader_ShouldBeRejectedAndWriteNothing()
    {
        var (harness, seed, lease) = await ActiveLeaseAsync(new DateTime(2026, 3, 15));
        var rowsBefore = await _ctx.SozlesmeTarifeler.AsNoTracking().CountAsync(r => r.LeaseId == lease.Id);

        var exception = await Assert.ThrowsAsync<BusinessException>(async () =>
            await harness.CreateService(seed.ReviewerId).ExtendAsync(new ExtendLeaseInput(
                lease.Id, new DateTime(2026, 6, 30), false, 0, null, null,
                [new LeaseRateOverrideInput(seed.RentChargeTypeId, 1500, CalculationMethod.Fixed, 20)],
                await ExtensionDecisions.ForLeaseAsync(
                    _ctx, lease.Id, new DateTime(2026, 6, 30), [seed.RentChargeTypeId]))));

        Assert.Equal(LeaseErrorCodes.OverrideRateForbidden, exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(rowsBefore, await _ctx.SozlesmeTarifeler.AsNoTracking().CountAsync(r => r.LeaseId == lease.Id));
    }

    [Fact]
    public async Task ReplaceAsync_ShouldNotTouchFrozenRows()
    {
        var context = await ContextAsync();
        var type = await AddTypeAsync(ChargeTypeBehavior.MonthlyFixed, "Aidat");
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (space, 60m));
        var frozen = await RowAsync(context, lease, space, type.Id, Jan, CalculationMethod.Fixed, 400m);
        var draft = await RowAsync(
            context, lease, space, RentTypeId, Jan, CalculationMethod.Fixed, 900m, frozen: false);

        await new LeaseRateRepository(_ctx).ReplaceAsync(lease.Id, context.Tenant.Id, Jan,
        [
            new LeaseRate
            {
                ChargeTypeId = type.Id,
                CalculationMethod = CalculationMethod.Fixed,
                UnitValue = 999m,
                KdvRate = 0m
            }
        ]);
        await _ctx.SaveChangesAsync();

        var rows = await _ctx.SozlesmeTarifeler.AsNoTracking().Where(r => r.LeaseId == lease.Id).ToListAsync();
        var kept = Assert.Single(rows);
        Assert.Equal(frozen.Id, kept.Id);
        Assert.Equal(400m, kept.UnitValue);
        Assert.NotNull(kept.FrozenAt);
        Assert.DoesNotContain(rows, r => r.Id == draft.Id);
    }

    [Fact]
    public async Task SoftDeleteByLeaseId_ShouldKeepFrozenRows()
    {
        var context = await ContextAsync();
        var space = await SpaceTestSeed.AddChildAsync(_ctx, context.Parent, "Ofis", 60);
        var lease = await LeaseAsync(context, Jan, new DateTime(2026, 12, 31), (space, 60m));
        var frozen = await RowAsync(context, lease, space, RentTypeId, Jan, CalculationMethod.Fixed, 400m);

        await new LeaseRateRepository(_ctx).SoftDeleteByLeaseIdAsync(lease.Id);
        await _ctx.SaveChangesAsync();

        Assert.True(await _ctx.SozlesmeTarifeler.AnyAsync(r => r.Id == frozen.Id));
    }
}
