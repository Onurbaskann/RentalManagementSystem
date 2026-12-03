namespace KiraTakip.ExcelAktarim;

public enum PlannedRole { Building, Storey, Group, Unit }

public sealed record PlannedAddress(string City, string District, string Neighborhood, string Street);

public sealed class PlannedSpace
{
    public required string Code { get; init; }
    public required string Name { get; init; }
    public required PlannedRole Role { get; init; }
    public SpaceKind Kind { get; set; }
    public SpaceKind SourceKind { get; init; }
    public int SortOrder { get; set; }
    public decimal Area { get; set; }
    public string? Description { get; set; }
    public PlannedAddress? Address { get; set; }
    public int? SourceRow { get; init; }
    public bool IsShared { get; set; }
    public PlannedSpace? Parent { get; private set; }
    public List<PlannedSpace> Children { get; } = [];
    public int Depth { get; set; }

    public void Add(PlannedSpace child)
    {
        child.Parent = this;
        child.SortOrder = Children.Count + 1;
        Children.Add(child);
    }

    public IEnumerable<PlannedSpace> Flatten()
    {
        yield return this;
        foreach (var descendant in Children.SelectMany(c => c.Flatten()))
            yield return descendant;
    }

    public string FullCode => Parent is null ? Code : $"{Parent.FullCode}/{Code}";
}

public sealed record AmbiguousSpace(BuildingDef Building, FloorDef Floor, string Code, IReadOnlyList<ParsedRow> Rows);

public sealed class SpacePlan
{
    public List<PlannedSpace> Roots { get; } = [];
    public List<AmbiguousSpace> Ambiguous { get; } = [];
    public List<string> Warnings { get; } = [];
    public List<string> Errors { get; } = [];

    public IEnumerable<PlannedSpace> All => Roots.SelectMany(r => r.Flatten());
}
