using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Services.Interfaces.Leases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class LeaseBillingTermsTests : IDisposable
{
    private static readonly DateTime Start = new(2030, 1, 1);
    private static readonly DateTime End = new(2030, 12, 31);

    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly LeaseServiceTestHarness _harness;

    public LeaseBillingTermsTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _harness = new LeaseServiceTestHarness(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private CreateLeaseDraftInput Create(
        LeaseServiceTestHarness.Seed seed,
        BillingPeriod period = BillingPeriod.Monthly,
        DueDateRuleType rule = DueDateRuleType.FixedDayOfMonth,
        int dueDay = 10,
        bool tufe = false,
        decimal? bond = null,
        DateTime? start = null,
        DateTime? end = null,
        IReadOnlyCollection<LeaseRateOverrideInput>? rates = null)
        => new(
            [seed.SpaceId],
            seed.TenantId,
            start ?? Start,
            end ?? End,
            rule,
            dueDay,
            "Test",
            rates ?? _harness.Rates(seed),
            BillingPeriod: period,
            IsTufeIncreaseEnabled: tufe,
            PerformanceBondAmount: bond);

    private async Task<BusinessValidationException> RejectsAsync(
        LeaseServiceTestHarness.Seed seed, CreateLeaseDraftInput input, string code)
    {
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => _harness.CreateService(seed.ApplicantId).CreateDraftAsync(input));
        Assert.Equal(code, exception.Code);
        return exception;
    }

    private async Task<int> CreateOwnedDraftAsync(LeaseServiceTestHarness.Seed seed, CreateLeaseDraftInput input)
    {
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(input);
        var lease = await _ctx.Leases.SingleAsync(item => item.Id == id);
        lease.CreatedBy = seed.ApplicantId;
        await _ctx.SaveChangesAsync();
        return id;
    }

    private async Task<Lease> ReloadAsync(int leaseId)
    {
        _ctx.ChangeTracker.Clear();
        return await _ctx.Leases.AsNoTracking().SingleAsync(item => item.Id == leaseId);
    }

    [Fact]
    public async Task Create_UndefinedBillingPeriod_Rejected()
    {
        var seed = await _harness.SeedAsync();

        await RejectsAsync(seed, Create(seed, period: (BillingPeriod)2), "Lease.InvalidBillingPeriod");
    }

    [Theory]
    [InlineData(BillingPeriod.Quarterly)]
    [InlineData(BillingPeriod.Yearly)]
    public async Task Create_PeriodAboveMonthly_FixedDayRule_Rejected(BillingPeriod period)
    {
        var seed = await _harness.SeedAsync();

        await RejectsAsync(
            seed,
            Create(seed, period, DueDateRuleType.FixedDayOfMonth, 1),
            "Lease.BillingPeriodDueRuleLocked");
    }

    [Fact]
    public async Task Create_PeriodAboveMonthly_OffsetDayNotOne_Rejected()
    {
        var seed = await _harness.SeedAsync();

        await RejectsAsync(
            seed,
            Create(seed, BillingPeriod.Quarterly, DueDateRuleType.PeriodStartOffset, 5),
            "Lease.BillingPeriodDueRuleLocked");
    }

    [Fact]
    public async Task Create_Quarterly_OffsetDayOne_StoresAllThreeFields()
    {
        var seed = await _harness.SeedAsync();

        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(Create(
            seed, BillingPeriod.Quarterly, DueDateRuleType.PeriodStartOffset, 1,
            tufe: true, bond: 5000m, end: new DateTime(2031, 1, 1)));

        var lease = await ReloadAsync(id);
        Assert.Equal(BillingPeriod.Quarterly, lease.BillingPeriod);
        Assert.True(lease.IsTufeIncreaseEnabled);
        Assert.Equal(5000m, lease.PerformanceBondAmount);
    }

    [Fact]
    public async Task Create_PeriodAboveMonthly_NonRentOverride_Rejected()
    {
        var seed = await _harness.SeedAsync();
        var nonRent = (await new ChargeTypeRepository(_ctx).GetActiveGenerationTypesAsync())
            .FirstOrDefault(type => !string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(nonRent);
        var rates = new[] { new LeaseRateOverrideInput(nonRent.Id, 100, CalculationMethod.Fixed, 20) };

        var exception = await RejectsAsync(
            seed,
            Create(seed, BillingPeriod.Yearly, DueDateRuleType.PeriodStartOffset, 1, rates: rates),
            "Lease.BillingPeriodNonRentChargeForbidden");

        Assert.Equal("LeaseLineItems", exception.Field);
    }

    [Fact]
    public async Task Create_PeriodAboveMonthly_RentOverride_Accepted()
    {
        var seed = await _harness.SeedAsync();

        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(
            Create(seed, BillingPeriod.Yearly, DueDateRuleType.PeriodStartOffset, 1));

        Assert.Equal(BillingPeriod.Yearly, (await ReloadAsync(id)).BillingPeriod);
    }

    [Theory]
    [InlineData("2030-01-01", "2030-12-31", false)]
    [InlineData("2030-08-16", "2031-08-15", false)]
    [InlineData("2030-08-16", "2031-08-16", true)]
    [InlineData("2028-02-29", "2029-02-27", false)]
    [InlineData("2028-02-29", "2029-02-28", true)]
    public async Task Create_TufeFlag_OnlyWhenTermExceedsOneYear(string start, string end, bool accepted)
    {
        var seed = await _harness.SeedAsync();
        var input = Create(seed, tufe: true, start: DateTime.Parse(start), end: DateTime.Parse(end));

        if (accepted)
        {
            var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(input);
            Assert.True((await ReloadAsync(id)).IsTufeIncreaseEnabled);
        }
        else
        {
            var exception = await RejectsAsync(seed, input, "Lease.TufeIncreaseNotAllowed");
            Assert.Equal("IsTufeIncreaseEnabled", exception.Field);
        }
    }

    [Fact]
    public async Task Create_TufeFlagOff_ShortLease_Accepted()
    {
        var seed = await _harness.SeedAsync();

        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(Create(seed));

        Assert.False((await ReloadAsync(id)).IsTufeIncreaseEnabled);
    }

    [Theory]
    [InlineData("-1", "Lease.PerformanceBondNegative")]
    [InlineData("1000000000", "Lease.PerformanceBondTooLarge")]
    [InlineData("10.123", "Lease.PerformanceBondPrecision")]
    public async Task Create_InvalidPerformanceBond_Rejected(string amount, string code)
    {
        var seed = await _harness.SeedAsync();

        await RejectsAsync(
            seed,
            Create(seed, bond: decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)),
            code);
    }

    [Theory]
    [InlineData(BillingPeriod.Quarterly)]
    [InlineData(BillingPeriod.Yearly)]
    public async Task GroupFlow_PeriodAboveMonthly_Rejected(BillingPeriod period)
    {
        var seed = await _harness.SeedAsync();
        var rules = _harness.CreateApplicationRules();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => rules.ValidateApplicationDataAsync(
            [seed.SpaceId], seed.TenantId, Start, End, 1, [], false,
            isGroupFlow: true,
            billingTerms: new LeaseBillingTerms(period, DueDateRuleType.PeriodStartOffset, false)));

        Assert.Equal("LeaseGroup.BillingPeriodMustBeMonthly", exception.Code);
    }

    [Fact]
    public async Task GroupFlow_Monthly_Accepted()
    {
        var seed = await _harness.SeedAsync();
        var rules = _harness.CreateApplicationRules();

        var validated = await rules.ValidateApplicationDataAsync(
            [seed.SpaceId], seed.TenantId, Start, End, 10, [], false,
            isGroupFlow: true,
            billingTerms: new LeaseBillingTerms(BillingPeriod.Monthly, DueDateRuleType.FixedDayOfMonth, false));

        Assert.Single(validated);
    }

    [Fact]
    public async Task UpdateDraft_KeepsBillingTermsAndBond()
    {
        var seed = await _harness.SeedAsync();
        var service = _harness.CreateService(seed.ApplicantId);
        var id = await CreateOwnedDraftAsync(seed, Create(
            seed, BillingPeriod.Quarterly, DueDateRuleType.PeriodStartOffset, 1,
            tufe: true, bond: 7500m, end: new DateTime(2031, 1, 1)));
        var lease = await ReloadAsync(id);

        await service.UpdateDraftAsync(new UpdateLeaseDraftInput(
            id, [seed.SpaceId], seed.TenantId, Start, new DateTime(2031, 1, 1),
            DueDateRuleType.PeriodStartOffset, 1, "Güncellendi", _harness.Rates(seed), lease.RowVersion,
            BillingPeriod: BillingPeriod.Quarterly,
            IsTufeIncreaseEnabled: true,
            PerformanceBondAmount: 7500m));

        var updated = await ReloadAsync(id);
        Assert.Equal("Güncellendi", updated.Description);
        Assert.Equal(BillingPeriod.Quarterly, updated.BillingPeriod);
        Assert.True(updated.IsTufeIncreaseEnabled);
        Assert.Equal(7500m, updated.PerformanceBondAmount);
    }

    [Fact]
    public async Task UpdateDraft_ShorteningBelowOneYear_WithTufeFlag_Rejected()
    {
        var seed = await _harness.SeedAsync();
        var service = _harness.CreateService(seed.ApplicantId);
        var id = await CreateOwnedDraftAsync(seed, Create(seed, tufe: true, end: new DateTime(2031, 1, 1)));
        var lease = await ReloadAsync(id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => service.UpdateDraftAsync(
            new UpdateLeaseDraftInput(
                id, [seed.SpaceId], seed.TenantId, Start, End,
                DueDateRuleType.FixedDayOfMonth, 10, "Kısa", _harness.Rates(seed), lease.RowVersion,
                IsTufeIncreaseEnabled: true)));

        Assert.Equal("Lease.TufeIncreaseNotAllowed", exception.Code);
    }

    [Fact]
    public async Task ResubmitRevision_KeepsBillingTermsAndBond()
    {
        var seed = await _harness.SeedAsync();
        var applicant = _harness.CreateService(seed.ApplicantId);
        var id = await CreateOwnedDraftAsync(seed, Create(
            seed, BillingPeriod.Yearly, DueDateRuleType.PeriodStartOffset, 1, bond: 1200.50m));
        var lease = await ReloadAsync(id);
        await _harness.CreateService(seed.ReviewerId).RequestRevisionAsync(
            new RequestLeaseRevisionInput(id, "Düzeltin", lease.RowVersion));
        lease = await ReloadAsync(id);

        await applicant.ResubmitRevisionAsync(new ResubmitLeaseRevisionInput(
            id, [seed.SpaceId], seed.TenantId, Start, End,
            DueDateRuleType.PeriodStartOffset, 1, "Düzeltildi", _harness.Rates(seed), "Gönder", lease.RowVersion,
            BillingPeriod: BillingPeriod.Yearly,
            PerformanceBondAmount: 1200.50m));

        var updated = await ReloadAsync(id);
        Assert.Equal(LeaseStatus.Draft, updated.Status);
        Assert.Equal(BillingPeriod.Yearly, updated.BillingPeriod);
        Assert.Equal(1200.50m, updated.PerformanceBondAmount);
    }

    private async Task<(LeaseServiceTestHarness.Seed Seed, int LeaseId)> QuarterlyDraftAsync()
    {
        var seed = await _harness.SeedAsync();
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(
            Create(seed, BillingPeriod.Quarterly, DueDateRuleType.PeriodStartOffset, 1));
        return (seed, id);
    }

    [Fact]
    public async Task Approval_Quarterly_NonRentNotCharged_Passes()
    {
        var (_, id) = await QuarterlyDraftAsync();

        await LeaseRateFreezing.FreezeAsync(_ctx, id);

        Assert.True(await _ctx.SozlesmeTarifeler.AnyAsync(rate => rate.LeaseId == id));
    }

    [Fact]
    public async Task Approval_Quarterly_NonRentChargedDecision_Rejected()
    {
        var (_, id) = await QuarterlyDraftAsync();
        var service = _harness.CreateFreezeService();
        var plan = await service.BuildPlanByIdAsync(
            new BuildLeaseRateFreezePlanByIdInput(id, Start, Start.Year));
        var nonRent = plan.MissingLines.Where(line => !line.BlocksApproval).ToList();
        Assert.NotEmpty(nonRent);
        var decisions = nonRent
            .Select(line => new LeaseRateFreezeDecision(
                line.LeaseAreaId, line.ChargeTypeId, false, CalculationMethod.Fixed, 100m, 0m))
            .ToList();

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            service.ApplyAsync(new LeaseRateFreezePlanDecisionsInput(plan, decisions)));

        Assert.Equal("Lease.BillingPeriodNonRentChargeForbidden", exception.Code);
    }

    private async Task<(Lease Lease, List<LeaseRateFreezeDecision> Decisions)> ActiveQuarterlyWithChargedNonRentAsync()
    {
        var (_, id) = await QuarterlyDraftAsync();
        var draft = await _ctx.Leases.SingleAsync(item => item.Id == id);
        draft.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, id);
        var lease = await _ctx.Leases.Include(item => item.Areas).SingleAsync(item => item.Id == id);
        var lines = await _harness.CreateFreezeService()
            .GetRegenerationRatesAsync(new GetLeaseRegenerationRatesInput(lease, Start));
        var decisions = lines
            .Where(line => line.NeedsDecision && !line.Current.ChargeTypeCode.Equals(
                BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase))
            .Select(line => new LeaseRateFreezeDecision(
                line.Current.LeaseAreaId, line.Current.ChargeTypeId, false, CalculationMethod.Fixed, 100m, 0m))
            .ToList();
        Assert.NotEmpty(decisions);
        return (lease, decisions);
    }

    [Fact]
    public async Task Extension_Quarterly_NonRentChargedDecision_Rejected()
    {
        var (lease, decisions) = await ActiveQuarterlyWithChargedNonRentAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(() => _harness.CreateFreezeService()
            .ApplyExtensionAsync(new ApplyLeaseRateExtensionInput(lease, new DateTime(2031, 3, 31), decisions, true)));

        Assert.Equal("Lease.BillingPeriodNonRentChargeForbidden", exception.Code);
    }

    [Fact]
    public async Task Regeneration_Quarterly_NonRentChargedDecision_Rejected()
    {
        var (lease, decisions) = await ActiveQuarterlyWithChargedNonRentAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(() => _harness.CreateFreezeService()
            .ApplyRegenerationAsync(new ApplyLeaseRateRegenerationInput(lease, Start, decisions, true)));

        Assert.Equal("Lease.BillingPeriodNonRentChargeForbidden", exception.Code);
    }

    [Fact]
    public async Task Extension_Quarterly_NonRentSpaceRate_AutoNotCharged()
    {
        var (seed, id) = await QuarterlyDraftAsync();
        var draft = await _ctx.Leases.SingleAsync(item => item.Id == id);
        draft.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();
        await LeaseRateFreezing.FreezeAsync(_ctx, id);
        var nonRent = (await new ChargeTypeRepository(_ctx).GetActiveGenerationTypesAsync())
            .First(type => !string.Equals(type.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));
        var space = await _ctx.Spaces.SingleAsync(item => item.Id == seed.SpaceId);
        var categoryId = await _ctx.Tenants.Where(tenant => tenant.Id == seed.TenantId)
            .Select(tenant => tenant.TenantCategoryId).SingleAsync();
        await SpaceTestSeed.AddRateAsync(_ctx, space, categoryId, nonRent.Id, 500);
        var lease = await _ctx.Leases.Include(item => item.Areas).SingleAsync(item => item.Id == id);
        var newEnd = new DateTime(2031, 3, 31);
        var service = _harness.CreateFreezeService();

        var preview = await service.GetExtensionPreviewAsync(new GetLeaseRateExtensionPreviewInput(lease, newEnd));
        var line = Assert.Single(preview.Lines, item => item.Current.ChargeTypeId == nonRent.Id);
        Assert.Equal(LeaseRateSource.NotCharged, line.Current.Source);
        Assert.False(line.NeedsDecision);

        var decisions = await ExtensionDecisions.ForLeaseAsync(_ctx, id, newEnd);
        await service.ApplyExtensionAsync(new ApplyLeaseRateExtensionInput(lease, newEnd, decisions, true));
        await _ctx.SaveChangesAsync();

        var extended = await _ctx.SozlesmeTarifeler.AsNoTracking()
            .Where(rate => rate.LeaseId == id && rate.ChargeTypeId == nonRent.Id && rate.EffectiveFrom > Start)
            .ToListAsync();
        var row = Assert.Single(extended);
        Assert.Equal(LeaseRateSource.NotCharged, row.Source);
        Assert.Null(row.UnitValue);
    }

    [Fact]
    public async Task Approval_Monthly_NonRentChargedDecision_Allowed()
    {
        var seed = await _harness.SeedAsync();
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(Create(seed));
        var service = _harness.CreateFreezeService();
        var plan = await service.BuildPlanByIdAsync(
            new BuildLeaseRateFreezePlanByIdInput(id, Start, Start.Year));
        var decisions = plan.MissingLines
            .Select(line => new LeaseRateFreezeDecision(
                line.LeaseAreaId, line.ChargeTypeId, false, CalculationMethod.Fixed, 100m, 0m))
            .ToList();

        await service.ApplyAsync(new LeaseRateFreezePlanDecisionsInput(plan, decisions));
    }

    [Fact]
    public async Task UpdateDueDate_PeriodAboveMonthly_Conflict()
    {
        var seed = await _harness.SeedAsync();
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(
            Create(seed, BillingPeriod.Quarterly, DueDateRuleType.PeriodStartOffset, 1));
        var lease = await _ctx.Leases.SingleAsync(item => item.Id == id);
        lease.Status = LeaseStatus.Active;
        await _ctx.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(
            () => _harness.CreateService(seed.ReviewerId).UpdateDueDateAsync(
                new UpdateLeaseDueDateInput(id, DueDateRuleType.PeriodStartOffset, 5, null)));

        Assert.Equal(ErrorType.Conflict, exception.ErrorType);
        Assert.Equal("Lease.DueDateLockedForPeriod", exception.Code);
        Assert.Equal(1, (await ReloadAsync(id)).DueDay);
    }

    [Theory]
    [InlineData(LeaseStatus.Draft)]
    [InlineData(LeaseStatus.Active)]
    [InlineData(LeaseStatus.Terminated)]
    public async Task UpdatePerformanceBond_AnyStatus_Updates(LeaseStatus status)
    {
        var seed = await _harness.SeedAsync();
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(Create(seed, bond: 100m));
        var lease = await _ctx.Leases.SingleAsync(item => item.Id == id);
        lease.Status = status;
        await _ctx.SaveChangesAsync();

        await _harness.CreateService(seed.ReviewerId)
            .UpdatePerformanceBondAsync(new UpdateLeasePerformanceBondInput(id, 2500.75m));

        Assert.Equal(2500.75m, (await ReloadAsync(id)).PerformanceBondAmount);
    }

    [Fact]
    public async Task UpdatePerformanceBond_Null_Clears()
    {
        var seed = await _harness.SeedAsync();
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(Create(seed, bond: 100m));

        await _harness.CreateService(seed.ReviewerId)
            .UpdatePerformanceBondAsync(new UpdateLeasePerformanceBondInput(id, null));

        Assert.Null((await ReloadAsync(id)).PerformanceBondAmount);
    }

    [Theory]
    [InlineData("-0.01", "Lease.PerformanceBondNegative")]
    [InlineData("1000000000", "Lease.PerformanceBondTooLarge")]
    [InlineData("1.005", "Lease.PerformanceBondPrecision")]
    public async Task UpdatePerformanceBond_InvalidAmount_RejectedWithoutWrite(string amount, string code)
    {
        var seed = await _harness.SeedAsync();
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(Create(seed, bond: 100m));

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => _harness.CreateService(seed.ReviewerId).UpdatePerformanceBondAsync(
                new UpdateLeasePerformanceBondInput(
                    id, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture))));

        Assert.Equal(code, exception.Code);
        Assert.Equal(100m, (await ReloadAsync(id)).PerformanceBondAmount);
    }

    [Fact]
    public async Task UpdatePerformanceBond_OutOfScope_Forbidden()
    {
        var seed = await _harness.SeedAsync();
        var id = await _harness.CreateService(seed.ApplicantId).CreateDraftAsync(Create(seed, bond: 100m));
        var outOfScope = new LeaseServiceTestHarness(_ctx, TestScopes.For()).CreateService(seed.ReviewerId);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => outOfScope.UpdatePerformanceBondAsync(new UpdateLeasePerformanceBondInput(id, 999m)));

        Assert.Equal(ErrorType.Forbidden, exception.ErrorType);
        Assert.Equal(100m, (await ReloadAsync(id)).PerformanceBondAmount);
    }

    [Fact]
    public async Task UpdatePerformanceBond_UnknownLease_NotFound()
    {
        var seed = await _harness.SeedAsync();

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => _harness.CreateService(seed.ReviewerId)
                .UpdatePerformanceBondAsync(new UpdateLeasePerformanceBondInput(int.MaxValue, 1m)));

        Assert.Equal(ErrorType.NotFound, exception.ErrorType);
    }
}
