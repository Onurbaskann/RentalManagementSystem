using System.Globalization;

namespace KiraTakip.ExcelAktarim.Desis;

public sealed record DesisCommandOptions(string In, string Out, IReadOnlyList<int>? OnlyContracts)
{
    public bool IsRetry => OnlyContracts is not null;
}

public static class DesisCommand
{
    public const string Name = "desis";
    public const string OptionIn = "--in";
    public const string OptionOut = "--out";
    public const string OptionOnly = "--yalniz-sozlesme";
    public const string OptionClearDomain = "--clear-domain";
    public const string OptionApproval = "--onay";

    public const string Usage =
        "  desis --in <paket klasörü veya xlsx> --out <klasör> [--yalniz-sozlesme 12,45]";

    public static Dictionary<string, string> ParseArguments(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
            var hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
            options[args[i]] = hasValue ? args[++i] : string.Empty;
        }

        return options;
    }

    public static (DesisCommandOptions? Options, string? Error) Parse(IReadOnlyDictionary<string, string> options)
    {
        if (options.ContainsKey(OptionClearDomain) || options.ContainsKey(OptionApproval))
            return (null, $"{Name} komutu {OptionClearDomain} veya {OptionApproval} kabul etmez; hiçbir şey silmez.");
        if (!options.TryGetValue(OptionIn, out var input) || string.IsNullOrWhiteSpace(input))
            return (null, $"{OptionIn} gerekli.\n{Usage}");
        if (!options.TryGetValue(OptionOut, out var output) || string.IsNullOrWhiteSpace(output))
            return (null, $"{OptionOut} gerekli.\n{Usage}");

        IReadOnlyList<int>? only = null;
        if (options.TryGetValue(OptionOnly, out var list))
        {
            only = ParseContractList(list);
            if (only is null)
                return (null, $"{OptionOnly} virgülle ayrılmış pozitif sözleşme numaraları bekler (örn. 12,45).");
        }

        return (new DesisCommandOptions(input, output, only), null);
    }

    public static IReadOnlyList<int>? ParseContractList(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var result = new List<int>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
                return null;
            if (!result.Contains(id)) result.Add(id);
        }

        return result.Count == 0 ? null : result;
    }
}
