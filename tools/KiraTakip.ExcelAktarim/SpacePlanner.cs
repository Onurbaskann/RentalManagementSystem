using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Enums;

namespace KiraTakip.ExcelAktarim;

public static class SpacePlanner
{
    public static string? ExtractPrefix(BuildingDef building, string code)
    {
        var dash = code.IndexOf('-');
        if (dash >= 0)
            return dash == 0 ? null : code[..dash];

        var letters = 0;
        while (letters < code.Length && char.IsLetter(code[letters])) letters++;
        if (letters == 0 || letters == code.Length) return null;
        if (!code.Skip(letters).All(char.IsDigit)) return null;

        var prefix = code[..letters];
        if (building.SingleLetterCode is not null
            && prefix.Length == 1
            && ImportRules.TextComparer.Equals(prefix, building.SingleLetterCode))
            return null;

        return prefix;
    }

    public static SpacePlan Build(IEnumerable<ParsedRow> rows)
    {
        var plan = new SpacePlan();
        var candidates = rows.Where(r => r.SpaceSkipReason is null).ToList();

        var repeated = candidates
            .GroupBy(r => (r.Building, r.Floor))
            .SelectMany(g => g.GroupBy(r => r.Code, ImportRules.TextComparer).Where(c => c.Count() > 1))
            .ToList();
        var sharedRows = new HashSet<ParsedRow>();
        var replacements = new Dictionary<ParsedRow, ParsedRow>();
        foreach (var group in repeated)
        {
            var first = group.First();
            var totals = group.Select(r => r.TotalGross).Distinct().ToList();
            if (ImportRules.IsSharedUnit(first.Building, first.Floor, first.Code)
                && totals is [{ } total] && total > 0)
            {
                var shared = first with { Rentable = total };
                sharedRows.Add(shared);
                replacements[first] = shared;
                continue;
            }

            plan.Ambiguous.Add(new AmbiguousSpace(first.Building, first.Floor, first.Code, group.ToList()));
        }

        var repeatedRows = repeated.SelectMany(g => g).ToHashSet();
        var usable = candidates
            .Where(r => !repeatedRows.Contains(r) || replacements.ContainsKey(r))
            .Select(r => replacements.GetValueOrDefault(r, r))
            .ToList();

        foreach (var building in ImportRules.Buildings.OrderBy(b => b.Order))
        {
            var buildingRows = usable.Where(r => r.Building == building).ToList();
            if (buildingRows.Count == 0) continue;

            var root = new PlannedSpace
            {
                Code = building.Code,
                Name = building.ExcelName,
                Role = PlannedRole.Building,
                Kind = SpaceKind.Building,
                SourceKind = SpaceKind.Building,
                Address = BuildRootAddress(building, buildingRows, plan)
            };
            root.SortOrder = plan.Roots.Count + 1;

            foreach (var floor in ImportRules.Floors.OrderBy(f => f.Order))
            {
                var floorRows = buildingRows.Where(r => r.Floor == floor).ToList();
                if (floorRows.Count == 0) continue;

                var floorNode = new PlannedSpace
                {
                    Code = floor.Code,
                    Name = floor.ExcelName,
                    Role = PlannedRole.Storey,
                    Kind = SpaceKind.Storey,
                    SourceKind = SpaceKind.Storey
                };
                root.Add(floorNode);
                BuildFloor(floorNode, building, floorRows, plan);
            }

            ComputeArea(root, plan);
            plan.Roots.Add(root);
        }

        var sharedRowNumbers = sharedRows.Select(r => r.RowNumber).ToHashSet();
        foreach (var node in plan.All.Where(n => n.SourceRow is { } row && sharedRowNumbers.Contains(row)))
        {
            node.IsShared = true;
            node.Description = ImportConstants.SharedDescription;
        }

        Validate(plan);
        return plan;
    }

