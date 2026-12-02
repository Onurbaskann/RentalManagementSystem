using System.Reflection;
using System.Text.RegularExpressions;
using KiraTakip.Models.Dtos;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Reservations;
using KiraTakip.Services.Spaces;
using KiraTakip.Web.Authorization;
using KiraTakip.Web.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Hosting;

namespace KiraTakip.Tests;

public class PermissionScopeArchitectureTests
{
    private static readonly Assembly ApplicationAssembly = typeof(IPermissionScopeReader).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(PermissionScopeCacheService).Assembly;
    private static readonly Assembly WebAssembly = typeof(HomeController).Assembly;

    private static readonly Type[] ScopeTypes =
    [
        typeof(IPermissionScopeReader),
        typeof(IPermissionScopeInitializer),
        typeof(IPermissionScopeCache),
        typeof(PermissionScopeContext)
    ];

    private static readonly string WebRoot = FindWebRoot();

    private static IEnumerable<Type> WebUiTypes()
        => WebAssembly.GetTypes().Where(t =>
            typeof(ControllerBase).IsAssignableFrom(t)
            || typeof(ViewComponent).IsAssignableFrom(t)
            || typeof(TagHelper).IsAssignableFrom(t));

    private static IEnumerable<Type> DependencyTypes(Type type)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        foreach (var constructor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            foreach (var parameter in constructor.GetParameters())
                yield return parameter.ParameterType;
        foreach (var field in type.GetFields(all))
            yield return field.FieldType;
        foreach (var property in type.GetProperties(all))
            yield return property.PropertyType;
        foreach (var method in type.GetMethods(all))
            foreach (var parameter in method.GetParameters())
                yield return parameter.ParameterType;
    }

    [Fact]
    public void ControllersViewComponentsAndTagHelpers_DoNotDependOnScopeTypes()
    {
        var offenders = WebUiTypes()
            .Where(t => DependencyTypes(t).Any(d => ScopeTypes.Contains(d)))
            .Select(t => t.FullName)
            .ToList();

        Assert.NotEmpty(WebUiTypes());
        Assert.Empty(offenders);
    }

    [Fact]
    public void ControllerAndViewSources_DoNotReferenceScopeTypes()
    {
        var files = Directory.EnumerateFiles(Path.Combine(WebRoot, "Controllers"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(WebRoot, "Views"), "*.cshtml", SearchOption.AllDirectories))
            .ToList();
        var pattern = new Regex(@"IPermissionScope(Reader|Initializer|Cache)|PermissionScopeContext");

        var offenders = files.Where(f => pattern.IsMatch(File.ReadAllText(f))).ToList();

        Assert.NotEmpty(files);
        Assert.Empty(offenders);
    }

    [Fact]
    public void ScopeInitializer_IsTakenOnlyByActionFilter()
    {
        var initializerTypes = new[] { typeof(IPermissionScopeInitializer), typeof(PermissionScopeContext) };
        var offenders = new[] { ApplicationAssembly, InfrastructureAssembly, WebAssembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t != typeof(PermissionScopeContext) && t != typeof(YetkiKapsamiActionFilter))
            .Where(t => t.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SelectMany(c => c.GetParameters())
                .Any(p => initializerTypes.Contains(p.ParameterType)))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
        Assert.Contains(typeof(YetkiKapsamiActionFilter).GetConstructors().Single().GetParameters(),
            p => p.ParameterType == typeof(IPermissionScopeInitializer));
    }

    [Fact]
    public void Controllers_DoNotCallInternalCoreMethods()
    {
        var pattern = new Regex(@"\b\w+Core\w*Async\s*\(");
        var offenders = Directory.EnumerateFiles(Path.Combine(WebRoot, "Controllers"), "*.cs", SearchOption.AllDirectories)
            .Where(f => pattern.IsMatch(File.ReadAllText(f)))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void ServiceInterfaces_OnlyKnownInternalCoreMethodIsExposed()
    {
        var coreMethods = ApplicationAssembly.GetTypes()
            .Where(t => t.IsInterface && t.Name.EndsWith("Service"))
            .SelectMany(t => t.GetMethods().Select(m => $"{t.Name}.{m.Name}"))
            .Where(name => Regex.IsMatch(name, @"Core\w*Async$"))
            .ToList();

        Assert.Equal(
            [$"{nameof(IChargeGenerationService)}.{nameof(IChargeGenerationService.ComposeLineItemsCoreAsync)}"],
            coreMethods);
    }

    [Fact]
    public void RepositoryInterfaces_HaveNoNullableSpaceAccessScopeParameter()
    {
        var context = new NullabilityInfoContext();
        var repositories = ApplicationAssembly.GetTypes()
            .Where(t => t.IsInterface && t.Name.EndsWith("Repository"))
            .ToList();

        var offenders = repositories
            .SelectMany(t => t.GetMethods().Select(m => (Type: t, Method: m)))
            .SelectMany(x => x.Method.GetParameters()
                .Where(p => p.ParameterType == typeof(SpaceAccessScope))
                .Where(p => context.Create(p).WriteState == NullabilityState.Nullable || p.HasDefaultValue)
                .Select(p => $"{x.Type.Name}.{x.Method.Name}({p.Name})"))
            .ToList();

        Assert.NotEmpty(repositories);
        Assert.Empty(offenders);
    }

    [Fact]
    public void Repositories_DoNotTakeScopeReaderOrCache()
    {
        var repositories = new[] { ApplicationAssembly, InfrastructureAssembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract && t.Name.EndsWith("Repository"))
            .ToList();
        Assert.NotEmpty(repositories);

        var offenders = repositories
            .Where(t => DependencyTypes(t).Any(d => ScopeTypes.Contains(d)))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void SkipPermissionScope_IsAllowedOnlyOnHomeControllerError()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        var usages = new List<string>();
        foreach (var type in WebAssembly.GetTypes())
        {
            if (type.GetCustomAttribute<SkipPermissionScopeAttribute>() != null)
                usages.Add(type.Name);
            foreach (var method in type.GetMethods(all))
                if (method.GetCustomAttribute<SkipPermissionScopeAttribute>() != null)
                    usages.Add($"{type.Name}.{method.Name}");
        }

        Assert.Equal([$"{nameof(HomeController)}.{nameof(HomeController.Error)}"], usages);
    }

    [Fact]
    public void BackgroundJobsAndSeed_DoNotDependOnScopeTypes()
    {
        var hosted = WebAssembly.GetTypes()
            .Where(t => typeof(IHostedService).IsAssignableFrom(t) && !t.IsAbstract)
            .ToList();
        var seed = InfrastructureAssembly.GetTypes()
            .Where(t => t.Namespace == "KiraTakip.Infrastructure.Seeding")
            .ToList();
        var internalOperations = new[] { typeof(LeaseExpirationService), typeof(ReservationCompletionService), typeof(PreAllocationExpirationService), typeof(KiraTakip.Services.Spaces.SpaceOccupancyService) };

        Assert.NotEmpty(hosted);
        Assert.NotEmpty(seed);

        var offenders = hosted.Concat(seed).Concat(internalOperations)
            .Where(t => DependencyTypes(t).Any(d => ScopeTypes.Contains(d)))
            .Select(t => t.FullName)
            .ToList();

        Assert.Empty(offenders);
    }

    private static string FindWebRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "KiraTakip.Web");
                if (Directory.Exists(Path.Combine(candidate, "Controllers")))
                    return candidate;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("src/KiraTakip.Web bulunamadı.");
    }
}
