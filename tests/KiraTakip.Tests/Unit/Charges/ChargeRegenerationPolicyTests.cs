using KiraTakip.Domain.Charges;
using KiraTakip.Models.Enums;

namespace KiraTakip.Tests;

public class ChargeRegenerationPolicyTests
{
    private static readonly DateTime Feb = new(2026, 2, 1);

    private static RegenerationCandidate Candidate(
        int id = 1,
        ChargeStatus status = ChargeStatus.Pending,
        int? replaces = null,
        bool allocation = false,
        OnlinePaymentTransactionStatus[]? cards = null)
        => new(id, $"T{id}", Feb, status, 1000m, replaces, allocation, cards ?? [], [id * 10]);

    [Theory]
    [InlineData(false, null, false, ChargeRegenerationClass.Delete)]
    [InlineData(false, 7, false, ChargeRegenerationClass.TrackedCancel)]
    [InlineData(true, null, false, ChargeRegenerationClass.Protected)]
    [InlineData(true, 7, false, ChargeRegenerationClass.Protected)]
    public void Classify_ByAllocationAndChain(
        bool allocation, int? replaces, bool paid, ChargeRegenerationClass expected)
    {
        var status = paid ? ChargeStatus.Paid : ChargeStatus.Pending;

        Assert.Equal(expected, ChargeRegenerationPolicy.Classify(Candidate(
            status: status, replaces: replaces, allocation: allocation)));
    }

    [Theory]
    [InlineData(OnlinePaymentTransactionStatus.Pending, ChargeRegenerationClass.Protected)]
    [InlineData(OnlinePaymentTransactionStatus.Unknown, ChargeRegenerationClass.Protected)]
    [InlineData(OnlinePaymentTransactionStatus.Approved, ChargeRegenerationClass.Protected)]
    [InlineData(OnlinePaymentTransactionStatus.Failed, ChargeRegenerationClass.TrackedCancel)]
    [InlineData(OnlinePaymentTransactionStatus.Cancelled, ChargeRegenerationClass.TrackedCancel)]
    public void Classify_ByCardStatus(OnlinePaymentTransactionStatus card, ChargeRegenerationClass expected)
        => Assert.Equal(expected, ChargeRegenerationPolicy.Classify(Candidate(cards: [card])));

    [Fact]
    public void Classify_FailedAndPendingCards_ShouldProtect()
        => Assert.Equal(
            ChargeRegenerationClass.Protected,
            ChargeRegenerationPolicy.Classify(Candidate(
                cards: [OnlinePaymentTransactionStatus.Failed, OnlinePaymentTransactionStatus.Pending])));

    [Fact]
    public void Classify_PaidStatusWithoutAllocation_ShouldProtect()
        => Assert.Equal(
            ChargeRegenerationClass.Protected,
            ChargeRegenerationPolicy.Classify(Candidate(status: ChargeStatus.Paid)));

    [Fact]
    public void ProtectedSignature_ShouldListOnlyProtectedIdsSorted_AndChangeWhenSetChanges()
    {
        var before = ChargeRegenerationPolicy.ClassifyAll(
        [
            Candidate(id: 9, allocation: true),
            Candidate(id: 3, cards: [OnlinePaymentTransactionStatus.Pending]),
            Candidate(id: 5)
        ]);
        var after = ChargeRegenerationPolicy.ClassifyAll(
        [
            Candidate(id: 9, allocation: true),
            Candidate(id: 3, cards: [OnlinePaymentTransactionStatus.Failed]),
            Candidate(id: 5, allocation: true)
        ]);

        Assert.Equal("3,9", ChargeRegenerationPolicy.ProtectedSignature(before));
        Assert.Equal("5,9", ChargeRegenerationPolicy.ProtectedSignature(after));
        Assert.Equal(string.Empty, ChargeRegenerationPolicy.ProtectedSignature([]));
    }
}
