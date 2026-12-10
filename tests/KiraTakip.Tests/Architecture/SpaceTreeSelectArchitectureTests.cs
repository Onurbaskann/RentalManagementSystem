namespace KiraTakip.Tests;

// Projede tek alan ağacı seçicisi vardır: <uni-space-tree-select>. uni-tree-select alan dışı genel ağaçlar için kalır.
// Sözleşme seçicisinde dolu ve başka kiracıya ön tahsisli alanlar görünmez; kiracının kendi ön tahsisi "Ön tahsisli" etiketiyle seçilebilir.
public class SpaceTreeSelectArchitectureTests
{
    private static readonly string WebRoot = FindWebRoot();

    [Fact]
    public void LeaseSpaceStep_UsesUnifiedSpaceTreeSelect()
    {
        var partial = Read("Views", "Lease", "_LeaseSpaceSelect.cshtml");
        var scripts = Read("Views", "Lease", "_LeaseSpaceSelectScripts.cshtml");

        Assert.Contains("<uni-space-tree-select embedded=\"true\"", partial);
        Assert.Contains("window.uniSpaceTreeSelect(", scripts);
        Assert.False(File.Exists(Path.Combine(WebRoot, "Views", "Shared", "_SpaceTreePicker.cshtml")));
        Assert.False(File.Exists(Path.Combine(WebRoot, "wwwroot", "js", "space-tree-picker.js")));
        Assert.DoesNotContain("uni-lease-space-picker", Read("TagHelpers", "Uni", "UniTemplateTagHelpers.cs"));
    }

    [Fact]
    public void SpaceTreeSelect_HidesUnavailableSpacesInLeaseMode()
    {
        var js = Read("wwwroot", "js", "uni-space-tree-select.js");

        Assert.Contains("OwnPreAllocation: 'Ön tahsisli'", js);
        Assert.Contains("if (node.selectable || this.isSelected(node.id) || ids.has(node.id))", js);
        Assert.Contains("if (!this.pickerRemote) return new Set(", js);
    }

    [Fact]
    public void SpaceTrees_DoNotUseGenericTreeSelect()
    {
        var offenders = Directory.GetFiles(Path.Combine(WebRoot, "Views"), "*.cshtml", SearchOption.AllDirectories)
            .Where(path =>
            {
                var html = File.ReadAllText(path);
                var index = html.IndexOf("<uni-tree-select", StringComparison.Ordinal);
                while (index >= 0)
                {
                    var end = html.IndexOf("/>", index, StringComparison.Ordinal);
                    var tag = end < 0 ? html[index..] : html[index..end];
                    if (tag.Contains("space", StringComparison.OrdinalIgnoreCase)) return true;
                    index = html.IndexOf("<uni-tree-select", index + 1, StringComparison.Ordinal);
                }
                return false;
            })
            .Select(path => Path.GetRelativePath(WebRoot, path))
            .ToList();

        Assert.Empty(offenders);
    }

    // Düz açılır listelerde de tek bileşen: <uni-select> (arama kutusu search parametresiyle). Ayrı aramalı seçici yoktur.
    [Fact]
    public void FlatSelects_UseSingleUniSelect()
    {
        var offenders = Directory.GetFiles(Path.Combine(WebRoot, "Views"), "*.cshtml", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains("<uni-search-select", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(WebRoot, path))
            .ToList();

        Assert.Empty(offenders);
        Assert.DoesNotContain("uni-search-select", Read("TagHelpers", "Uni", "UniTemplateTagHelpers.cs"));
        Assert.DoesNotContain("Alpine.data('uniSearchSelect'", Read("wwwroot", "js", "uni-components.js"));
    }

    // Elle yazılmış <select> yalnız sayfalama boyutu ve kapsam ağacının küçük kontrollerinde kalır.
    private static readonly string[] NativeSelectAllowList =
    [
        "Views/Shared/_Pagination.cshtml",
        "Views/Shared/Uni/_UniPagination.cshtml",
        "Views/Shared/Uni/_UniTenantScope.cshtml"
    ];

    [Fact]
    public void NativeSelects_OnlyInAllowList()
    {
        var offenders = Directory.GetFiles(Path.Combine(WebRoot, "Views"), "*.cshtml", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains("<select", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(WebRoot, path).Replace('\\', '/'))
            .Where(path => !NativeSelectAllowList.Contains(path))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Layouts_LoadSpaceTreeSelectBeforeAlpine()
    {
        foreach (var layout in new[] { "_Layout.cshtml", "_KiraciLayout.cshtml" })
        {
            var html = Read("Views", "Shared", layout);
            var script = html.IndexOf("uni-space-tree-select.js", StringComparison.Ordinal);
            Assert.True(script >= 0, layout);
            Assert.True(script < html.IndexOf("alpinejs", StringComparison.Ordinal), layout);
        }
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([WebRoot, .. parts]));

    private static string FindWebRoot()
    {
        foreach (var startPath in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(startPath);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "KiraTakip.Web");
                if (Directory.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("src/KiraTakip.Web bulunamadı.");
    }
}
