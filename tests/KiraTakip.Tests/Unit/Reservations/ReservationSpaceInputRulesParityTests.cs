using KiraTakip.Domain.Financial;
using KiraTakip.Domain.Pricing;
using KiraTakip.Domain.Reservations;
using KiraTakip.Domain.Spaces;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class ReservationSpaceInputRulesParityTests
{
    private static bool Rejects(IEnumerable<KiraTakip.Infrastructure.Validation.ValidationError>? errors, string field)
        => errors != null && errors.Any(error => error.Field == field);

    private static ReservationRateOverrideViewModel ValidRule() => new()
    {
        SpaceId = 1,
        ChargeTypeId = 1,
        FreeDurationMinutes = 0,
        BillingPeriodMinutes = 60,
        PeriodRate = 10m,
        KdvRate = 20m
    };

    private static bool RuleRejects(ReservationRateOverrideViewModel model, string field)
    {
        var result = new ReservationRateOverrideViewModelValidator().Validate(model);
        return !result.IsValid && Rejects(result.Errors, field);
    }

    [Fact]
    public void RateRule_Valid_Passes()
        => Assert.True(new ReservationRateOverrideViewModelValidator().Validate(ValidRule()).IsValid);

    [Fact]
    public void RateRule_FreeDuration_SameBoundariesAsRules()
    {
        var model = ValidRule();
        foreach (var minutes in new[] { -1, ReservationInputRules.RateFreeDurationMaxMinutes + 1 })
        {
            model.FreeDurationMinutes = minutes;
            Assert.True(RuleRejects(model, nameof(model.FreeDurationMinutes)));
            Assert.False(ReservationInputRules.IsValidFreeDuration(minutes));
        }
        foreach (var minutes in new[] { ReservationInputRules.RateFreeDurationMinMinutes, ReservationInputRules.RateFreeDurationMaxMinutes })
        {
            model.FreeDurationMinutes = minutes;
            Assert.False(RuleRejects(model, nameof(model.FreeDurationMinutes)));
            Assert.True(ReservationInputRules.IsValidFreeDuration(minutes));
        }
    }

    [Fact]
    public void RateRule_BillingPeriod_SameBoundariesAsRules()
    {
        var model = ValidRule();
        foreach (var minutes in new[] { 0, ReservationInputRules.RateBillingPeriodMaxMinutes + 1 })
        {
            model.BillingPeriodMinutes = minutes;
            Assert.True(RuleRejects(model, nameof(model.BillingPeriodMinutes)));
            Assert.False(ReservationInputRules.IsValidBillingPeriod(minutes));
        }
        foreach (var minutes in new[] { ReservationInputRules.RateBillingPeriodMinMinutes, ReservationInputRules.RateBillingPeriodMaxMinutes })
        {
            model.BillingPeriodMinutes = minutes;
            Assert.False(RuleRejects(model, nameof(model.BillingPeriodMinutes)));
            Assert.True(ReservationInputRules.IsValidBillingPeriod(minutes));
        }
    }

    [Fact]
    public void RateRule_Description_SameBoundaryAsRules()
    {
        var model = ValidRule();
        model.Description = new string('a', ReservationInputRules.RateRuleDescriptionMaxLength + 1);
        Assert.True(RuleRejects(model, nameof(model.Description)));
        model.Description = new string('a', ReservationInputRules.RateRuleDescriptionMaxLength);
        Assert.False(RuleRejects(model, nameof(model.Description)));
    }

    [Fact]
    public void RateYear_SameBoundariesAsRules()
    {
        var validator = new RateYearAddViewModelValidator();
        foreach (var year in new[] { RateScheduleInputRules.YearMin - 1, RateScheduleInputRules.YearMax + 1 })
        {
            Assert.False(validator.Validate(new RateYearAddViewModel { Year = year }).IsValid);
            Assert.False(RateScheduleInputRules.IsValidYear(year));
        }
        foreach (var year in new[] { RateScheduleInputRules.YearMin, RateScheduleInputRules.YearMax })
        {
            Assert.True(validator.Validate(new RateYearAddViewModel { Year = year }).IsValid);
            Assert.True(RateScheduleInputRules.IsValidYear(year));
        }
    }

    private static ReservationEditViewModel ValidEdit() => new()
    {
        Id = 1,
        SpaceId = 1,
        TenantId = 1,
        StartDate = new DateTime(2026, 10, 2, 10, 0, 0),
        EndDate = new DateTime(2026, 10, 2, 11, 0, 0),
        Title = "Toplantı",
        RowVersion = [1]
    };

    [Fact]
    public void ReservationEdit_OverrideReason_SameBoundaryAsRules()
    {
        var validator = new ReservationEditViewModelValidator();
        var model = ValidEdit();
        model.OverrideReason = new string('a', ReservationInputRules.OverrideReasonMaxLength + 1);
        var result = validator.Validate(model);
        Assert.False(result.IsValid);
        Assert.True(Rejects(result.Errors, nameof(model.OverrideReason)));
        Assert.False(ReservationInputRules.IsValidOverrideReason(model.OverrideReason));

        model.OverrideReason = new string('a', ReservationInputRules.OverrideReasonMaxLength);
        Assert.True(validator.Validate(model).IsValid);
        Assert.True(ReservationInputRules.IsValidOverrideReason(model.OverrideReason));
    }

    [Theory]
    [InlineData("kisi@test.com", true)]
    [InlineData("Ad <kisi@test.com>", false)]
    [InlineData("kisi", false)]
    [InlineData("", false)]
    public void AttendeeEmail_FormAndRulesAgree(string email, bool expected)
    {
        var model = ValidEdit();
        model.Attendees = [new ReservationAttendeeInputViewModel { DisplayName = "Kişi", EmailAddress = email }];
        var formValid = new ReservationEditViewModelValidator().Validate(model).IsValid;

        Assert.Equal(expected, ReservationInputRules.IsValidAttendeeEmail(email));
        Assert.Equal(expected, formValid);
    }

    [Fact]
    public void AttendeeEmail_LengthLimit_SameInFormAndRules()
    {
        var suffix = "@test.com";
        var atLimit = new string('a', ReservationInputRules.AttendeeEmailMaxLength - suffix.Length) + suffix;
        var overLimit = "a" + atLimit;
        var validator = new ReservationEditViewModelValidator();

        var model = ValidEdit();
        model.Attendees = [new ReservationAttendeeInputViewModel { DisplayName = "Kişi", EmailAddress = atLimit }];
        Assert.True(validator.Validate(model).IsValid);
        Assert.True(ReservationInputRules.IsValidAttendeeEmail(atLimit));

        model.Attendees = [new ReservationAttendeeInputViewModel { DisplayName = "Kişi", EmailAddress = overLimit }];
        Assert.False(validator.Validate(model).IsValid);
        Assert.False(ReservationInputRules.IsValidAttendeeEmail(overLimit));
    }

    [Fact]
    public void SpaceAddressRules_Boundaries()
    {
        Assert.True(SpaceAddressInputRules.IsValidCity(new string('a', SpaceAddressInputRules.CityMaxLength)));
        Assert.False(SpaceAddressInputRules.IsValidCity(new string('a', SpaceAddressInputRules.CityMaxLength + 1)));
        Assert.True(SpaceAddressInputRules.IsValidDistrict(new string('a', SpaceAddressInputRules.DistrictMaxLength)));
        Assert.False(SpaceAddressInputRules.IsValidDistrict(new string('a', SpaceAddressInputRules.DistrictMaxLength + 1)));
        Assert.True(SpaceAddressInputRules.IsValidNeighborhood(new string('a', SpaceAddressInputRules.NeighborhoodMaxLength)));
        Assert.False(SpaceAddressInputRules.IsValidNeighborhood(new string('a', SpaceAddressInputRules.NeighborhoodMaxLength + 1)));
        Assert.True(SpaceAddressInputRules.IsValidAddress(new string('a', SpaceAddressInputRules.AddressMaxLength)));
        Assert.False(SpaceAddressInputRules.IsValidAddress(new string('a', SpaceAddressInputRules.AddressMaxLength + 1)));
        Assert.True(SpaceAddressInputRules.IsValidCity(null));
    }

    [Fact]
    public void SpaceArea_FormStepIsSmallestPositiveValue()
    {
        Assert.False(SpaceChangePolicy.IsAreaPositive(0m));
        Assert.False(SpaceChangePolicy.IsAreaPositive(-0.01m));
        Assert.True(SpaceChangePolicy.IsAreaPositive(SpaceChangePolicy.AreaStep));
    }

    [Fact]
    public void RateRule_PeriodRateAndKdv_SameRulesAsService()
    {
        var model = ValidRule();
        foreach (var rate in new[] { -0.01m, 10.001m, ReservationInputRules.RatePeriodRateMax + 0.01m })
        {
            model.PeriodRate = rate;
            Assert.True(RuleRejects(model, nameof(model.PeriodRate)));
        }
        foreach (var rate in new[] { ReservationInputRules.RatePeriodRateMin, ReservationInputRules.RatePeriodRateStep, ReservationInputRules.RatePeriodRateMax })
        {
            model.PeriodRate = rate;
            Assert.False(RuleRejects(model, nameof(model.PeriodRate)));
        }
        model.PeriodRate = 10m;
        foreach (var rate in new[] { -0.01m, VatPolicy.RateMax + 0.01m, 20.001m })
        {
            model.KdvRate = rate;
            Assert.True(RuleRejects(model, nameof(model.KdvRate)));
            Assert.False(VatPolicy.IsValidRate(rate));
        }
        foreach (var rate in new[] { VatPolicy.RateMin, VatPolicy.RateStep, 20.5m, VatPolicy.RateMax })
        {
            model.KdvRate = rate;
            Assert.False(RuleRejects(model, nameof(model.KdvRate)));
            Assert.True(VatPolicy.IsValidRate(rate));
        }
    }

    [Fact]
    public void SpaceArea_MaxFitsDecimal18_2()
    {
        Assert.True(SpaceChangePolicy.IsAreaAtMostMax(SpaceChangePolicy.AreaMax));
        Assert.False(SpaceChangePolicy.IsAreaAtMostMax(SpaceChangePolicy.AreaMax + SpaceChangePolicy.AreaStep));
    }
}
