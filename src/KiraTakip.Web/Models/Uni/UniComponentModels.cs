namespace KiraTakip.Web.Models.Uni;

public sealed record UniOption(
    string Value,
    string Label,
    string? Subtext = null,
    bool Disabled = false);

public sealed record UniFilterTab(
    string Value,
    string Label,
    string? Href = null,
    int? Count = null);

public sealed record UniTreeItem(
    string Value,
    string Label,
    string? PathLabel = null,
    int? Depth = null,
    bool Selectable = true,
    string? Badge = null);

public sealed record UniTreeFlatNode(
    string Id,
    string Value,
    string Label,
    string PathLabel,
    string? ParentId,
    int Depth,
    bool HasChildren,
    bool Selectable,
    string? Badge);

public static class UniTreeBuilder
{
    private static readonly string[] PathSeparators = [" / ", " > ", "/"];

    public static IReadOnlyList<UniTreeFlatNode> Build(IEnumerable<UniTreeItem>? items)
    {
        if (items == null) return [];
        var list = items.ToList();
        if (list.Count == 0) return [];

        return list.Any(i => i.Depth.HasValue)
            ? BuildFromDepth(list)
            : BuildFromPathLabels(list);
    }

    private static IReadOnlyList<UniTreeFlatNode> BuildFromDepth(IReadOnlyList<UniTreeItem> list)
    {
        var raw = new List<(string Id, UniTreeItem Item, string? ParentId, int Depth, string ComputedPath)>(list.Count);
        var stack = new Dictionary<int, (string Id, int EffectiveDepth)>();
        var labelStack = new Dictionary<int, string>();

        for (var i = 0; i < list.Count; i++)
        {
            var item = list[i];
            var rawDepth = Math.Max(item.Depth ?? 0, 0);
            var id = $"n{i}";

            string? parentId = null;
            var effectiveDepth = 0;
            for (var d = rawDepth - 1; d >= 0; d--)
            {
                if (stack.TryGetValue(d, out var parentEntry))
                {
                    parentId = parentEntry.Id;
                    effectiveDepth = parentEntry.EffectiveDepth + 1;
                    break;
                }
            }

            stack[rawDepth] = (id, effectiveDepth);
            labelStack[rawDepth] = item.Label;

            foreach (var key in stack.Keys.Where(k => k > rawDepth).ToList())
            {
                stack.Remove(key);
                labelStack.Remove(key);
            }

            var computedPath = string.Join(
                " / ",
                labelStack.OrderBy(kv => kv.Key)
                    .Select(kv => kv.Value)
                    .Where(lbl => !string.IsNullOrWhiteSpace(lbl)));

            raw.Add((id, item, parentId, effectiveDepth, computedPath));
        }

        var parentIds = raw.Where(r => r.ParentId != null).Select(r => r.ParentId!).ToHashSet(StringComparer.Ordinal);
        return raw.Select(r => new UniTreeFlatNode(
            r.Id,
            r.Item.Value,
            r.Item.Label,
            string.IsNullOrWhiteSpace(r.Item.PathLabel) ? r.ComputedPath : r.Item.PathLabel!,
            r.ParentId,
            r.Depth,
            parentIds.Contains(r.Id),
            r.Item.Selectable,
            r.Item.Badge)).ToList();
    }

    private static IReadOnlyList<UniTreeFlatNode> BuildFromPathLabels(IReadOnlyList<UniTreeItem> list)
    {
        var nodesByKey = new Dictionary<string, MutableNode>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<MutableNode>();

        foreach (var item in list)
        {
            var fullPath = string.IsNullOrWhiteSpace(item.PathLabel) ? item.Label : item.PathLabel!;
            var parts = SplitPath(fullPath);
            if (parts.Length == 0)
                parts = [item.Label];

            string? parentKey = null;
            for (var d = 0; d < parts.Length; d++)
            {
                var segment = parts[d];
                var key = parentKey == null ? segment : $"{parentKey} / {segment}";
                var isLeafOfItem = d == parts.Length - 1;

                if (!nodesByKey.TryGetValue(key, out var node))
                {
                    node = new MutableNode($"n{ordered.Count}", segment, key, parentKey != null ? nodesByKey[parentKey].Id : null, d);
                    nodesByKey[key] = node;
                    ordered.Add(node);
                }

                if (parentKey != null)
                    nodesByKey[parentKey].HasChildren = true;

                if (isLeafOfItem)
                {
                    node.Value = item.Value;
                    node.Selectable = item.Selectable;
                    node.Badge = item.Badge;
                    if (!string.IsNullOrWhiteSpace(item.Label) && parts.Length == 1)
                        node.Label = item.Label;
                }

                parentKey = key;
            }
        }

        return ordered.Select(n => new UniTreeFlatNode(
            n.Id,
            n.Value,
            n.Label,
            n.PathLabel,
            n.ParentId,
            n.Depth,
            n.HasChildren,
            n.Selectable,
            n.Badge)).ToList();
    }

