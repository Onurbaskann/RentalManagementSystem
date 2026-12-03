using KiraTakip.Domain.Charges;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class ManualChargeValidatorParityTests
{
    private static CreateManualChargeViewModel Valid() => new()
    {
        TenantId = 1,
        SpaceId = 1,
        ChargeTypeId = 1,
        Description = "Anahtar bedeli",
        Amount = 100m,
        VatRate = 20m,
        DueDate = new DateTime(2026, 9, 1)
    };

    private static bool Rejects(CreateManualChargeViewModel model, string field)
    {
        var result = new CreateManualChargeViewModelValidator().Validate(model);
        return !result.IsValid && result.Errors.Any(error => error.Field == field);
    }

    [Fact]
    public void Valid_Passes() => Assert.True(new CreateManualChargeViewModelValidator().Validate(Valid()).IsValid);

    [Fact]
    public void Amount_RejectsSameBoundariesAsRules()
    {
        var model = Valid();
        foreach (var amount in new[] { 0m, 0.009m, -1m, 1.001m, ManualChargeInputRules.AmountMax + 0.01m })
        {
            model.Amount = amount;
            Assert.True(Rejects(model, nameof(model.Amount)), $"{amount} reddedilmeli");
        }

        foreach (var amount in new[] { ManualChargeInputRules.AmountMin, ManualChargeInputRules.AmountMax })
        {
            model.Amount = amount;
            Assert.False(Rejects(model, nameof(model.Amount)), $"{amount} geçmeli");
        }
    }

    [Fact]
    public void VatRate_RejectsAbove100AndAcceptsBoundary()
    {
        var model = Valid();
        model.VatRate = 100m;
        Assert.False(Rejects(model, nameof(model.VatRate)));
        model.VatRate = 100.01m;
        Assert.True(Rejects(model, nameof(model.VatRate)));
    }

    [Fact]
    public void DescriptionAndNote_RejectJustOverLimit()
    {
        var model = Valid();
        model.Description = new string('a', ManualChargeInputRules.DescriptionMaxLength);
        Assert.False(Rejects(model, nameof(model.Description)));
        model.Description = new string('a', ManualChargeInputRules.DescriptionMaxLength + 1);
        Assert.True(Rejects(model, nameof(model.Description)));
        model.Description = "";
        Assert.True(Rejects(model, nameof(model.Description)));

        model = Valid();
        model.Note = new string('a', ManualChargeInputRules.NoteMaxLength + 1);
        Assert.True(Rejects(model, nameof(model.Note)));
    }

    [Fact]
    public void DueDate_RejectsDefault()
    {
        var model = Valid();
        model.DueDate = default;
        Assert.True(Rejects(model, nameof(model.DueDate)));
    }

    [Fact]
    public void CancelReason_RejectsEmptyAndOverMax()
    {
        var validator = new CancelManualChargeViewModelValidator();
        Assert.False(validator.Validate(new CancelManualChargeViewModel { Reason = "" }).IsValid);
        Assert.True(validator.Validate(new CancelManualChargeViewModel { Reason = new string('r', ManualChargeInputRules.CancellationNoteMaxLength) }).IsValid);
        Assert.False(validator.Validate(new CancelManualChargeViewModel { Reason = new string('r', ManualChargeInputRules.CancellationNoteMaxLength + 1) }).IsValid);
    }
}
