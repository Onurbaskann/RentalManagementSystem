using KiraTakip.Domain.Common;
using KiraTakip.Domain.Financial;

namespace KiraTakip.Domain.Charges;

public static class ManualChargeInputRules
{
    public const decimal AmountMin = 0.01m;
    public const decimal AmountMax = 999_999_999.99m;
    public const int AmountDecimals = 2;
    public const decimal AmountStep = 0.01m;

    public static readonly string AmountMinMessage
        = $"Tutar en az {AmountMin.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} olmalıdır.";

    public static readonly string AmountDecimalsMessage
        = $"Tutar en fazla {AmountDecimals} ondalık basamak içerebilir.";
    public const int DescriptionMaxLength = 200;
    public const int NoteMaxLength = 400;
    public const int CancellationNoteMaxLength = 500;
    public const string CancellationSeparator = " | İptal: ";

    public static bool IsAmountAtLeastMin(decimal amount) => amount >= AmountMin;

    public static bool HasValidAmountDecimals(decimal amount)
        => FieldRules.HasAtMostDecimals(amount, AmountDecimals);

    public static bool IsAmountAtMostMax(decimal amount) => amount <= AmountMax;

    public static bool IsValidVatRate(decimal vatRate) => VatPolicy.IsValidRate(vatRate);

    public static bool IsDueDateProvided(DateTime dueDate) => dueDate != default;

    public static bool IsDueDateWithinRange(DateTime dueDate)
        => dueDate <= DateTime.MaxValue.AddDays(-1);

    public static bool IsValidDescription(string? description)
        => FieldRules.IsRequired(description)
            && FieldRules.IsWithinMaxLength(description, DescriptionMaxLength);

    public static bool IsValidNote(string? note)
        => FieldRules.IsWithinMaxLength(note, NoteMaxLength);

    public static bool IsReasonProvided(string? reason) => FieldRules.IsRequired(reason);

    public static string CombineCancellationNote(string? existingNote, string reason)
        => string.IsNullOrEmpty(existingNote)
            ? reason
            : $"{existingNote}{CancellationSeparator}{reason}";

    public static int CancellationReasonMaxLength(string? existingNote)
        => Math.Max(0, CancellationNoteMaxLength - CombineCancellationNote(existingNote, string.Empty).Length);

    public static bool IsCancellationReasonWithinLimit(string? existingNote, string reason)
        => FieldRules.IsWithinMaxLength(
            CombineCancellationNote(existingNote, reason),
            CancellationNoteMaxLength);
}
