namespace KiraTakip.Domain.Common;

public static class FieldRules
{
    public const string NameProducesExistingCodeMessage
        = "Bu ad, mevcut bir kayıtla aynı kodu üretiyor. Daha kısa ya da farklı bir ad girin.";

    public static bool IsRequired(string? value)
        => !string.IsNullOrWhiteSpace(value);

    public static bool IsWithinMaxLength(string? value, int maxLength)
        => value == null || value.Length <= maxLength;

    private static readonly System.ComponentModel.DataAnnotations.EmailAddressAttribute EmailFormat = new();

    public static bool IsEmail(string? value)
        => value != null && EmailFormat.IsValid(value);

    public static bool HasAtMostDecimals(decimal value, int decimals)
        => decimal.Round(value, decimals) == value;

    public static bool IsInRange(decimal value, decimal min, decimal max)
        => value >= min && value <= max;

    public static bool IsDefinedEnum<TEnum>(TEnum value) where TEnum : struct, Enum
        => Enum.IsDefined(value);

    public static bool IsDateProvided(DateTime? value)
        => value.GetValueOrDefault() != default;
}
