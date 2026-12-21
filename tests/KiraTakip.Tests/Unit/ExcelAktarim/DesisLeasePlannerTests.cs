using KiraTakip.ExcelAktarim.Desis;
using KiraTakip.Models.Enums;
using static KiraTakip.Tests.Unit.ExcelAktarim.DesisTestData;

namespace KiraTakip.Tests.Unit.ExcelAktarim;

public class DesisLeasePlannerTests
{
    private static readonly DateTime Start = new(2020, 3, 15);
    private static readonly DateTime End = new(2025, 3, 14);
    private static readonly DateTime Today = new(2023, 1, 1);

    private static DesisLeasePlan Plan(
        DesisContractRow contract,
        IEnumerable<DesisRentChangeRow>? changes = null,
        IEnumerable<DesisCpiRateRow>? rates = null,
        DateTime? today = null,
        IEnumerable<string>? multiPointCodes = null,
        string placeName = "HAZ.010 TEST YER",
        decimal vat = 20m)
    {
        var (spaces, tenants) = SinglePlace(contract.Id!.Value, contract.BaseRent ?? 0m, vat, multiPointCodes, placeName);
        var place = Place(1, placeName, contract: contract.Id, rent: contract.BaseRent, vat: vat);
        return DesisLeasePlanner.Build(
            [contract], [place], spaces, tenants, changes ?? [], rates ?? [], today ?? Today);
    }

    [Fact]
    public void Build_TufeChain_ReportsOneCentDifferenceBetweenStepwiseAndSingleRounding()
    {
        var plan = Plan(
            Contract(43, Start, End, baseRent: 105m),
            [RentChange(1, 43, Inc(new DateTime(2021, 3, 15), 1.5m)), RentChange(2, 43, Inc(new DateTime(2022, 3, 15), 1.5m))],
            [Cpi(2021, 2, 1.5m), Cpi(2022, 2, 1.5m)]);

        var lease = Assert.Single(plan.Leases);
        Assert.True(lease.IsTufeIncreaseEnabled);
        Assert.Equal(2, lease.TufeSteps.Count);
        Assert.Equal(106.58m, lease.TufeSteps[0].SystemTotal);
        Assert.Equal(106.58m, lease.TufeSteps[0].ExpectedTotal);
        Assert.Equal(108.18m, lease.TufeSteps[1].SystemTotal);
        Assert.Equal(108.17m, lease.TufeSteps[1].ExpectedTotal);
        Assert.Equal(0.01m, lease.TufeSteps[1].Difference);
        Assert.True(lease.TufeSteps[1].WithinTolerance);
        Assert.Single(plan.Report, r => r.Category == DesisReportCategory.Difference);
    }

    [Fact]
    public void Build_TufeStep_UsesMonthBeforeAnniversaryAsReference()
    {
        var plan = Plan(
            Contract(43, Start, End, baseRent: 4500m),
            [RentChange(1, 43, Inc(new DateTime(2021, 3, 15), 55.30m))],
            [Cpi(2021, 2, 55.30m), Cpi(2021, 3, 99m)]);

        var step = Assert.Single(Assert.Single(plan.Leases).TufeSteps);
        Assert.Equal((2021, 2), (step.ReferenceYear, step.ReferenceMonth));
        Assert.Equal(55.30m, step.RatePercent);
        Assert.Equal(6988.50m, step.SystemTotal);
    }

    [Fact]
    public void Build_TufeStep_ToleranceScalesWithPointCount()
    {
        var step = new DesisTufeStep(Start, 2021, 2, 1m, new decimal[8], 0m);
        var off = step with { PointRents = Enumerable.Repeat(0.01m, 8).ToArray() };

        Assert.True(off.WithinTolerance);
        Assert.False((off with { PointRents = Enumerable.Repeat(0.02m, 8).ToArray() }).WithinTolerance);
    }

    [Fact]
    public void Build_MissingCpiRate_RejectsContractWithReason()
    {
        var plan = Plan(
            Contract(43, Start, End),
            [RentChange(1, 43, Inc(new DateTime(2021, 3, 15), 1m))],
            []);

        Assert.Empty(plan.Leases);
        var excluded = Assert.Single(plan.Excluded);
        Assert.Contains("02/2021", excluded.Reason);
    }

    [Fact]
    public void Build_InactiveCpiRate_IsTreatedAsMissing()
    {
        var plan = Plan(
            Contract(43, Start, End),
            [RentChange(1, 43, Inc(new DateTime(2021, 3, 15), 1.5m))],
            [Cpi(2021, 2, 1.5m, active: false)]);

        Assert.Empty(plan.Leases);
    }

    [Fact]
    public void Build_RentChangeFarFromAnyAnniversary_RejectsContract()
    {
        var plan = Plan(
            Contract(43, Start, End),
            [RentChange(1, 43, Inc(new DateTime(2021, 9, 1), 1m))],
            [Cpi(2021, 8, 1m)]);

        Assert.Empty(plan.Leases);
        Assert.Contains("yıldönümüne", Assert.Single(plan.Excluded).Reason);
    }

