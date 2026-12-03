using KiraTakip.Domain.Banking;
using KiraTakip.Domain.Documents;
using KiraTakip.Domain.Payments;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests.Unit.Payments;

public class PaymentInputRulesTests
{
    [Fact]
    public void PaymentDate_DefaultRejected_OtherAccepted()
    {
        Assert.False(PaymentInputRules.IsPaymentDateProvided(default));
        Assert.True(PaymentInputRules.IsPaymentDateProvided(new DateTime(2026, 1, 1)));
    }

    [Fact]
    public void Channel_OnlyDefinedValuesAccepted()
    {
        foreach (var channel in Enum.GetValues<PaymentChannel>())
            Assert.True(PaymentInputRules.IsValidChannel(channel));
        Assert.False(PaymentInputRules.IsValidChannel((PaymentChannel)999));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void LineItem_MustBePositive(int? id, bool expected)
        => Assert.Equal(expected, PaymentInputRules.IsLineItemSelected(id));

    [Fact]
    public void RejectionReason_RequiredAndBoundedAt500()
    {
        Assert.False(PaymentInputRules.IsValidRejectionReason(null));
        Assert.False(PaymentInputRules.IsValidRejectionReason("  "));
        Assert.True(PaymentInputRules.IsValidRejectionReason(new string('a', 500)));
        Assert.False(PaymentInputRules.IsValidRejectionReason(new string('a', 501)));
    }

    [Fact]
    public void PosReferenceNo_OptionalAndBoundedAt100()
    {
        Assert.True(PaymentInputRules.IsValidPosReferenceNo(null));
        Assert.True(PaymentInputRules.IsValidPosReferenceNo(new string('a', 100)));
        Assert.False(PaymentInputRules.IsValidPosReferenceNo(new string('a', 101)));
    }
}

public class DocumentInputRulesTests
{
    [Fact]
    public void Content_NullOrEmptyRejected()
    {
        Assert.False(DocumentInputRules.IsContentProvided(null));
        Assert.False(DocumentInputRules.IsContentProvided([]));
        Assert.True(DocumentInputRules.IsContentProvided([1]));
    }

    [Fact]
    public void FileName_MeasuredOnStoredNameAndBoundedAt255()
    {
        Assert.True(DocumentInputRules.IsValidFileName(new string('a', 251) + ".pdf"));
        Assert.False(DocumentInputRules.IsValidFileName(new string('a', 252) + ".pdf"));
        Assert.True(DocumentInputRules.IsValidFileName("klasor/" + new string('a', 251) + ".pdf"));
        Assert.Equal("a.pdf", DocumentInputRules.StoredFileName("x/y/a.pdf"));
    }

    [Fact]
    public void MimeTypeAndDescription_BoundedAt100And500()
    {
        Assert.True(DocumentInputRules.IsValidMimeType(new string('a', 100)));
        Assert.False(DocumentInputRules.IsValidMimeType(new string('a', 101)));
        Assert.True(DocumentInputRules.IsValidDescription(null));
        Assert.True(DocumentInputRules.IsValidDescription(new string('a', 500)));
        Assert.False(DocumentInputRules.IsValidDescription(new string('a', 501)));
    }
}

public class BankTransactionInputRulesTests
{
    [Fact]
    public void Cells_BoundedAt500_50_200()
    {
        Assert.True(BankTransactionInputRules.IsValidDescription(new string('a', 500)));
        Assert.False(BankTransactionInputRules.IsValidDescription(new string('a', 501)));
        Assert.True(BankTransactionInputRules.IsValidSenderIban(new string('a', 50)));
        Assert.False(BankTransactionInputRules.IsValidSenderIban(new string('a', 51)));
        Assert.True(BankTransactionInputRules.IsValidSenderInfo(new string('a', 200)));
        Assert.False(BankTransactionInputRules.IsValidSenderInfo(new string('a', 201)));
        Assert.True(BankTransactionInputRules.IsValidSenderIban(null));
    }
}
