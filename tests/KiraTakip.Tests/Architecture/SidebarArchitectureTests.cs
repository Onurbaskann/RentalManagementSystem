using System.Text.RegularExpressions;

namespace KiraTakip.Tests;

public class SidebarArchitectureTests
{
    [Fact]
    public void Sidebar_ReservationRateRuleLink_IsPermissionGatedAndCountedInParamGroup()
    {
        var sidebar = ReadSidebar();

        var paramBlock = Regex.Match(sidebar, @"var hasAnyParamAccess =.*?;", RegexOptions.Singleline).Value;
        Assert.Contains("PermissionCatalog.ReservationRateRule.Module", paramBlock);

        Assert.Matches(
            @"HasModuleAccessAsync\(PermissionCatalog\.ReservationRateRule\.Module\)\)\s*\{\s*<a href=""/Admin/ReservationRateOverride""",
            sidebar);
    }

    [Fact]
    public void Sidebar_AdminLinks_MatchControllerRoutes()
    {
        var srcRoot = FindSrcRoot();
        var routes = Directory.EnumerateFiles(Path.Combine(srcRoot, "KiraTakip.Web", "Controllers"), "*.cs")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"^\[Route\(""([^""]+)""\)\]", RegexOptions.Multiline)
                .Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var links = Regex.Matches(ReadSidebar(), @"href=""/(Admin/[^""?]+)""")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();

        Assert.NotEmpty(links);
        Assert.Empty(links.Where(link => !routes.Contains(link)));
    }

    private static string ReadSidebar()
        => File.ReadAllText(Path.Combine(FindSrcRoot(), "KiraTakip.Web", "Views", "Shared", "_Sidebar.cshtml"));

    private static string FindSrcRoot()
    {
        foreach (var startPath in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(startPath);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "KiraTakip.Web");
                if (Directory.Exists(candidate)) return Path.Combine(directory.FullName, "src");
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("src klasörü bulunamadı.");
    }
}
