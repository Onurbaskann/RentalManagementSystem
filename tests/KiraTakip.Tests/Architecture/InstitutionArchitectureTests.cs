using System.Text.RegularExpressions;
using KiraTakip.Institutions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

public class InstitutionArchitectureTests
{
    [Theory]
    [InlineData(InstitutionCodes.EgeTeknopark, InstitutionCategory.Private)]
    [InlineData(InstitutionCodes.EgeUniversitesi, InstitutionCategory.Public)]
    public void AddInstitutionModule_KnownCode_RegistersSingletonProfile(string code, InstitutionCategory category)
    {
        var services = new ServiceCollection();
        services.AddInstitutionModule(Configuration(code));

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(InstitutionProfile));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.Equal(new InstitutionProfile(code, category), provider.GetRequiredService<InstitutionProfile>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("egeteknopark")]
    [InlineData("Bilinmeyen")]
    public void AddInstitutionModule_UnknownCode_Throws(string? code)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddInstitutionModule(Configuration(code)));

        Assert.Contains("Institution:Code", exception.Message);
    }

    [Fact]
    public void InstitutionNames_AppearOnlyInInstitutionsFolder()
    {
        var root = FindRepositoryRoot();
        var names = new Regex($"{InstitutionCodes.EgeTeknopark}|{InstitutionCodes.EgeUniversitesi}");

        var offenders = new[] { "src", "tools" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            .Select(path => (Path: path, Relative: Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/')))
            .Where(file => !file.Relative.Contains("/bin/")
                && !file.Relative.Contains("/obj/")
                && !file.Relative.StartsWith("src/KiraTakip.Application/Institutions/")
                && names.IsMatch(File.ReadAllText(file.Path)))
            .Select(file => file.Relative)
            .ToList();

        Assert.Empty(offenders);
    }

    private static IConfiguration Configuration(string? code)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Institution:Code"] = code })
            .Build();

    private static string FindRepositoryRoot()
    {
        foreach (var startPath in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(startPath);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "src", "KiraTakip.Web")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("Depo kök klasörü bulunamadı.");
    }
}
