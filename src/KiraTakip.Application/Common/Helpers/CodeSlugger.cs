using System.Text;
using KiraTakip.Infrastructure.Exceptions;

namespace KiraTakip.Helpers;

public static class CodeSlugger
{
    private static readonly Dictionary<char, char> TurkishMap = new()
    {
        ['ç'] = 'C', ['Ç'] = 'C',
        ['ğ'] = 'G', ['Ğ'] = 'G',
        ['ı'] = 'I', ['İ'] = 'I',
        ['ö'] = 'O', ['Ö'] = 'O',
        ['ş'] = 'S', ['Ş'] = 'S',
        ['ü'] = 'U', ['Ü'] = 'U',
    };

    /// <summary>
    /// Adı sistem kodu formatına çevirir.
    /// Örnek: "Ofis Kira Bedeli" → "OFIS_KIRA_BEDELI"
    /// </summary>
    public static string ToCode(string? ad)
    {
        if (string.IsNullOrWhiteSpace(ad)) return string.Empty;

        var sb = new StringBuilder(ad.Length);
        foreach (var ch in ad.Trim())
        {
            if (TurkishMap.TryGetValue(ch, out var mapped))
                sb.Append(mapped);
            else if (char.IsLetterOrDigit(ch))
                sb.Append(char.ToUpperInvariant(ch));
            else
                sb.Append('_');
        }

        // Ardışık _ tekrarlarını teke indir, baş/son _'leri kırp
        var raw = sb.ToString();
        while (raw.Contains("__")) raw = raw.Replace("__", "_");
        return raw.Trim('_');
    }

    /// <summary>
    /// Kodu DB sınırına göre kısaltır; kısaltma sonrası sondaki _ kırpılır.
    /// </summary>
    public static string ToCode(string? ad, int maxLength)
    {
        var code = ToCode(ad);
        return code.Length > maxLength ? code[..maxLength].TrimEnd('_') : code;
    }

    /// <summary>
    /// Sınırlı kod üretir; ad harf veya rakam içermiyorsa alan hatası verir.
    /// </summary>
    public static string ToRequiredCode(string? ad, int maxLength, string field, string errorCode)
    {
        var code = ToCode(ad, maxLength);
        Guard.InvalidField(
            code.Length == 0,
            field,
            "Ad en az bir harf veya rakam içermelidir.",
            errorCode);
        return code;
    }
}
