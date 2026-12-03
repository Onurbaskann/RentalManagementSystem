namespace KiraTakip.Domain.Identity;

public static class PasswordInputRules
{
    public const int RequiredLength = 6;
    public const bool RequireDigit = true;
    public const bool RequireUppercase = true;
    public const bool RequireLowercase = true;
    public const bool RequireNonAlphanumeric = true;

    public static bool IsLongEnough(string? password) => password is { } p && p.Length >= RequiredLength;

    public static bool HasDigit(string? password) => password != null && password.Any(IsAsciiDigit);

    public static bool HasUppercase(string? password) => password != null && password.Any(IsAsciiUpper);

    public static bool HasLowercase(string? password) => password != null && password.Any(IsAsciiLower);

    public static bool HasNonAlphanumeric(string? password)
        => password != null && password.Any(c => !IsAsciiDigit(c) && !IsAsciiUpper(c) && !IsAsciiLower(c));

    private static bool IsAsciiDigit(char c) => c is >= '0' and <= '9';

    private static bool IsAsciiUpper(char c) => c is >= 'A' and <= 'Z';

    private static bool IsAsciiLower(char c) => c is >= 'a' and <= 'z';

    public static IReadOnlyList<string> Violations(string? password)
    {
        var violations = new List<string>();
        if (!IsLongEnough(password))
            violations.Add($"Şifre en az {RequiredLength} karakter olmalıdır.");
        if (RequireDigit && !HasDigit(password))
            violations.Add("Şifre en az bir rakam içermelidir.");
        if (RequireUppercase && !HasUppercase(password))
            violations.Add("Şifre en az bir büyük harf içermelidir.");
        if (RequireLowercase && !HasLowercase(password))
            violations.Add("Şifre en az bir küçük harf içermelidir.");
        if (RequireNonAlphanumeric && !HasNonAlphanumeric(password))
            violations.Add("Şifre en az bir özel karakter içermelidir.");
        return violations;
    }

    public static string HelpText()
    {
        var parts = new List<string>();
        if (RequireUppercase) parts.Add("büyük harf");
        if (RequireLowercase) parts.Add("küçük harf");
        if (RequireDigit) parts.Add("rakam");
        if (RequireNonAlphanumeric) parts.Add("özel karakter");
        return $"En az {RequiredLength} karakter; {string.Join(", ", parts)} içermelidir.";
    }
}
