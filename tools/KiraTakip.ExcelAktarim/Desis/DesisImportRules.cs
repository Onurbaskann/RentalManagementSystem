using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KiraTakip.Models.Enums;

namespace KiraTakip.ExcelAktarim.Desis;

public sealed record DesisDocumentName(string Name, bool IsPdf, IReadOnlyList<string> Notes);

public enum DesisPaymentDisposition { Approve, LeaveUnapproved, Skip }

public sealed record DesisAllocationPart(int LineItemId, decimal Amount);

public sealed class DesisRetryContext
{
    public Dictionary<string, int> SpaceIdByKey { get; } = new(StringComparer.Ordinal);
    public Dictionary<int, int> TenantIdByContract { get; } = [];
    public Dictionary<int, int> LeaseIdByContract { get; } = [];

    public static DesisRetryContext FromMappings(IEnumerable<DesisMapping> mappings)
    {
        var context = new DesisRetryContext();
        foreach (var mapping in mappings)
        {
            if (!int.TryParse(mapping.SystemId, NumberStyles.None, CultureInfo.InvariantCulture, out var systemId))
                continue;

            switch (mapping.Kind)
            {
                case DesisMappingKind.Space:
                    context.SpaceIdByKey[mapping.DesisId] = systemId;
                    break;
                case DesisMappingKind.Tenant when TryContractId(mapping.DesisId, out var contractId):
                    context.TenantIdByContract[contractId] = systemId;
                    break;
                case DesisMappingKind.Lease when TryContractId(mapping.DesisId, out var leaseContractId):
                    context.LeaseIdByContract[leaseContractId] = systemId;
                    break;
            }
        }

        return context;
    }

    private static bool TryContractId(string text, out int id)
        => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;
}

public static class DesisImportRules
{
    private static readonly Regex ValidExtension = new(
        $"^\\.[A-Za-z0-9]{{1,{DesisConstants.DocumentExtensionMaxLength - 1}}}$", RegexOptions.CultureInvariant);

    private static readonly string[] CsvKindNames =
        Enum.GetValues<DesisMappingKind>().Select(DesisReportWriter.MappingKindName).ToArray();

    public static string? EmptyDatabaseError(int spaces, int tenants, int leases)
        => spaces > 0 || tenants > 0 || leases > 0
            ? $"Veritabanı boş değil (alan {spaces}, kiracı {tenants}, sözleşme {leases}); desis komutu yalnız boş veritabanında çalışır. " +
              $"Yalnız reddedilen sözleşmeleri yeniden denemek için {DesisCommand.OptionOnly} kullanın."
            : null;

    public static DesisDocumentName ResolveDocumentName(string? original, int contractId)
    {
        var notes = new List<string>();
        var name = (original ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..].Trim();

        if (name.Length == 0)
        {
            name = $"{DesisConstants.DocumentFallbackName}-{contractId.ToString(CultureInfo.InvariantCulture)}";
            notes.Add("Dosya adı boş; ad üretildi.");
        }

        var extension = Path.GetExtension(name);
        if (!ValidExtension.IsMatch(extension))
        {
            name = name.TrimEnd('.') + "." + DesisConstants.DocumentExtension;
            extension = "." + DesisConstants.DocumentExtension;
            notes.Add($"Uzantı yok; .{DesisConstants.DocumentExtension} eklendi.");
        }

        if (name.Length > DesisConstants.DocumentNameMaxLength)
        {
            var baseName = name[..^extension.Length];
            name = baseName[..(DesisConstants.DocumentNameMaxLength - extension.Length)] + extension;
            notes.Add($"Dosya adı {DesisConstants.DocumentNameMaxLength} karaktere kısaltıldı.");
        }

        var isPdf = string.Equals(extension, "." + DesisConstants.DocumentExtension, StringComparison.OrdinalIgnoreCase);
        return new DesisDocumentName(name, isPdf, notes);
    }

    public static bool ExceedsDocumentLimit(long bytes) => bytes > DesisConstants.DocumentMaxBytes;

    public static bool IsContractLevel(DesisAttachmentRow row)
        => row.ContractId is not null && row.PaymentId is null && row.ChargeId is null;

    public static string UnattemptedAttachmentReason(DesisAttachmentRow row, bool contractExcluded)
    {
        if (row.ContractId is null) return "Sözleşmesiz dosya; aktarılmadı (B6).";
        if (!IsContractLevel(row)) return "Ödeme veya tahakkuka bağlı ek; aktarılmadı.";
        return contractExcluded
            ? "Sözleşme aktarılmadı; dosyası yüklenmedi (B6)."
            : "Sözleşme aktarım planında yok; dosyası yüklenmedi.";
    }

