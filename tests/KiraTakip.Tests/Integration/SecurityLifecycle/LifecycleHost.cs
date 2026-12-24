using KiraTakip.Application.DependencyInjection;
using KiraTakip.Data;
using KiraTakip.Infrastructure.DependencyInjection;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Institutions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Web.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace KiraTakip.Tests.Integration.SecurityLifecycle;

internal sealed class NoOpRazorRenderer : IRazorViewToStringRenderer
{
    public Task<string> RenderAsync<TModel>(string viewName, TModel model) => Task.FromResult(string.Empty);
}

internal sealed class RecordingScopeCache(IPermissionScopeCache inner) : IPermissionScopeCache
{
    private readonly object _gate = new();
    private readonly List<string> _invalidated = [];
    private int _invalidateAll;

    public IReadOnlyList<string> Invalidated
    {
        get
        {
            lock (_gate)
                return [.. _invalidated];
        }
    }

    public int InvalidateAllCount => Volatile.Read(ref _invalidateAll);

    public Task<UserScopeDto> GetAsync(string userId) => inner.GetAsync(userId);

    public void Invalidate(string userId)
    {
        lock (_gate)
            _invalidated.Add(userId);
        inner.Invalidate(userId);
    }

    public void InvalidateMany(IEnumerable<string> userIds)
    {
        var ids = userIds.ToList();
        lock (_gate)
            _invalidated.AddRange(ids);
        inner.InvalidateMany(ids);
    }

    public void InvalidateAll()
    {
        Interlocked.Increment(ref _invalidateAll);
        inner.InvalidateAll();
    }
}

/// <summary>
/// Üretim DI modülleriyle kurulan sağlayıcı. Tek fark: singleton kapsam cache'i gerçek servisi saran kayıt
/// tutucudur; geri kalan her şey (invalidator, transaction state, interceptor, transaction proxy) üretim kaydıdır.
/// </summary>
internal sealed class LifecycleHost : IDisposable
{
    private LifecycleHost(ServiceProvider provider, RecordingScopeCache cache)
    {
        Provider = provider;
        Cache = cache;
    }

    public ServiceProvider Provider { get; }
    public RecordingScopeCache Cache { get; }

    public static LifecycleHost Create(DatabaseFixture fixture, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Institution:Code"] = InstitutionCodes.EgeTeknopark,
                ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString,
                ["SecureToken:Secret"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddInfrastructureModule(configuration);
        services.AddIdentityModule();
        services.AddRepositoryModule();
        services.AddApplicationModule();
        services.AddValidationModule();
        services.AddWebModule(configuration);
        services.AddInstitutionModule(configuration);
        services.AddTransactionalProxies();
        services.Replace(ServiceDescriptor.Scoped<IRazorViewToStringRenderer, NoOpRazorRenderer>());
        services.AddSingleton(sp => new RecordingScopeCache(
            new PermissionScopeCacheService(
                sp.GetRequiredService<IMemoryCache>(),
                sp.GetRequiredService<IServiceScopeFactory>())));
        services.Replace(ServiceDescriptor.Singleton<IPermissionScopeCache>(
            sp => sp.GetRequiredService<RecordingScopeCache>()));
        configure?.Invoke(services);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        return new LifecycleHost(provider, provider.GetRequiredService<RecordingScopeCache>());
    }

    public IServiceScope NewScope(string? initializeAsGlobalUserId = null)
    {
        var scope = Provider.CreateScope();
        if (initializeAsGlobalUserId != null)
        {
            scope.ServiceProvider.GetRequiredService<IPermissionScopeInitializer>()
                .InitializeUser(initializeAsGlobalUserId, new UserScopeDto { GlobalAccess = true });
        }

        return scope;
    }

    public void Dispose() => Provider.Dispose();
}

/// <summary>
/// Gerçekten commit edilen test verisinin izlenmesi ve test sonunda silinmesi. Transaction + rollback ile
/// çalışamayan (commit sonrası davranışı sınayan) testlerde kullanılır.
/// </summary>
internal sealed class LifecycleTrash
{
    private readonly DateTime _startedUtc = DateTime.UtcNow.AddSeconds(-5);
    private long _auditWatermark = long.MaxValue;
    private readonly List<Exception> _cleanupErrors = [];

