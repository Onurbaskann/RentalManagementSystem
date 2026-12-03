using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

public class InputRulesArchitectureTests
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
    public void ManualChargeColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();

        var lineItem = context.Model.FindEntityType(typeof(ChargeLineItem))!;
        Assert.Equal(
            ManualChargeInputRules.DescriptionMaxLength,
            lineItem.FindProperty(nameof(ChargeLineItem.Description))!.GetMaxLength());

        var charge = context.Model.FindEntityType(typeof(Charge))!;
        Assert.Equal(
            ManualChargeInputRules.CancellationNoteMaxLength,
            charge.FindProperty(nameof(Charge.CancellationNote))!.GetMaxLength());
        Assert.Equal(
            ManualChargeInputRules.NoteMaxLength,
            charge.FindProperty(nameof(Charge.CancellationNote))!.GetMaxLength());
    }

    [Fact]
    public void ManualChargeAmountColumns_FitAmountMaxWithVat()
    {
        using var context = ModelOnlyContext();
        var lineItem = context.Model.FindEntityType(typeof(ChargeLineItem))!;
        var amount = lineItem.FindProperty(nameof(ChargeLineItem.Amount))!;

        Assert.Equal(ManualChargeInputRules.AmountDecimals, amount.GetScale());
        var integerDigits = amount.GetPrecision()!.Value - amount.GetScale()!.Value;
        var maxWithVat = ManualChargeInputRules.AmountMax * 2m;
        Assert.True(maxWithVat < (decimal)Math.Pow(10, integerDigits));
    }
}