    [Fact]
    public void Build_NoTufeRows_LeavesTufeFlagOff()
    {
        var plan = Plan(Contract(43, Start, End));

        var lease = Assert.Single(plan.Leases);
        Assert.False(lease.IsTufeIncreaseEnabled);
        Assert.Empty(lease.TufeSteps);
        Assert.DoesNotContain(plan.Report, r => r.Message.Contains("TÜFE artışı girilmemiş"));
    }

    [Fact]
    public void Build_AnniversariesWithoutIncrease_AreReportedOnlyWhenFlagOnAndAlreadyDue()
    {
        var plan = Plan(
            Contract(43, Start, End),
            [RentChange(1, 43, Inc(new DateTime(2021, 3, 15), 1m))],
            [Cpi(2021, 2, 1m)],
            today: new DateTime(2024, 6, 1));

        var missing = plan.Report.Where(r => r.Message.Contains("TÜFE artışı girilmemiş")).ToList();
        Assert.Equal(3, missing.Count);
        Assert.Contains(missing, r => r.Message.StartsWith("15.03.2024"));
        Assert.DoesNotContain(missing, r => r.Message.StartsWith("15.03.2025"));
    }

    [Theory]
    [InlineData(111)]
    [InlineData(112)]
    [InlineData(114)]
    [InlineData(115)]
    public void Build_SpecialContracts_ArePlannedWithSpecialDescriptionAndTufeOff(int id)
    {
        var plan = Plan(Contract(id, Start, End, period: "Yıllık"));

        var lease = Assert.Single(plan.Leases);
        Assert.Empty(plan.Excluded);
        Assert.Same(DesisConstants.SpecialContracts[id], lease.Special);
        Assert.False(lease.IsTufeIncreaseEnabled);
        Assert.StartsWith("DESİS'te bu sözleşme \"irtifak/inşaat özel düzeni\"", lease.Description);
        Assert.Contains("15.03.2020", lease.Description);
    }

    [Fact]
    public void Build_SpecialContractWithTufeIncrease_IsRejected()
    {
        var plan = Plan(
            Contract(112, Start, End, period: "Yıllık"),
            [RentChange(1, 112, Inc(new DateTime(2021, 3, 15), 1m))],
            [Cpi(2021, 2, 1m)]);

        Assert.Empty(plan.Leases);
        Assert.Contains("TÜFE", Assert.Single(plan.Excluded).Reason);
    }

