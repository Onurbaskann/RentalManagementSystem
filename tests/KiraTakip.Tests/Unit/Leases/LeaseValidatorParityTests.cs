using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Validation;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class LeaseValidatorParityTests
{
    [Fact]
    public void LeaseGroup_RejectsDefaultStartDate_WithValidEndDate()
    {
        var group = new LeaseGroupFormViewModel
        {
            SpaceId = 1,
            StartDate = default,
            EndDate = new DateTime(2027, 2, 15),
            PaymentGraceDays = 9,
            Members = [new() { TenantId = 1, Area = 30 }, new() { TenantId = 2, Area = 30 }]
        };

        var error = Assert.Single(new LeaseGroupFormViewModelValidator().Validate(group).Errors);

        Assert.Equal(nameof(group.StartDate), error.Field);
    }

    private static readonly decimal[] Rates =
    [
        -0.01m, 0m, 25m, LeaseInputRules.InflationRateMax, LeaseInputRules.InflationRateMax + 0.01m
    ];

    private static bool Rejects<T>(IValidator<T> validator, T model, string field)
    {
        var result = validator.Validate(model);
        return !result.IsValid && result.Errors.Any(error => error.Field == field);
    }

    private static ExtendLeaseViewModel Extend() => new() { LeaseId = 1, NewEndDate = new DateTime(2028, 1, 1) };

    private static ExtendLeaseGroupViewModel ExtendGroup() => new()
    {
        GroupId = 1, RowVersion = [1], NewEndDate = new DateTime(2028, 1, 1)
    };

    [Fact]
    public void ExtendLease_InflationRate_MatchesRules()
    {
        foreach (var rate in Rates)
        {
            var model = Extend();
            model.ApplyInflation = true;
            model.InflationRate = rate;
            Assert.Equal(!LeaseInputRules.IsValidInflationRate(rate),
                Rejects(new ExtendLeaseViewModelValidator(), model, nameof(model.InflationRate)));
        }
    }

    [Fact]
    public void ExtendLease_InflationRateIgnoredWhenNotApplied()
    {
        var model = Extend();
        model.ApplyInflation = false;
        model.InflationRate = -5m;
        Assert.False(Rejects(new ExtendLeaseViewModelValidator(), model, nameof(model.InflationRate)));
    }

    [Fact]
    public void ExtendGroup_InflationRate_MatchesSameRulesAsLease()
    {
        foreach (var rate in Rates)
        {
            var model = ExtendGroup();
            model.ApplyInflation = true;
            model.InflationRate = rate;
            Assert.Equal(!LeaseInputRules.IsValidInflationRate(rate),
                Rejects(new ExtendLeaseGroupViewModelValidator(), model, nameof(model.InflationRate)));
        }
    }

    [Fact]
    public void ExtendLeaseAndGroup_Description_RejectJustOverLimit()
    {
        var lease = Extend();
        var group = ExtendGroup();
        lease.Description = group.Description = new string('a', LeaseInputRules.ActivityDescriptionMaxLength);
        Assert.False(Rejects(new ExtendLeaseViewModelValidator(), lease, nameof(lease.Description)));
        Assert.False(Rejects(new ExtendLeaseGroupViewModelValidator(), group, nameof(group.Description)));
        lease.Description = group.Description = new string('a', LeaseInputRules.ActivityDescriptionMaxLength + 1);
        Assert.True(Rejects(new ExtendLeaseViewModelValidator(), lease, nameof(lease.Description)));
        Assert.True(Rejects(new ExtendLeaseGroupViewModelValidator(), group, nameof(group.Description)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("  ", false)]
    [InlineData("Kiracı talebi", true)]
    public void TerminateLeaseAndGroup_ReasonRequired(string? reason, bool valid)
    {
        var lease = new TerminateLeaseViewModel { TerminationReason = reason! };
        var group = new TerminateLeaseGroupViewModel
        {
            GroupId = 1, RowVersion = [1], TerminationDate = new DateTime(2026, 6, 1), TerminationReason = reason!
        };
        var restructure = new LeaseGroupRestructureViewModel
        {
            GroupId = 1, RowVersion = [1], TerminationDate = new DateTime(2026, 6, 1), TerminationReason = reason!,
            StartDate = new DateTime(2026, 6, 2), EndDate = new DateTime(2027, 6, 2),
            PaymentGraceDays = 4
        };
        Assert.Equal(!valid, Rejects(new TerminateLeaseViewModelValidator(), lease, nameof(lease.TerminationReason)));
        Assert.Equal(!valid, Rejects(new TerminateLeaseGroupViewModelValidator(), group, nameof(group.TerminationReason)));
        Assert.Equal(!valid, Rejects(new LeaseGroupRestructureViewModelValidator(), restructure, nameof(restructure.TerminationReason)));
    }

    [Fact]
    public void TerminateLeaseAndGroup_ReasonAndDescriptionLimits()
    {
        var lease = new TerminateLeaseViewModel { TerminationReason = new string('a', LeaseInputRules.TerminationReasonMaxLength) };
        Assert.False(Rejects(new TerminateLeaseViewModelValidator(), lease, nameof(lease.TerminationReason)));
        lease.TerminationReason += "a";
        Assert.True(Rejects(new TerminateLeaseViewModelValidator(), lease, nameof(lease.TerminationReason)));

        lease.TerminationReason = "x";
        lease.Description = new string('a', LeaseInputRules.ActivityDescriptionMaxLength + 1);
        Assert.True(Rejects(new TerminateLeaseViewModelValidator(), lease, nameof(lease.Description)));

        var restructure = new LeaseGroupRestructureViewModel
        {
            GroupId = 1, RowVersion = [1], TerminationDate = new DateTime(2026, 6, 1), TerminationReason = "x",
            TerminationDescription = new string('a', LeaseInputRules.ActivityDescriptionMaxLength + 1),
            StartDate = new DateTime(2026, 6, 2), EndDate = new DateTime(2027, 6, 2),
            PaymentGraceDays = 4
        };
        Assert.True(Rejects(new LeaseGroupRestructureViewModelValidator(), restructure, nameof(restructure.TerminationDescription)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(31)]
    public void PaymentGraceDays_MatchesRulesInEveryForm(int days)
    {
        var expectedReject = !LeaseInputRules.IsValidPaymentGraceDays(days);

        var update = new UpdateLeaseDueDateViewModel { PaymentGraceDays = days };
        Assert.Equal(expectedReject, Rejects(new UpdateLeaseDueDateViewModelValidator(), update, nameof(update.PaymentGraceDays)));

        var draft = new LeaseDraftViewModel { LeaseId = 1, RowVersion = [1], PaymentGraceDays = days };
        Assert.Equal(expectedReject, Rejects(new LeaseDraftViewModelValidator(), draft, nameof(draft.PaymentGraceDays)));

        var create = new CreateLeaseViewModel { PaymentGraceDays = days };
        Assert.Equal(expectedReject, Rejects(new CreateLeaseViewModelValidator(), create, nameof(create.PaymentGraceDays)));

        var group = new LeaseGroupFormViewModel { PaymentGraceDays = days };
        Assert.Equal(expectedReject, Rejects(new LeaseGroupFormViewModelValidator(), group, nameof(group.PaymentGraceDays)));

        var restructure = new LeaseGroupRestructureViewModel { PaymentGraceDays = days };
        Assert.Equal(expectedReject, Rejects(new LeaseGroupRestructureViewModelValidator(), restructure, nameof(restructure.PaymentGraceDays)));
    }

    [Fact]
    public void UpdateDueDate_DescriptionLimit()
    {
        var model = new UpdateLeaseDueDateViewModel
        {
            PaymentGraceDays = 4,
            Description = new string('a', LeaseInputRules.ActivityDescriptionMaxLength + 1)
        };
        Assert.True(Rejects(new UpdateLeaseDueDateViewModelValidator(), model, nameof(model.Description)));
        model.Description = new string('a', LeaseInputRules.ActivityDescriptionMaxLength);
        Assert.False(Rejects(new UpdateLeaseDueDateViewModelValidator(), model, nameof(model.Description)));
    }

    [Fact]
    public void Regenerate_StartDateDefaultRejected()
    {
        var model = new RegenerateLeaseViewModel();
        Assert.True(Rejects(new RegenerateLeaseViewModelValidator(), model, nameof(model.StartDate)));
        model.StartDate = new DateTime(2026, 2, 1);
        Assert.False(Rejects(new RegenerateLeaseViewModelValidator(), model, nameof(model.StartDate)));
    }

    [Fact]
    public void CalculateRentIncrease_MatchesRules()
    {
        foreach (var amount in new[] { -0.01m, 0m, LeaseInputRules.RentAmountMax, LeaseInputRules.RentAmountMax + 0.01m })
        {
            var model = new CalculateRentIncreaseViewModel { CurrentAmount = amount };
            Assert.Equal(!(LeaseInputRules.IsRentAmountNotNegative(amount) && LeaseInputRules.IsRentAmountAtMostMax(amount)),
                Rejects(new CalculateRentIncreaseViewModelValidator(), model, nameof(model.CurrentAmount)));
        }

        foreach (var rate in Rates)
        {
            var model = new CalculateRentIncreaseViewModel { CurrentAmount = 100m, InflationRate = rate };
            Assert.Equal(!LeaseInputRules.IsValidInflationRate(rate),
                Rejects(new CalculateRentIncreaseViewModelValidator(), model, nameof(model.InflationRate)));
        }

        foreach (var vat in new[] { -1m, 0m, 100m, 100.01m })
        {
            var model = new CalculateRentIncreaseViewModel { CurrentAmount = 100m, ApplyVat = true, VatRate = vat };
            Assert.Equal(!LeaseInputRules.IsValidVatRate(vat),
                Rejects(new CalculateRentIncreaseViewModelValidator(), model, nameof(model.VatRate)));
        }
    }
}
