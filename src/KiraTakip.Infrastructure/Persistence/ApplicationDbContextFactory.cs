using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Models.Settings;

namespace KiraTakip.Data;

public sealed class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var workingDirectory = Directory.GetCurrentDirectory();
        var currentDir = new DirectoryInfo(workingDirectory);
        string? projectDirectory = null;
        while (currentDir != null)
        {
            if (File.Exists(Path.Combine(currentDir.FullName, "appsettings.json")))
            {
                projectDirectory = currentDir.FullName;
                break;
            }
            if (Directory.Exists(Path.Combine(currentDir.FullName, "KiraTakip")) &&
                File.Exists(Path.Combine(currentDir.FullName, "KiraTakip", "appsettings.json")))
            {
                projectDirectory = Path.Combine(currentDir.FullName, "KiraTakip");
                break;
            }
            currentDir = currentDir.Parent;
        }
        projectDirectory ??= workingDirectory;

        var configuration = new ConfigurationBuilder()
            .SetBasePath(projectDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DefaultConnection bulunamadı.");
        BranchDatabaseGuard.EnsureDevelopmentDatabase(connectionString);

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new ApplicationDbContext(
            options,
            new HttpContextAccessor(),
            new DesignTimeCurrentUserContext(),
            new DesignTimeBusinessClock());
    }

    private sealed class DesignTimeBusinessClock : IBusinessClock
    {
        public TimeZoneInfo TimeZone => BusinessTimeZone.Resolve(null);
        public DateTime Now => ToBusinessTime(TimeProvider.System.GetUtcNow().UtcDateTime);
        public DateTime Today => Now.Date;
        public DateTime ToBusinessTime(DateTime utc)
            => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone), DateTimeKind.Unspecified);
    }

    private sealed class DesignTimeCurrentUserContext : ICurrentUserContext
    {
        public string? UserId => null;
        public UserType? UserType => null;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
    }
}
