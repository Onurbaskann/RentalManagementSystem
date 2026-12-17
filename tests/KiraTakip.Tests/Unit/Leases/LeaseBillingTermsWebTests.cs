using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class LeaseBillingTermsWebTests
{
    private static CreateLeaseViewModel Valid() => new()
    {
        SpaceIds = [1],
        TenantId = 1,
        StartDate = new DateTime(2030, 1, 1),
        EndDate = new DateTime(2030, 12, 31),
        DueDateRuleType = DueDateRuleType.FixedDayOfMonth,
        DueDay = 10
    };

    private static bool Rejects(CreateLeaseViewModel model, string field)
    {
        var result = new CreateLeaseViewModelValidator().Validate(model);
        return !result.IsValid && result.Errors.Any(error => error.Field == field);
    }

    [Fact]
    public void NewForm_DefaultsToMonthlyWithoutTufeOrBond()
    {
        var model = new CreateLeaseViewModel();

        Assert.Equal(BillingPeriod.Monthly, model.BillingPeriod);
        Assert.False(model.IsTufeIncreaseEnabled);
        Assert.Null(model.PerformanceBondAmount);
        Assert.Equal(BillingPeriod.Monthly, new LeaseDraftViewModel().BillingPeriod);
        Assert.True(new CreateLeaseViewModelValidator().Validate(Valid()).IsValid);
    }

    [Fact]
    public void Validator_RejectsUndefinedPeriod()
    {
        var model = Valid();
        model.BillingPeriod = (BillingPeriod)2;

        Assert.True(Rejects(model, nameof(model.BillingPeriod)));
    }

    [Theory]
    [InlineData(DueDateRuleType.FixedDayOfMonth, 1, true)]
    [InlineData(DueDateRuleType.PeriodStartOffset, 5, true)]
    [InlineData(DueDateRuleType.PeriodStartOffset, 1, false)]
    public void Validator_PeriodAboveMonthly_RequiresOffsetDayOne(DueDateRuleType rule, int day, bool rejected)
    {
        var model = Valid();
        model.BillingPeriod = BillingPeriod.Quarterly;
        model.DueDateRuleType = rule;
        model.DueDay = day;

        Assert.Equal(rejected, Rejects(model, nameof(model.DueDay)));
    }

    [Theory]
    [InlineData("2030-01-01", "2030-12-31", true)]
    [InlineData("2030-08-16", "2031-08-15", true)]
    [InlineData("2030-08-16", "2031-08-16", false)]
    public void Validator_TufeFlag_RequiresTermOverOneYear(string start, string end, bool rejected)
    {
        var model = Valid();
        model.StartDate = DateTime.Parse(start);
        model.EndDate = DateTime.Parse(end);
        model.IsTufeIncreaseEnabled = true;

        Assert.Equal(rejected, Rejects(model, nameof(model.IsTufeIncreaseEnabled)));
    }

    [Theory]
    [InlineData("-1", true)]
    [InlineData("10.123", true)]
    [InlineData("1000000000", true)]
    [InlineData("0", false)]
    [InlineData("1500.50", false)]
    public void Validator_PerformanceBond_Bounds(string amount, bool rejected)
    {
        var model = Valid();
        model.PerformanceBondAmount = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(rejected, Rejects(model, nameof(model.PerformanceBondAmount)));
    }

    [Fact]
    public void PerformanceBondValidator_RejectsNegative()
    {
        var result = new UpdateLeasePerformanceBondViewModelValidator()
            .Validate(new UpdateLeasePerformanceBondViewModel { PerformanceBondAmount = -5 });

        Assert.False(result.IsValid);
    }

    [Fact]
    public void FractionalBond_IsPreservedFromDraftToPostedFields()
    {
        var draft = new LeaseDraftViewModel { PerformanceBondAmount = 1200.50m };
        var posted = new LeaseDraftViewModel { PerformanceBondAmount = decimal.Parse("1200.50", System.Globalization.CultureInfo.InvariantCulture) };

        draft.ApplyPostedFields(posted);

        Assert.Equal(1200.50m, draft.PerformanceBondAmount);
        Assert.Equal("1200.5", draft.PerformanceBondAmount!.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void LeaseForm_RendersBondWithInvariantCulture()
    {
        var source = File.ReadAllText(Path.Combine(FindWebRoot(), "Views", "Lease", "_LeaseForm.cshtml"));

        Assert.DoesNotContain("asp-for=\"PerformanceBondAmount\"", source);
        Assert.Contains("PerformanceBondAmount?.ToString(\"0.##\", System.Globalization.CultureInfo.InvariantCulture)", source);
    }

    private static string FindWebRoot()
    {
        foreach (var startPath in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(startPath);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "KiraTakip.Web");
                if (Directory.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("src/KiraTakip.Web proje yolu bulunamadı.");
    }

    [Fact]
    public void DraftPostedFields_CarryBillingTermsAndBond()
    {
        var draft = new LeaseDraftViewModel();
        draft.ApplyPostedFields(new LeaseDraftViewModel
        {
            BillingPeriod = BillingPeriod.Yearly,
            IsTufeIncreaseEnabled = true,
            PerformanceBondAmount = 900m
        });

        Assert.Equal(BillingPeriod.Yearly, draft.BillingPeriod);
        Assert.True(draft.IsTufeIncreaseEnabled);
        Assert.Equal(900m, draft.PerformanceBondAmount);
    }
}