    private static string[] SplitPath(string text)
    {
        foreach (var sep in PathSeparators)
        {
            if (text.Contains(sep, StringComparison.Ordinal))
            {
                return text.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
        }
        return [text.Trim()];
    }

    private sealed class MutableNode(string id, string label, string pathLabel, string? parentId, int depth)
    {
        public string Id { get; } = id;
        public string Value { get; set; } = string.Empty;
        public string Label { get; set; } = label;
        public string PathLabel { get; } = pathLabel;
        public string? ParentId { get; } = parentId;
        public int Depth { get; } = depth;
        public bool HasChildren { get; set; }
        public bool Selectable { get; set; }
        public string? Badge { get; set; }
    }
}

/// <summary>&lt;uni-select&gt;: projedeki tek düz açılır liste. Placeholder doluysa listenin başında boş seçenek olur.</summary>
public sealed record UniSelectViewModel
{
    public string? PassThroughAttributes { get; init; }
    public string? AlpineName { get; init; }
    public string? AlpineDisabled { get; init; }
    public string? AlpineItems { get; init; }
    public bool ModelNumber { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Id { get; init; }
    public string Value { get; init; } = string.Empty;
    public string? Placeholder { get; init; }
    public bool ShowSearch { get; init; }
    public bool Required { get; init; }
    public string? AriaLabel { get; init; }
    public string SearchPlaceholder { get; init; } = "Ara…";
    public string EmptyText { get; init; } = "Sonuç bulunamadı.";
    public bool AllowClear { get; init; }
    public bool Disabled { get; init; }
    public bool Compact { get; init; }
    public bool AutoSubmit { get; init; }
    public string? AlpineModel { get; init; }
    public string? WrapperClass { get; init; }
    public string? InvalidAttemptedValue { get; init; }
    public IReadOnlyList<UniOption> Items { get; init; } = [];
}

public sealed class UniTreeSelectViewModel
{
    public string Name { get; init; } = string.Empty;
    public string? Id { get; init; }
    public string Value { get; init; } = string.Empty;
    public string Placeholder { get; init; } = "Alan seçin";
    public string SearchPlaceholder { get; init; } = "Alan ara…";
    public string EmptyText { get; init; } = "Eşleşen alan bulunamadı.";
    public bool AllowClear { get; init; }
    public bool Disabled { get; init; }
    public bool Compact { get; init; }
    public bool AutoSubmit { get; init; }
    public string? WrapperClass { get; init; }
    public string? InvalidAttemptedValue { get; init; }
    public IReadOnlyList<UniTreeFlatNode> Nodes { get; init; } = [];
}

/// <summary>
/// &lt;uni-space-tree-select&gt;: projedeki tek alan ağacı seçicisi. Embedded true ise Alpine durumu çevreleyen
/// form verisindedir (sözleşme formu, window.uniSpaceTreeSelect karışımı) ve gizli inputları form yazar.
/// </summary>
public sealed class UniSpaceTreeSelectViewModel
{
    public string Name { get; init; } = string.Empty;
    public string? Id { get; init; }
    public IReadOnlyList<string> Values { get; init; } = [];
    public string Placeholder { get; init; } = "Alan seçin";
    public string SearchPlaceholder { get; init; } = "Alan ara…";
    public string EmptyText { get; init; } = "Eşleşen alan bulunamadı.";
    public bool Multiple { get; init; }
    public bool AllowClear { get; init; }
    public bool AutoSubmit { get; init; }
    public bool Disabled { get; init; }
    public bool ReadOnly { get; init; }
    public bool Compact { get; init; }
    public bool Embedded { get; init; }
    public bool Inline { get; init; }
    public string? WrapperClass { get; init; }
    public string? InvalidAttemptedValue { get; init; }
    public IReadOnlyList<UniTreeFlatNode> Nodes { get; init; } = [];
}

public sealed class UniDatePickerViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string Mode { get; init; } = "date";
    public string Field { get; init; } = string.Empty;
    public string? Placeholder { get; init; }
    public bool Compact { get; init; }
    public string Align { get; init; } = "left";
    public string? WrapperClass { get; init; }
}
