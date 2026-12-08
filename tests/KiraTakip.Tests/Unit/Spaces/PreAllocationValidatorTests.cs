using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests.Unit.Spaces;

public class PreAllocationValidatorTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Create_RejectsMissingOrDefaultDates_OnCorrespondingField(bool start, bool missing)
    {
        var validDate = new DateTime(2027, 1, 15);
        DateTime? invalidDate = missing ? null : default(DateTime);
        var form = new CreatePreAllocationViewModel
        {
            SpaceId = 1,
            TenantId = 2,
            StartDate = start ? invalidDate : validDate,
            EndDate = start ? validDate : invalidDate,
            HoldUntil = validDate
        };

        var error = Assert.Single(new CreatePreAllocationViewModelValidator().Validate(form).Errors);

        Assert.Equal(start ? nameof(form.StartDate) : nameof(form.EndDate), error.Field);
    }
}