    [Fact]
    public void Build_RegularContract_HasNoSpecialMarker()
    {
        var lease = Assert.Single(Plan(Contract(43, Start, End)).Leases);
        Assert.Null(lease.Special);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(113)]
    public void Build_ExcludedContracts_AreListedAndNotPlanned(int id)
    {
        var plan = Plan(Contract(id, Start, End));

        Assert.Empty(plan.Leases);
        Assert.Equal(id, Assert.Single(plan.Excluded).ContractId);
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Excluded && r.Subject == $"Sözleşme {id}");
    }

    [Theory]
    [InlineData("3 aylık", BillingPeriod.Quarterly)]
    [InlineData("Yıllık", BillingPeriod.Yearly)]
    [InlineData("Aylık", BillingPeriod.Monthly)]
    public void ParsePeriod_RecognisesKnownTexts(string text, BillingPeriod expected)
        => Assert.Equal(expected, DesisLeasePlanner.ParsePeriod(text));

    [Theory]
    [InlineData("")]
    [InlineData("12 Aylık")]
    [InlineData("6 Aylık")]
    [InlineData("belirsiz")]
    public void ParsePeriod_ReturnsNull_ForUnknownText(string text)
        => Assert.Null(DesisLeasePlanner.ParsePeriod(text));

    [Fact]
    public void Build_UnknownPeriod_RejectsContract()
    {
        var plan = Plan(Contract(43, Start, End, period: "belirsiz"));

        Assert.Empty(plan.Leases);
        Assert.Contains("dönem", Assert.Single(plan.Excluded).Reason);
    }

    [Fact]
    public void Build_QuarterlyAndYearly_UsePeriodStartOffsetDayOne()
    {
        var plan = Plan(Contract(43, Start, End, period: "Yıllık"));

        var lease = Assert.Single(plan.Leases);
        Assert.Equal(BillingPeriod.Yearly, lease.BillingPeriod);
        Assert.Equal(DueDateRuleType.PeriodStartOffset, lease.DueDateRuleType);
        Assert.Equal(1, lease.DueDay);
    }

    [Fact]
    public void Build_MultiPoint_SplitsRentEvenly_WithCentRemainderOnLastPoint()
    {
        var plan = Plan(
            Contract(5, Start, End, baseRent: 100.01m),
            multiPointCodes: ["HAZ.010"],
            placeName: "HAZ.010 3 ADET TEST YERI");

        var lease = Assert.Single(plan.Leases);
        Assert.Equal(3, lease.SpaceKeys.Count);
        Assert.Equal(new[] { 33.33m, 33.33m, 33.35m }, lease.BasePointRents);
        Assert.Equal(100.01m, lease.BasePointRents.Sum());
        Assert.Equal(100.01m, lease.BasePeriodRent);
    }

    [Fact]
    public void Build_MultiPointTufe_AppliesStepToEachPoint()
    {
        var plan = Plan(
            Contract(5, Start, End, baseRent: 90m),
            [RentChange(1, 5, Inc(new DateTime(2021, 3, 15), 10m))],
            [Cpi(2021, 2, 10m)],
            multiPointCodes: ["HAZ.010"],
            placeName: "HAZ.010 3 ADET TEST YERI");

        var step = Assert.Single(Assert.Single(plan.Leases).TufeSteps);
        Assert.Equal(new[] { 33m, 33m, 33m }, step.PointRents);
        Assert.Equal(99m, step.ExpectedTotal);
        Assert.Equal(0m, step.Difference);
    }

    [Fact]
    public void Build_DesisPercentDifferentFromCpiSheet_ReportsAndUsesSheet()
    {
        var plan = Plan(
            Contract(43, Start, End, baseRent: 100m),
            [RentChange(1, 43, Inc(new DateTime(2021, 3, 15), 10m))],
            [Cpi(2021, 2, 20m)]);

        Assert.Equal(120m, Assert.Single(Assert.Single(plan.Leases).TufeSteps).SystemTotal);
        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Difference && r.Message.Contains("farklı"));
    }

    [Fact]
    public void Build_RentChangeWithParseError_RejectsContract()
    {
        var plan = Plan(Contract(43, Start, End), [new DesisRentChangeRow(1, 1, 43, [], "bozuk")]);

        Assert.Empty(plan.Leases);
    }

    [Fact]
    public void Build_InvoiceCharges_AreReportedAsNotTransferred()
    {
        var (spaces, tenants) = SinglePlace(43);
        var charges = new[]
        {
            new DesisChargeRow(1, 1, 43, DesisConstants.ChargeTypeInvoice, DesisConstants.ChargeStatusOverdue, null, null, null, null, null, null, null),
            new DesisChargeRow(2, 2, 43, DesisConstants.ChargeTypeRent, DesisConstants.ChargeStatusOpen, null, null, null, null, null, null, null)
        };

        var plan = DesisLeasePlanner.Build([Contract(43, Start, End)], [Place(1, "HAZ.010 TEST YER", contract: 43)], spaces, tenants, [], [], Today, charges);

        Assert.Contains(plan.Report, r => r.Category == DesisReportCategory.Excluded && r.Message.StartsWith("1 fatura"));
    }

    [Fact]
    public void Build_VatComesFromDesisPlaceRow()
    {
        var plan = Plan(Contract(43, Start, End), vat: 0m);

        Assert.Equal(0m, Assert.Single(plan.Leases).VatRatePercent);
    }

    [Fact]
    public void Build_EndedBeforeToday_ExpectsEnded()
    {
        var plan = Plan(Contract(43, Start, new DateTime(2022, 3, 14)));

        Assert.True(Assert.Single(plan.Leases).ExpectEnded);
    }

    [Fact]
    public void Build_SignDateDifferentFromStart_WritesDescriptionNote()
    {
        var plan = Plan(Contract(43, Start, End, sign: new DateTime(2020, 3, 20)));

        Assert.Equal("İmza tarihi: 20.03.2020", Assert.Single(plan.Leases).Description);
    }

    [Fact]
    public void Build_SignDateEqualToStart_LeavesDescriptionEmpty()
    {
        var plan = Plan(Contract(43, Start, End, sign: Start));

        Assert.Null(Assert.Single(plan.Leases).Description);
    }

    [Fact]
    public void Build_PerformanceBond_IsCarriedOnlyWhenPositive()
    {
        var withBond = Plan(Contract(43, Start, End, bond: 2500m));
        var zeroBond = Plan(Contract(44, Start, End, bond: 0m));

        Assert.Equal(2500m, Assert.Single(withBond.Leases).PerformanceBondAmount);
        Assert.Null(Assert.Single(zeroBond.Leases).PerformanceBondAmount);
    }

    [Fact]
    public void Build_NonActiveOrNonTryContract_IsRejected()
    {
        Assert.Empty(Plan(Contract(43, Start, End, status: "Pasif")).Leases);
        Assert.Empty(Plan(Contract(44, Start, End, currency: "USD")).Leases);
    }

    [Fact]
    public void Build_ContractWithoutTenantOrSpace_IsRejected()
    {
        var (spaces, tenants) = SinglePlace(1);

        var plan = DesisLeasePlanner.Build(
            [Contract(2, Start, End)], [Place(1, "HAZ.010 TEST YER", contract: 2)], spaces, tenants, [], [], Today);

        Assert.Empty(plan.Leases);
        Assert.Equal(2, Assert.Single(plan.Excluded).ContractId);
    }

    [Fact]
    public void Build_DesisContractNumberIsNeverCarried()
    {
        var properties = typeof(DesisPlannedLease).GetProperties().Select(p => p.Name);

        Assert.DoesNotContain(properties, n => n.Contains("LeaseNo") || n.Contains("ContractNo"));
    }
}
