using System.Text.RegularExpressions;

namespace KiraTakip.Tests;

/// <summary>
/// Kilit protokolü (spec §6.1): kiracı ön tahsis kilidi her zaman kök kilidinden önce alınır (yükseltme yok).
/// Kaynak metin taraması; sıra bozulursa kilitlenme riski doğar.
/// </summary>
public class LockOrderArchitectureTests
{
    private const string TenantLock = "AcquireTenantPreAllocationLockAsync(";
    private const string RootLock = "AcquireRootLockAsync(";

    [Fact]
    public void EveryMethodTakingTenantLock_TakesItBeforeAnyRootLock()
    {
        var root = FindApplicationRoot();
        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(path => File.ReadAllText(path).Contains(TenantLock))
            .ToList();
        Assert.NotEmpty(files);

        var checkedMethods = 0;
        var violations = new List<string>();
        foreach (var path in files)
        {
            foreach (var (name, body) in Methods(File.ReadAllLines(path)))
            {
                var tenants = AllIndexesOf(body, TenantLock);
                if (tenants.Count == 0)
                    continue;

                checkedMethods++;
                var roots = AllIndexesOf(body, RootLock);
                if (roots.Count > 0 && tenants[^1] > roots[0])
                    violations.Add($"{Path.GetRelativePath(root, path)}: {name}");
            }
        }

        Assert.True(checkedMethods >= 4, $"Beklenenden az kiracı kilidi çağrı yeri bulundu: {checkedMethods}.");
        Assert.Empty(violations);
    }

    [Fact]
    public void LeaseApplicationRules_PlaceAsync_AcquiresTenantLockBeforeRootLock()
    {
        var path = Path.Combine(FindApplicationRoot(), "Services", "Leases", "LeaseApplicationRules.cs");
        var place = Methods(File.ReadAllLines(path)).Single(m => m.Name.Contains("PlaceAsync("));

        var tenant = AllIndexesOf(place.Body, TenantLock);
        var root = AllIndexesOf(place.Body, RootLock);
        Assert.NotEmpty(tenant);
        Assert.NotEmpty(root);
        Assert.True(tenant[^1] < root[0], "PlaceAsync'te kiracı kilidi kök kilidinden önce gelmeli.");
    }

    private const string RoutingLock = "AcquirePaymentRoutingLockAsync(";

    [Theory]
    [InlineData("UpsertAsync(")]
    [InlineData("DeactivateOverrideAsync(")]
    public void PaymentRoutingWrites_TakeExclusiveRoutingLockFirstAndNoOtherLock(string method)
    {
        var path = Path.Combine(FindApplicationRoot(), "Services", "Payments", "PaymentStoreRoutingService.cs");
        var body = Methods(File.ReadAllLines(path)).Single(m => m.Name.Contains($"Task {method}")).Body;

        var lockIndex = AllIndexesOf(body, $"{RoutingLock}SpaceLockMode.Exclusive").Single();
        Assert.True(lockIndex < body.IndexOf("routingRepository.", StringComparison.Ordinal) || !body.Contains("routingRepository."));
        Assert.True(lockIndex < body.IndexOf("businessRules.", StringComparison.Ordinal));
        Assert.DoesNotContain(RootLock, body);
        Assert.DoesNotContain(TenantLock, body);
    }

    [Theory]
    [InlineData("LeaseApplicationRules.cs", "Task ActivateAsync(", "rateFreezeService.EnsurePaymentStoresAsync(")]
    [InlineData("LeaseApplicationRules.cs", "ApplyExtensionRatesAsync(", "rateFreezeService.ApplyExtensionAsync(")]
    [InlineData("LeaseApplicationRules.cs", "ApplyRegenerationRatesAsync(", "rateFreezeService.ApplyRegenerationAsync(")]
    public void StoreChecks_TakeSharedRoutingLockBeforeTheCheck(string file, string method, string check)
    {
        var path = Path.Combine(FindApplicationRoot(), "Services", "Leases", file);
        var body = Methods(File.ReadAllLines(path)).Single(m => m.Name.Contains(method)).Body;

        var shared = AllIndexesOf(body, $"{RoutingLock}SpaceLockMode.Shared");
        Assert.Single(shared);
        Assert.True(shared[0] < body.IndexOf(check, StringComparison.Ordinal));
        Assert.DoesNotContain(RootLock, body);
    }

    [Theory]
    [InlineData("LeaseService.cs", "Task ApproveAsync(", "LockLeaseRootsAsync(", "rules.ActivateAsync(")]
    [InlineData("LeaseService.cs", "Task ExtendAsync(", "LockLeaseRootsAsync(", "rules.ApplyExtensionRatesAsync(")]
    [InlineData("LeaseService.cs", "Task RegenerateAsync(", "LockLeaseRootsAsync(", "rules.ApplyRegenerationRatesAsync(")]
    [InlineData("LeaseGroupService.cs", "Task ApproveGroupAsync(", "LockGroupRootsAsync(", "rules.ActivateAsync(")]
    [InlineData("LeaseGroupService.cs", "Task ExtendGroupAsync(", "LockGroupRootsAsync(", "rules.ApplyExtensionRatesAsync(")]
    public void RootLocksPrecedeRoutingSharedLockingCalls(string file, string method, string rootLock, string call)
    {
        var path = Path.Combine(FindApplicationRoot(), "Services", "Leases", file);
        var body = Methods(File.ReadAllLines(path)).Single(m => m.Name.Contains(method)).Body;

        var root = body.IndexOf(rootLock, StringComparison.Ordinal);
        var callIndex = body.IndexOf(call, StringComparison.Ordinal);
        Assert.True(root >= 0 && callIndex >= 0 && root < callIndex);
    }

    private static readonly Regex MemberStart = new(
        @"^ {4}(public|private|protected|internal)\b[^=;]*\(", RegexOptions.Compiled);

    private static IEnumerable<(string Name, string Body)> Methods(string[] lines)
    {
        var starts = Enumerable.Range(0, lines.Length).Where(i => MemberStart.IsMatch(lines[i])).ToList();
        for (var i = 0; i < starts.Count; i++)
        {
            var end = i + 1 < starts.Count ? starts[i + 1] : lines.Length;
            yield return (lines[starts[i]].Trim(), string.Join(Environment.NewLine, lines[starts[i]..end]));
        }
    }

    private static List<int> AllIndexesOf(string text, string token)
    {
        var result = new List<int>();
        var index = text.IndexOf(token, StringComparison.Ordinal);
        while (index >= 0)
        {
            result.Add(index);
            index = text.IndexOf(token, index + 1, StringComparison.Ordinal);
        }

        return result;
    }

    private static string FindApplicationRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "src", "KiraTakip.Application");
                if (Directory.Exists(candidate))
                    return candidate;
                directory = directory.Parent;
            }
        }

        throw new DirectoryNotFoundException("src/KiraTakip.Application bulunamadı.");
    }
}
