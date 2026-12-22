using System.Reflection;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;

namespace KiraTakip.Tests;

public class LeaseInputRulesWebTests
{
    private static (bool Mapped, string Field) Map(BusinessException exception)
    {
        var method = typeof(LeaseController).GetMethod(
            "TryGetFormError", BindingFlags.NonPublic | BindingFlags.Static)!;
        object?[] args = [exception, null];
        var mapped = (bool)method.Invoke(null, args)!;
        return (mapped, (string)args[1]!);
    }

    [Theory]
    [InlineData("PaymentGraceDays", "Lease.InvalidPaymentGraceDays")]
    [InlineData("LeaseLineItems", "Lease.DuplicateChargeType")]
    [InlineData("TerminationDescription", "LeaseActivityLog.DescriptionTooLong")]
    public void ServiceFieldError_IsShownUnderSameFormField(string field, string code)
    {
        var (mapped, resolved) = Map(new BusinessValidationException(field, "mesaj", code));

        Assert.True(mapped);
        Assert.Equal(field, resolved);
    }

    [Fact]
    public void NonFieldServiceError_IsNotMappedToForm()
        => Assert.False(Map(new BusinessException("mesaj", ErrorType.Conflict, "Lease.NotActive")).Mapped);

    [Theory]
    [InlineData(typeof(CreateLeaseViewModel), "PaymentGraceDays")]
    [InlineData(typeof(CreateLeaseViewModel), "LeaseLineItems")]
    [InlineData(typeof(LeaseDraftViewModel), "PaymentGraceDays")]
    [InlineData(typeof(LeaseDraftViewModel), "LeaseLineItems")]
    [InlineData(typeof(LeaseGroupFormViewModel), "PaymentGraceDays")]
    [InlineData(typeof(LeaseGroupRestructureViewModel), "PaymentGraceDays")]
    [InlineData(typeof(LeaseGroupRestructureViewModel), "TerminationReason")]
    [InlineData(typeof(LeaseGroupRestructureViewModel), "TerminationDescription")]
    [InlineData(typeof(ExtendLeaseViewModel), "InflationRate")]
    [InlineData(typeof(ExtendLeaseViewModel), "Description")]
    [InlineData(typeof(ExtendLeaseGroupViewModel), "InflationRate")]
    [InlineData(typeof(ExtendLeaseGroupViewModel), "Description")]
    [InlineData(typeof(TerminateLeaseViewModel), "TerminationReason")]
    [InlineData(typeof(TerminateLeaseViewModel), "Description")]
    [InlineData(typeof(TerminateLeaseGroupViewModel), "TerminationReason")]
    [InlineData(typeof(TerminateLeaseGroupViewModel), "Description")]
    [InlineData(typeof(UpdateLeaseDueDateViewModel), "PaymentGraceDays")]
    [InlineData(typeof(UpdateLeaseDueDateViewModel), "Description")]
    [InlineData(typeof(RegenerateLeaseViewModel), "StartDate")]
    [InlineData(typeof(CalculateRentIncreaseViewModel), "CurrentAmount")]
    [InlineData(typeof(CalculateRentIncreaseViewModel), "InflationRate")]
    [InlineData(typeof(CalculateRentIncreaseViewModel), "VatRate")]
    public void ServiceFieldNames_ExistOnFormViewModel(Type viewModel, string field)
        => Assert.NotNull(viewModel.GetProperty(field));
}