    public static DesisPaymentDisposition PaymentDisposition(string? paymentStatus, string? chargeStatus)
    {
        var reconciliation = DesisValue.Normalize(DesisConstants.ChargeStatusReconciliation);
        if (DesisValue.Normalize(chargeStatus) == reconciliation || DesisValue.Normalize(paymentStatus) == reconciliation)
            return DesisPaymentDisposition.LeaveUnapproved;

        return DesisValue.Normalize(paymentStatus) == DesisValue.Normalize(DesisConstants.PaymentStatusApproved)
            ? DesisPaymentDisposition.Approve
            : DesisPaymentDisposition.Skip;
    }

    public static string? PaymentDescription(bool leftUnapproved, int allocatedChargeCount)
    {
        var parts = new List<string>();
        if (leftUnapproved) parts.Add(DesisConstants.PaymentUnapprovedNote);
        if (allocatedChargeCount > 1)
            parts.Add(string.Format(CultureInfo.InvariantCulture, DesisConstants.PaymentSplitNoteFormat, allocatedChargeCount));
        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    public static PaymentChannel ChannelOf(string? method)
    {
        var text = DesisValue.Normalize(method);
        if (text.Contains("NAKİT", StringComparison.Ordinal)) return PaymentChannel.Cash;
        if (text.Contains("KART", StringComparison.Ordinal)) return PaymentChannel.Card;
        if (text.Contains("EFT", StringComparison.Ordinal)) return PaymentChannel.Eft;
        if (text.Contains("HAVALE", StringComparison.Ordinal)) return PaymentChannel.BankTransfer;
        return PaymentChannel.Other;
    }

    public static (IReadOnlyList<DesisAllocationPart> Parts, decimal Leftover) SplitAcrossLineItems(
        decimal amount, IReadOnlyList<(int LineItemId, decimal Capacity)> items)
    {
        var parts = new List<DesisAllocationPart>();
        var remaining = amount;
        foreach (var (lineItemId, capacity) in items)
        {
            if (remaining <= 0m) break;
            if (capacity <= 0m) continue;

            var part = Math.Min(remaining, capacity);
            parts.Add(new DesisAllocationPart(lineItemId, part));
            remaining -= part;
        }

        return (parts, remaining);
    }

    public static IReadOnlyList<DesisReportLine> OrphanRentChanges(
        IEnumerable<DesisRentChangeRow> rentChanges, IEnumerable<DesisContractRow> contracts)
    {
        var known = contracts.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToHashSet();
        return rentChanges
            .Where(r => r.ContractId is not { } id || !known.Contains(id))
            .Select(r => new DesisReportLine(
                DesisReportCategory.Excluded,
                $"Kira değişikliği satırı {r.RowNumber.ToString(CultureInfo.InvariantCulture)}",
                "Sözleşme ID boş veya sözleşmeler sayfasında yok; aktarılmadı."))
            .ToList();
    }

    public static IReadOnlyList<DesisReportLine> TenderReport(IEnumerable<DesisPlaceRow> places)
        => places
            .Where(p => p.FilledTenderColumns is { Count: > 0 })
            .Select(p => new DesisReportLine(
                DesisReportCategory.Excluded,
                $"Taşınmaz satırı {p.RowNumber.ToString(CultureInfo.InvariantCulture)}",
                $"İhale bilgileri aktarılmaz (A9). Kayıt ID: {p.RecordId?.ToString(CultureInfo.InvariantCulture)}; " +
                $"Sözleşme ID: {p.ContractId?.ToString(CultureInfo.InvariantCulture)}; dolu sütunlar: {string.Join(", ", p.FilledTenderColumns!)}.",
                DesisReportTopic.Tender))
            .ToList();

    public static string? ResolvePackagePath(string baseDirectory, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        var relative = relativePath.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(relative) || relative.StartsWith(Path.DirectorySeparatorChar)) return null;

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    public static IReadOnlyList<DesisMapping> ParseMappings(string csv)
    {
        var rows = ParseCsv(csv);
        var result = new List<DesisMapping>();
        foreach (var row in rows.Skip(1))
        {
            if (row.Count < 3) continue;
            var kindIndex = Array.IndexOf(CsvKindNames, row[0].Trim());
            if (kindIndex < 0) continue;

            result.Add(new DesisMapping(
                Enum.GetValues<DesisMappingKind>()[kindIndex],
                Unescape(row[1]),
                Unescape(row[2]),
                row.Count > 3 && row[3].Length > 0 ? Unescape(row[3]) : null));
        }

        return result;
    }

    public static IReadOnlyList<IReadOnlyList<string>> ParseCsv(string text, char separator = ';')
    {
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }

                continue;
            }

            if (c == '"')
            {
                quoted = true;
            }
            else if (c == separator)
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];
            }
            else if (c != '﻿')
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }

    private static string Unescape(string value)
        => value.StartsWith('\'') ? value[1..] : value;
}
