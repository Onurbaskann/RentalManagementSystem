namespace KiraTakip.Tests;

public class SourceEncodingArchitectureTests
{
    private static readonly string[] DoubleEncodedMarkers = ["Ã§", "Ã¶", "Ã¼", "Ä±", "ÄŸ", "Ä°", "ÅŸ", "Ã‡", "Ã–", "Ãœ", "Åž"];

    [Fact]
    public void SourceFiles_DoNotContainDoubleEncodedTurkishText()
    {
        var srcRoot = FindSrcRoot();
        var offenders = Directory.EnumerateFiles(srcRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs") || path.EndsWith(".cshtml"))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(path =>
            {
                var text = File.ReadAllText(path);
                return DoubleEncodedMarkers.Any(text.Contains);
            })
            .Select(path => Path.GetRelativePath(srcRoot, path))
            .ToList();

        Assert.Empty(offenders);
    }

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
