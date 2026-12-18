using System.Globalization;

namespace KiraTakip.ExcelAktarim.Desis;

public sealed record SystemChargeSnapshot(
    DateTime PeriodStart, DateTime PeriodEnd, decimal Net, decimal Vat, decimal Total, bool IsProrated);

public enum DesisDifferenceKind
{
    Tolerated,
    ProratedExpected,
    Blocking
}

public sealed record DesisPeriodDifference(
    DateTime PeriodStart,
    decimal? NetDifference,
    decimal? VatDifference,
    decimal? TotalDifference,
    DesisDifferenceKind Kind,
    string Note);

public sealed record DesisPaymentOverrun(DateTime PeriodStart, decimal PaidAmount, decimal SystemTotal);

public sealed class DesisComparisonResult
{
    public required int ContractId { get; init; }
    public bool IsBlocking => Differences.Any(d => d.Kind == DesisDifferenceKind.Blocking);
    public List<DesisPeriodDifference> Differences { get; } = [];
    public List<DesisPaymentOverrun> PaymentOverruns { get; } = [];
    public List<DesisReportLine> Report { get; } = [];
}

public static class DesisComparator
{
    public static DesisComparisonResult Compare(
        int contractId,
        IReadOnlyList<DesisChargeRow> desisCharges,
        IReadOnlyList<SystemChargeSnapshot> systemCharges,
        int pointCount)
    {
        var result = new DesisComparisonResult { ContractId = contractId };
        var subject = $"Sözleşme {contractId.ToString(CultureInfo.InvariantCulture)}";
        var tolerance = DesisTufeChain.ToleranceUnit * Math.Max(pointCount, 1);

        var systemByStart = new Dictionary<DateTime, SystemChargeSnapshot>();
        foreach (var s in systemCharges)
        {
            if (!systemByStart.TryAdd(s.PeriodStart.Date, s))
            {
                AddBlocking(result, subject, s.PeriodStart.Date,
                    "Sistemde aynı dönem başına birden fazla tahakkuk var.");
            }
        }

        var seen = new HashSet<DateTime>();
        foreach (var d in desisCharges
                     .Where(c => string.Equals(c.ChargeType, DesisConstants.ChargeTypeRent, StringComparison.Ordinal))
                     .OrderBy(c => c.PeriodStart))
        {
            if (d.PeriodStart is not { } startRaw || d.Net is null || d.Vat is null || d.Total is null)
            {
                AddBlocking(result, subject, d.PeriodStart?.Date ?? default,
                    $"DESİS tahakkuk satırı {d.RowNumber.ToString(CultureInfo.InvariantCulture)} eksik (dönem başı, net, KDV veya toplam boş).");
                continue;
            }

            var start = startRaw.Date;
            if (!seen.Add(start))
            {
                AddBlocking(result, subject, start,
                    "DESİS'te aynı dönem başına birden fazla Kira tahakkuku var.");
                continue;
            }

            if (!systemByStart.Remove(start, out var sys))
            {
                AddBlocking(result, subject, start, "DESİS'te var, sistemde bu dönem yok.");
                continue;
            }

            var netDiff = sys.Net - d.Net.Value;
            var vatDiff = sys.Vat - d.Vat.Value;
            var totalDiff = sys.Total - d.Total.Value;
            var max = Math.Max(Math.Abs(netDiff), Math.Max(Math.Abs(vatDiff), Math.Abs(totalDiff)));

            if (max > 0m)
            {
                var kind = max <= tolerance
                    ? DesisDifferenceKind.Tolerated
                    : sys.IsProrated ? DesisDifferenceKind.ProratedExpected : DesisDifferenceKind.Blocking;
                var note = kind switch
                {
                    DesisDifferenceKind.Tolerated => "Kuruş farkı (eşik içinde), geçildi.",
                    DesisDifferenceKind.ProratedExpected => "Kıst dönem farkı, beklenen; sistem tutarı geçerli.",
                    _ => "Beklenmeyen fark; sözleşme geri alınır."
                };
                result.Differences.Add(new DesisPeriodDifference(start, netDiff, vatDiff, totalDiff, kind, note));
                result.Report.Add(new DesisReportLine(
                    DesisReportCategory.Difference, subject,
                    $"{start.ToString(DesisConstants.SignDateFormat, CultureInfo.InvariantCulture)}: net {Fmt(netDiff)}, KDV {Fmt(vatDiff)}, toplam {Fmt(totalDiff)} (sistem − DESİS). {note}"));
            }

            var paid = PaidAmount(d);
            if (paid > sys.Total)
            {
                result.PaymentOverruns.Add(new DesisPaymentOverrun(start, paid, sys.Total));
                result.Report.Add(new DesisReportLine(
                    DesisReportCategory.Difference, subject,
                    $"{start.ToString(DesisConstants.SignDateFormat, CultureInfo.InvariantCulture)}: DESİS ödemesi {Fmt(paid)} sistem tutarını {Fmt(sys.Total)} aşıyor."));
            }
        }

        foreach (var left in systemByStart.Keys.OrderBy(k => k))
        {
            AddBlocking(result, subject, left, "Sistemde var, DESİS'te bu dönem yok.");
        }

        if (result.IsBlocking)
        {
            result.Report.Add(new DesisReportLine(
                DesisReportCategory.Rejected, subject, "Engelleyici tahakkuk farkı nedeniyle sözleşme geri alınır."));
        }

        return result;
    }

    private static decimal PaidAmount(DesisChargeRow d)
    {
        if (d.Status == DesisConstants.ChargeStatusPaid)
        {
            return d.Total ?? 0m;
        }

        if (d.Status == DesisConstants.ChargeStatusPartial && d.Total is { } total && d.Remaining is { } remaining)
        {
            return total - remaining;
        }

        return 0m;
    }

    private static void AddBlocking(DesisComparisonResult result, string subject, DateTime start, string note)
    {
        result.Differences.Add(new DesisPeriodDifference(start, null, null, null, DesisDifferenceKind.Blocking, note));
        result.Report.Add(new DesisReportLine(
            DesisReportCategory.Difference, subject,
            $"{start.ToString(DesisConstants.SignDateFormat, CultureInfo.InvariantCulture)}: {note}"));
    }

    private static string Fmt(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
