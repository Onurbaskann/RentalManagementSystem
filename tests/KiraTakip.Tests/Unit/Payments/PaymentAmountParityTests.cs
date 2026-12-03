using KiraTakip.Domain.Payments;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;

namespace KiraTakip.Tests;

public class PaymentAmountParityTests
{
    private static readonly decimal[] Rejected = [0m, -1m, 0.009m, 0.001m, 0.019m, 1.001m];
    private static readonly decimal[] Accepted = [PaymentInputRules.AmountMin, 0.02m, 1m, 100.5m, 999.99m];

    private static bool RulesAccept(decimal amount)
        => PaymentInputRules.IsAmountAtLeastMin(amount) && PaymentInputRules.HasValidAmountDecimals(amount);

    private static bool AdminRejects(decimal amount)
    {
        var result = new CreatePaymentViewModelValidator().Validate(new CreatePaymentViewModel { Amount = amount });
        return result.Errors.Any(error => error.Field == nameof(CreatePaymentViewModel.Amount));
    }

    private static bool PortalRejects(decimal amount)
    {
        var result = new TenantChargePaymentFormViewModelValidator()
            .Validate(new TenantChargePaymentFormViewModel { Amount = amount });
        return result.Errors.Any(error => error.Field == nameof(TenantChargePaymentFormViewModel.Amount));
    }

    [Fact]
    public void Constants_AreConsistent()
    {
        Assert.Equal(0.01m, PaymentInputRules.AmountMin);
        Assert.Equal(2, PaymentInputRules.AmountDecimals);
        Assert.Equal(1m / (decimal)Math.Pow(10, PaymentInputRules.AmountDecimals), PaymentInputRules.AmountStep);
    }

    [Fact]
    public void Validators_RejectExactlyWhatRulesReject()
    {
        foreach (var amount in Rejected)
        {
            Assert.False(RulesAccept(amount), $"{amount} kural reddetmeli");
            Assert.True(AdminRejects(amount), $"{amount} yönetim formu reddetmeli");
            Assert.True(PortalRejects(amount), $"{amount} portal formu reddetmeli");
        }

        foreach (var amount in Accepted)
        {
            Assert.True(RulesAccept(amount), $"{amount} kural kabul etmeli");
            Assert.False(AdminRejects(amount), $"{amount} yönetim formu kabul etmeli");
            Assert.False(PortalRejects(amount), $"{amount} portal formu kabul etmeli");
        }
    }
}
