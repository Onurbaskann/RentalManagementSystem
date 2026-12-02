using KiraTakip.Models.Enums;

namespace KiraTakip.Domain.Charges;

public enum ChargeRegenerationClass
{
    Protected = 1,
    TrackedCancel = 2,
    Delete = 3
}

public sealed record RegenerationCandidate(
    int ChargeId,
    string ChargeNo,
    DateTime PeriodStart,
    ChargeStatus Status,
    decimal TotalAmount,
    int? ReplacesChargeId,
    bool HasAllocation,
    IReadOnlyCollection<OnlinePaymentTransactionStatus> CardStatuses,
    IReadOnlyCollection<int> LineItemIds);

public sealed record ClassifiedRegenerationCandidate(
    RegenerationCandidate Candidate,
    ChargeRegenerationClass Class);

public static class ChargeRegenerationPolicy
{
    public static ChargeRegenerationClass Classify(RegenerationCandidate candidate)
    {
        if (candidate.Status == ChargeStatus.Paid
            || candidate.HasAllocation
            || candidate.CardStatuses.Any(status => !IsFinishedWithoutPayment(status)))
        {
            return ChargeRegenerationClass.Protected;
        }

        return candidate.CardStatuses.Count > 0 || candidate.ReplacesChargeId != null
            ? ChargeRegenerationClass.TrackedCancel
            : ChargeRegenerationClass.Delete;
    }

    public static IReadOnlyList<ClassifiedRegenerationCandidate> ClassifyAll(
        IEnumerable<RegenerationCandidate> candidates)
        => candidates
            .OrderBy(candidate => candidate.PeriodStart)
            .ThenBy(candidate => candidate.ChargeId)
            .Select(candidate => new ClassifiedRegenerationCandidate(candidate, Classify(candidate)))
            .ToList();

    public static string ProtectedSignature(IEnumerable<ClassifiedRegenerationCandidate> classified)
        => string.Join(
            ",",
            classified
                .Where(item => item.Class == ChargeRegenerationClass.Protected)
                .Select(item => item.Candidate.ChargeId)
                .OrderBy(id => id));

    private static bool IsFinishedWithoutPayment(OnlinePaymentTransactionStatus status)
        => status is OnlinePaymentTransactionStatus.Failed or OnlinePaymentTransactionStatus.Cancelled;
}
