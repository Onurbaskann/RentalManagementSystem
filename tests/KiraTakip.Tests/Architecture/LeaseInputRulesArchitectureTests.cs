using KiraTakip.Data;
using KiraTakip.Domain.Leases;
using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

public class LeaseInputRulesArchitectureTests
{
    private static ApplicationDbContext ModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelOnly;Trusted_Connection=True")
            .Options;
        return new ApplicationDbContext(
            options,
            new DummyHttpContextAccessor(),
            new DummyCurrentUserContext(),
            TestBusinessClock.Create());
    }

    [Fact]
    public void LeaseActivityLogDescription_UsesInputRulesLength()
    {
        using var context = ModelOnlyContext();
        var log = context.Model.FindEntityType(typeof(LeaseActivityLog))!;

        Assert.Equal(
            LeaseInputRules.ActivityDescriptionMaxLength,
            log.FindProperty(nameof(LeaseActivityLog.Description))!.GetMaxLength());
    }

    [Fact]
    public void LeaseActivityLogInflationRate_FitsInputRulesRange()
    {
        using var context = ModelOnlyContext();
        var rate = context.Model.FindEntityType(typeof(LeaseActivityLog))!
            .FindProperty(nameof(LeaseActivityLog.InflationRate))!;

        Assert.Equal(2, rate.GetScale());
        var integerDigits = rate.GetPrecision()!.Value - rate.GetScale()!.Value;
        Assert.Equal((decimal)Math.Pow(10, integerDigits) - 0.01m, LeaseInputRules.InflationRateMax);
    }

    [Fact]
    public void LeaseActivityLogRentAmounts_FitMaxRentAfterMaxInflation()
    {
        using var context = ModelOnlyContext();
        var log = context.Model.FindEntityType(typeof(LeaseActivityLog))!;
        var maxAfterInflation = LeaseInputRules.RentAmountMax * (1 + LeaseInputRules.InflationRateMax / 100m);

        foreach (var name in new[] { nameof(LeaseActivityLog.OldRentAmount), nameof(LeaseActivityLog.NewRentAmount) })
        {
            var property = log.FindProperty(name)!;
            var integerDigits = property.GetPrecision()!.Value - property.GetScale()!.Value;
            Assert.True(maxAfterInflation < (decimal)Math.Pow(10, integerDigits), name);
        }
    }

    [Fact]
    public void TerminationReason_FitsActivityDescriptionFallbackAndColumn()
    {
        using var context = ModelOnlyContext();
        var reason = context.Model.FindEntityType(typeof(Lease))!
            .FindProperty(nameof(Lease.TerminationReason))!;

        Assert.True(LeaseInputRules.TerminationReasonMaxLength <= LeaseInputRules.ActivityDescriptionMaxLength);
        Assert.True(reason.GetMaxLength() is null
            || reason.GetMaxLength() >= LeaseInputRules.TerminationReasonMaxLength);
    }

    [Fact]
    public void LeaseReviewHistoryExplanation_UsesInputRulesLength()
    {
        using var context = ModelOnlyContext();
        var history = context.Model.FindEntityType(typeof(LeaseReviewHistory))!;

        Assert.Equal(
            LeaseInputRules.ExplanationMaxLength,
            history.FindProperty(nameof(LeaseReviewHistory.Explanation))!.GetMaxLength());
    }
}
