namespace KiraTakip.ExcelAktarim;

public sealed class ImportPlan
{
    public required ParseResult Parse { get; init; }
    public required SpacePlan Spaces { get; init; }
    public required TenantPlan Tenants { get; init; }

    public IReadOnlyList<SkippedRow> Skipped => Parse.Skipped.OrderBy(s => s.RowNumber).ToList();

    public IReadOnlyList<string> Warnings =>
        [.. Parse.Warnings, .. Spaces.Warnings, .. Tenants.Warnings];

    public IReadOnlyList<string> Errors => Spaces.Errors;

    public static ImportPlan Create(IReadOnlyList<ExcelRow> rows)
    {
        var parse = RowParser.Parse(rows);
        return new ImportPlan
        {
            Parse = parse,
            Spaces = SpacePlanner.Build(parse.Rows),
            Tenants = TenantPlanner.Build(parse.FirmRows)
        };
    }
}

public sealed class DbSnapshot
{
    public HashSet<string> SpaceTypeCodes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Code, string Name)> TenantCategories { get; } = [];
    public int SpaceCount { get; set; }
    public int TenantCount { get; set; }
    public string? Error { get; set; }

    public bool HasCategory(CategoryDef category)
        => TenantCategories.Any(c =>
            ImportRules.TextComparer.Equals(c.Code, category.Code)
            || ImportRules.TextComparer.Equals(c.Name, category.Name));
}