    public List<string> UserIds { get; } = [];
    public List<string> UserEmails { get; } = [];
    public List<int> RoleIds { get; } = [];
    public List<int> SpaceIds { get; } = [];
    public List<int> ScopeIds { get; } = [];
    public List<int> SpaceTypeIds { get; } = [];
    public List<int> InvitationIds { get; } = [];
    public List<int> TenantIds { get; } = [];
    public List<int> DocumentTypeIds { get; } = [];

    public async Task MarkAsync(DatabaseFixture fixture)
    {
        await using var ctx = fixture.CreateContext();
        _auditWatermark = await ctx.AuditLogs.MaxAsync(a => (long?)a.Id) ?? 0L;
    }

    public async Task CleanupAsync(DatabaseFixture fixture)
    {
        await using var ctx = fixture.CreateContext();
        var emails = UserEmails.ToList();
        UserIds.AddRange(await ctx.Users
            .Where(u => u.Email != null && emails.Contains(u.Email))
            .Select(u => u.Id)
            .ToListAsync());
        var userIds = UserIds.Distinct().ToList();
        var categoryIds = TenantIds.Count == 0 ? [] : await TestTenantCategory.IdsOfAsync(ctx, TenantIds);

        var userRoleIds = (await ctx.UserRoller.IgnoreQueryFilters()
            .Where(r => userIds.Contains(r.UserId) || RoleIds.Contains(r.RoleId))
            .Select(r => r.Id).ToListAsync()).Select(id => id.ToString()).ToList();
        var scopeRowIds = (await ctx.KullaniciYetkiKapsamlari.IgnoreQueryFilters()
            .Where(s => userIds.Contains(s.UserId) || SpaceIds.Contains(s.ScopeId))
            .Select(s => s.Id).ToListAsync()).Concat(ScopeIds).Select(id => id.ToString()).ToList();
        var permissionIds = (await ctx.UserPermissions.IgnoreQueryFilters()
            .Where(p => userIds.Contains(p.UserId))
            .Select(p => p.Id).ToListAsync()).Select(id => id.ToString()).ToList();
        var historyIds = (await ctx.SpaceHistories.IgnoreQueryFilters()
            .Where(h => SpaceIds.Contains(h.SpaceId))
            .Select(h => h.Id).ToListAsync()).Select(id => id.ToString()).ToList();
        var roleIdStrings = RoleIds.Select(id => id.ToString()).ToList();
        var invitationIdStrings = InvitationIds.Select(id => id.ToString()).ToList();
        var spaceIdStrings = SpaceIds.Select(id => id.ToString()).ToList();
        var tenantIdStrings = TenantIds.Select(id => id.ToString()).ToList();
        var watermark = _auditWatermark;
        await Step(() => ctx.AuditLogs
            .Where(a => a.Id > watermark && a.EntityId != null
                && ((a.UserId != null && userIds.Contains(a.UserId))
                    || (a.EntityType == nameof(ApplicationUser) && userIds.Contains(a.EntityId))
                    || (a.EntityType == nameof(Role) && roleIdStrings.Contains(a.EntityId))
                    || (a.EntityType == nameof(Invitation) && invitationIdStrings.Contains(a.EntityId))
                    || (a.EntityType == nameof(Space) && spaceIdStrings.Contains(a.EntityId))
                    || (a.EntityType == nameof(Tenant) && tenantIdStrings.Contains(a.EntityId))
                    || (a.EntityType == nameof(UserRole) && userRoleIds.Contains(a.EntityId))
                    || (a.EntityType == nameof(UserPermission) && permissionIds.Contains(a.EntityId))
                    || (a.EntityType == nameof(UserPermissionScope) && scopeRowIds.Contains(a.EntityId))
                    || (a.EntityType == nameof(SpaceHistory) && historyIds.Contains(a.EntityId))))
            .ExecuteDeleteAsync());
        await Step(() => ctx.KullaniciYetkiKapsamlari.IgnoreQueryFilters()
            .Where(s => userIds.Contains(s.UserId) || SpaceIds.Contains(s.ScopeId)).ExecuteDeleteAsync());
        await Step(() => ctx.UserPermissions.IgnoreQueryFilters()
            .Where(p => userIds.Contains(p.UserId)).ExecuteDeleteAsync());
        await Step(() => ctx.UserRoller.IgnoreQueryFilters()
            .Where(r => userIds.Contains(r.UserId) || RoleIds.Contains(r.RoleId)).ExecuteDeleteAsync());
        await Step(() => ctx.Davetiyeler.IgnoreQueryFilters()
            .Where(i => InvitationIds.Contains(i.Id)).ExecuteDeleteAsync());
        await Step(() => ctx.RolPermissions.IgnoreQueryFilters()
            .Where(p => RoleIds.Contains(p.RoleId)).ExecuteDeleteAsync());
        await Step(() => ctx.Roller.IgnoreQueryFilters().Where(r => RoleIds.Contains(r.Id)).ExecuteDeleteAsync());
        await Step(() => ctx.SpaceHistories.IgnoreQueryFilters()
            .Where(h => SpaceIds.Contains(h.SpaceId)).ExecuteDeleteAsync());
        await Step(() => ctx.Spaces.IgnoreQueryFilters().Where(s => SpaceIds.Contains(s.Id)).ExecuteDeleteAsync());
        await Step(() => ctx.SpaceTypes.IgnoreQueryFilters()
            .Where(t => SpaceTypeIds.Contains(t.Id)).ExecuteDeleteAsync());
        await Step(() => ctx.DocumentTypes.IgnoreQueryFilters()
            .Where(t => DocumentTypeIds.Contains(t.Id)).ExecuteDeleteAsync());
        await Step(() => ctx.Users.Where(u => userIds.Contains(u.Id)).ExecuteDeleteAsync());
        await Step(() => ctx.Tenants.IgnoreQueryFilters().Where(t => TenantIds.Contains(t.Id)).ExecuteDeleteAsync());
        if (categoryIds.Count > 0)
            await Step(() => TestTenantCategory.DeleteAsync(ctx, categoryIds));
        if (_cleanupErrors.Count > 0)
            throw new AggregateException("Test verisi temizliği başarısız.", _cleanupErrors);
    }

