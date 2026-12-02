using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class LeaseRateDecisionFormTests
{
    private static ApproveLeaseViewModel Model(params LeaseRateDecisionFormModel[] decisions) => new()
    {
        LeaseId = 1,
        RowVersion = [1],
        RateDecisions = decisions.ToList()
    };

    [Fact]
    public void Validator_ShouldAcceptNotChargedWithoutValues()
    {
        var result = new ApproveLeaseViewModelValidator().Validate(
            Model(new LeaseRateDecisionFormModel { LeaseAreaId = 1, ChargeTypeId = 2, NotCharged = true }));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validator_ShouldRejectIncompleteOrOutOfRangePrice()
    {
        var result = new ApproveLeaseViewModelValidator().Validate(Model(
            new LeaseRateDecisionFormModel { LeaseAreaId = 1, ChargeTypeId = 2 },
            new LeaseRateDecisionFormModel
            {
                LeaseAreaId = 1, ChargeTypeId = 3, CalculationMethod = CalculationMethod.Fixed,
                UnitValue = -1, KdvRate = 101
            }));

        Assert.Equal(5, result.Errors.Count);
    }

    [Fact]
    public void Validator_ShouldAcceptValidPrice()
    {
        var result = new ApproveLeaseViewModelValidator().Validate(Model(new LeaseRateDecisionFormModel
        {
            LeaseAreaId = 1, ChargeTypeId = 2, CalculationMethod = CalculationMethod.M2, UnitValue = 400, KdvRate = 20
        }));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Mapper_ShouldDropPriceValuesWhenNotChargedAndGroupByLease()
    {
        var forms = new[]
        {
            new LeaseRateDecisionFormModel
            {
                LeaseId = 10, LeaseAreaId = 1, ChargeTypeId = 2, NotCharged = true,
                CalculationMethod = CalculationMethod.Fixed, UnitValue = 5, KdvRate = 1
            },
            new LeaseRateDecisionFormModel
            {
                LeaseId = 11, LeaseAreaId = 2, ChargeTypeId = 2, CalculationMethod = CalculationMethod.Fixed,
                UnitValue = 300, KdvRate = 20
            }
        };

        var byLease = LeaseRateDecisionMapper.ToDecisionsByLease(forms);

        Assert.Equal(2, byLease.Count);
        var notCharged = Assert.Single(byLease[10]);
        Assert.True(notCharged.NotCharged);
        Assert.Null(notCharged.UnitValue);
        Assert.Equal(300m, Assert.Single(byLease[11]).UnitValue);
    }
}