    private static void BuildFloor(PlannedSpace floorNode, BuildingDef building, List<ParsedRow> rows, SpacePlan plan)
    {
        var prefixes = rows
            .Select(r => ExtractPrefix(building, r.Code))
            .Where(p => p is not null)
            .GroupBy(p => p!, ImportRules.TextComparer)
            .Where(g => g.Count() >= 2)
            .Select(g => g.Key)
            .ToHashSet(ImportRules.TextComparer);

        var groups = new Dictionary<string, PlannedSpace>(ImportRules.TextComparer);
        var groupRows = new Dictionary<PlannedSpace, List<ParsedRow>>();

        foreach (var row in rows)
        {
            var prefix = ExtractPrefix(building, row.Code);
            if (prefix is not null && prefixes.Contains(prefix))
            {
                var key = prefix;
                if (!groups.TryGetValue(key, out var group))
                {
                    group = NewGroup(prefix);
                    floorNode.Add(group);
                    groups[key] = group;
                    groupRows[group] = [];
                }

                AddUnit(group, row.Code, row, building);
                groupRows[group].Add(row);
                continue;
            }

            AddUnit(floorNode, row.Code, row, building);
        }

        foreach (var (group, members) in groupRows)
        {
            group.Kind = members
                .GroupBy(m => m.Kind)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => members.IndexOf(g.First()))
                .First().Key;

            if (group.Kind is SpaceKind.OpenOffice or SpaceKind.Incubation)
            {
                foreach (var unit in group.Children.Where(u => u.Kind is SpaceKind.OpenOffice or SpaceKind.Incubation))
                    unit.Kind = SpaceKind.Desk;
            }
        }
    }

    public static SpaceUsage UsageOf(PlannedSpace node)
        => node.Role == PlannedRole.Unit ? SpaceUsage.Rentable : SpaceUsage.NotRentable;

    private static PlannedSpace NewGroup(string code) => new()
    {
        Code = code,
        Name = code,
        Role = PlannedRole.Group
    };

    private static void AddUnit(PlannedSpace parent, string code, ParsedRow row, BuildingDef building)
    {
        var unit = new PlannedSpace
        {
            Code = code,
            Name = code,
            Role = PlannedRole.Unit,
            Kind = row.Kind,
            SourceKind = row.Kind,
            Area = row.Rentable!.Value,
            SourceRow = row.RowNumber,
            Address = building.PerUnitAddress && row.Address.Length > 0
                ? new PlannedAddress(ImportConstants.MissingMarker, ImportConstants.MissingMarker, ImportConstants.MissingMarker, row.Address)
                : null
        };
        parent.Add(unit);
    }

    private static PlannedAddress BuildRootAddress(BuildingDef building, List<ParsedRow> rows, SpacePlan plan)
    {
        var addresses = rows.Select(r => r.Address).Where(a => a.Length > 0).ToList();
        string street;
        if (addresses.Count == 0)
        {
            street = ImportConstants.MissingMarker;
            plan.Warnings.Add($"{building.ExcelName}: ADRES boş, kök adres '{ImportConstants.MissingMarker}' yazılacak.");
        }
        else
        {
            street = addresses
                .GroupBy(a => a, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => addresses.IndexOf(g.Key))
                .First().Key;
            if (!building.PerUnitAddress && addresses.Distinct(StringComparer.Ordinal).Count() > 1)
                plan.Warnings.Add($"{building.ExcelName}: farklı adresler var, en sık olan kök adres seçildi.");
        }

        return new PlannedAddress(ImportConstants.MissingMarker, ImportConstants.MissingMarker, ImportConstants.MissingMarker, street);
    }

    private static void ComputeArea(PlannedSpace node, SpacePlan plan)
    {
        if (node.Role == PlannedRole.Unit) return;

        foreach (var child in node.Children)
            ComputeArea(child, plan);

        node.Area = RowParser.RoundArea(node.Children.Sum(c => c.Area));
        node.Description = ImportConstants.SumDescription;
    }

    private static void Validate(SpacePlan plan)
    {
        foreach (var node in plan.Roots)
            AssignDepth(node, 0);

        foreach (var node in plan.All)
        {
            if (node.Code.Length > ImportConstants.MaxCodeLength)
                plan.Errors.Add($"{node.FullCode}: kod {ImportConstants.MaxCodeLength} karakterden uzun.");
            if (node.Name.Length > ImportConstants.MaxSpaceNameLength)
                plan.Errors.Add($"{node.FullCode}: ad {ImportConstants.MaxSpaceNameLength} karakterden uzun.");
            if (node.Area <= 0)
                plan.Errors.Add($"{node.FullCode}: m² sıfırdan büyük değil.");
            if (node.Depth > SpaceTreePolicy.MaxDepth)
                plan.Errors.Add($"{node.FullCode}: derinlik {SpaceTreePolicy.MaxDepth} sınırını aşıyor.");

            foreach (var clash in node.Children.GroupBy(c => c.Code, ImportRules.TextComparer).Where(g => g.Count() > 1))
                plan.Errors.Add($"{node.FullCode}: aynı üst altında yinelenen kod '{clash.Key}'.");
        }

        foreach (var clash in plan.Roots.GroupBy(r => r.Code, ImportRules.TextComparer).Where(g => g.Count() > 1))
            plan.Errors.Add($"Yinelenen kök kod '{clash.Key}'.");
    }

    private static void AssignDepth(PlannedSpace node, int depth)
    {
        node.Depth = depth;
        foreach (var child in node.Children)
            AssignDepth(child, depth + 1);
    }
}