    private async Task Step(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _cleanupErrors.Add(ex);
        }
    }
}

internal static class LifecycleData
{
    public static string NewSuffix() => Guid.NewGuid().ToString("N")[..8];

    public static ApplicationUser NewUser(string suffix, string label, bool globalAccess)
    {
        var email = $"{label}-{suffix}@lifecycle.test";
        return new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            AdSoyad = $"Yaşam Döngüsü {label} {suffix}",
            UserType = UserType.Internal,
            HasAccessToAllSpaces = globalAccess,
            IsActive = true,
            SecurityStamp = Guid.NewGuid().ToString("N")
        };
    }

    public static async Task<ApplicationUser> AddUserAsync(
        DatabaseFixture fixture, LifecycleTrash trash, string suffix, string label, bool globalAccess)
    {
        await using var ctx = fixture.CreateContext();
        var user = NewUser(suffix, label, globalAccess);
        trash.UserIds.Add(user.Id);
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();
        return user;
    }

    public static async Task<Role> AddInternalRoleAsync(DatabaseFixture fixture, LifecycleTrash trash, string suffix)
    {
        await using var ctx = fixture.CreateContext();
        var role = new Role
        {
            Name = $"Yaşam Döngüsü Rolü {suffix}",
            Description = "SecurityLifecycle testi",
            Scope = RoleScope.Internal,
            IsSystemRole = false,
            IsActive = true
        };
        ctx.Roller.Add(role);
        await ctx.SaveChangesAsync();
        trash.RoleIds.Add(role.Id);
        return role;
    }

    public static async Task<Space> AddRootSpaceAsync(DatabaseFixture fixture, LifecycleTrash trash, string name)
    {
        await using var ctx = fixture.CreateContext();
        var space = await SpaceTestSeed.AddRootAsync(ctx, name);
        trash.SpaceIds.Add(space.Id);
        trash.SpaceTypeIds.Add(space.SpaceTypeId);
        return space;
    }
}
