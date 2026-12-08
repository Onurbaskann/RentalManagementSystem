using System.Security.Claims;
using KiraTakip.Data;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Services.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace KiraTakip.ExcelAktarim;

public static class RepoLocator
{
    private const string SolutionFile = "KiraTakip.slnx";

    public static string? FindRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, SolutionFile)))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }

        return null;
    }

    public static bool IsInside(string root, string path)
    {
        var normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalizedPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }
}

public static class DbContextProvider
{
    public static IConfiguration LoadConfiguration()
    {
        var root = RepoLocator.FindRoot() ?? throw new InvalidOperationException("Repo kökü bulunamadı.");
        var settingsDirectory = Path.Combine(root, "src", "KiraTakip.Web");

        var configuration = new ConfigurationBuilder()
            .SetBasePath(settingsDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DefaultConnection bulunamadı.");
        BranchDatabaseGuard.EnsureDevelopmentDatabase(connectionString);
        return configuration;
    }

    public static ApplicationDbContext Create()
    {
        var connectionString = LoadConfiguration().GetConnectionString("DefaultConnection")!;

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, ImportConstants.AuditUser)],
            ImportConstants.AuditUser));
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } };

        return new ApplicationDbContext(options, accessor, new ToolUserContext(), CreateClock());
    }

    public static IBusinessClock CreateClock()
        => new BusinessClock(new ToolTimeProvider(), new ToolPolicyProvider());

    private sealed class ToolTimeProvider : TimeProvider;

    private sealed class ToolPolicyProvider : IOperationalPolicyProvider
    {
        public OperationalPolicySettings Current => new();
        public bool TryGetCurrent(out OperationalPolicySettings settings)
        {
            settings = new OperationalPolicySettings();
            return false;
        }

        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ToolUserContext : ICurrentUserContext
    {
        public string? UserId => null;
        public UserType? UserType => null;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
    }
}
