namespace KiraTakip.Tests;

public class BusinessTimeArchitectureTests
{
    private static readonly string[] ForbiddenTokens =
    [
        "DateTime.UtcNow",
        "DateTime.Now",
        "DateTime.Today",
        ".ToLocalTime()",
        ".ToUniversalTime()",
        "DateTimeOffset.UtcNow",
        "DateTimeOffset.Now",
        "TimeProvider.System"
    ];

    private static readonly string[] AllowedFiles =
    [
        // IBusinessClock uygulamasi: UTC kaynagini TimeProvider uzerinden okur
        "KiraTakip.Infrastructure/Settings/BusinessClock.cs",
        // Unix saniye HMAC token suresi; DB'ye yazilan deger servislerde clock.ToBusinessTime ile cevrilir
        "KiraTakip.Infrastructure/Identity/SecureTokenService.cs",
        // DI: BusinessClock'a TimeProvider.System kaydi
        "KiraTakip.Infrastructure/DependencyInjection/InfrastructureModule.cs",
        // Tasarim zamani (dotnet ef) DbContext'i icin DI disi basit is saati
        "KiraTakip.Infrastructure/Persistence/ApplicationDbContextFactory.cs"
    ];

    [Fact]
    public void SourceFiles_DoNotUseSystemClockOrTimeZoneConversions()
    {
        var srcRoot = FindSrcRoot();
        var offenders = new List<string>();

        foreach (var path in Directory.EnumerateFiles(srcRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs") || path.EndsWith(".cshtml")))
        {
            var relative = Path.GetRelativePath(srcRoot, path).Replace(Path.DirectorySeparatorChar, '/');
            if (IsExcluded(relative)) continue;

            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                if (ForbiddenTokens.Any(lines[i].Contains))
                    offenders.Add($"{relative}:{i + 1}");
            }
        }

        Assert.Empty(offenders);
    }

    private static bool IsExcluded(string relativePath)
        => relativePath.Contains("/bin/")
            || relativePath.Contains("/obj/")
            || relativePath.Contains("/Persistence/Migrations/")
            || AllowedFiles.Contains(relativePath);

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
