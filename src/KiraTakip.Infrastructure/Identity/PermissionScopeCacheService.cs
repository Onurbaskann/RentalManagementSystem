using Microsoft.Extensions.DependencyInjection;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Spaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace KiraTakip.Services.Identity;

public class PermissionScopeCacheService(
    IMemoryCache cache,
    IServiceScopeFactory scopeFactory) : IPermissionScopeCache
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(30);
    private readonly object[] _lockStripes = Enumerable.Range(0, 128).Select(_ => new object()).ToArray();
    private CancellationTokenSource _resetToken = new();
    private long _globalGeneration;

    public async Task<UserScopeDto> GetAsync(string userId)
    {
        var cacheKey = CacheKey(userId);
        if (cache.TryGetValue(cacheKey, out UserScopeDto? cached) && cached != null)
            return cached;

        Guid expectedVersion;
        long expectedGeneration;
        CancellationToken expectedResetToken;
        lock (GetLock(userId))
        {
            if (cache.TryGetValue(cacheKey, out cached) && cached != null)
                return cached;

            if (!cache.TryGetValue(VersionKey(userId), out expectedVersion))
            {
                expectedVersion = Guid.NewGuid();
                cache.Set(VersionKey(userId), expectedVersion, Ttl);
            }

            // Token generation ile aynı noktada alınır: sonradan InvalidateAll çağrılırsa bu token iptal olur
            // (eski girdi hemen düşer) ve generation kontrolü Set'i zaten engeller.
            expectedGeneration = Interlocked.Read(ref _globalGeneration);
            expectedResetToken = ReadResetToken();
        }

        using var scope = scopeFactory.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IApplicationUserRepository>();
        var permissionScopeRepository = scope.ServiceProvider
            .GetRequiredService<IUserPermissionScopeRepository>();
        var spaceScopeService = scope.ServiceProvider.GetRequiredService<ISpaceScopeService>();
        var user = await userRepository.GetScopeAccountAsync(userId);
        if (user == null)
            return new UserScopeDto { GlobalAccess = false };

        var spaceIds = user.HasGlobalAccess
            ? []
            : await permissionScopeRepository.GetScopeIdsAsync(userId, ScopeType.Space);
        var spaceScope = await spaceScopeService.BuildAsync(new BuildTargetSpaceScopeInput(user.HasGlobalAccess, spaceIds));
        var dto = new UserScopeDto
        {
            GlobalAccess = spaceScope.HasGlobalAccess,
            SpaceRootPaths = spaceScope.RootPaths
        };

        lock (GetLock(userId))
        {
            if (cache.TryGetValue(VersionKey(userId), out Guid currentVersion)
                && currentVersion == expectedVersion
                && Interlocked.Read(ref _globalGeneration) == expectedGeneration)
            {
                cache.Set(
                    cacheKey,
                    dto,
                    new MemoryCacheEntryOptions()
                        .SetAbsoluteExpiration(Ttl)
                        .AddExpirationToken(new CancellationChangeToken(expectedResetToken)));
            }
        }

        return dto;
    }

    public void Invalidate(string userId)
    {
        lock (GetLock(userId))
        {
            cache.Remove(CacheKey(userId));
            cache.Set(VersionKey(userId), Guid.NewGuid(), Ttl);
        }
    }

    public void InvalidateMany(IEnumerable<string> userIds)
    {
        foreach (var userId in userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal))
            Invalidate(userId);
    }

    public void InvalidateAll()
    {
        Interlocked.Increment(ref _globalGeneration);
        var previous = Interlocked.Exchange(ref _resetToken, new CancellationTokenSource());
        previous.Cancel();
        previous.Dispose();
    }

    // InvalidateAll eski kaynağı dispose edebilir; yeni kaynak önce yerleştirildiği için tekrar denemek yeter.
    private CancellationToken ReadResetToken()
    {
        while (true)
        {
            try
            {
                return Volatile.Read(ref _resetToken).Token;
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private object GetLock(string userId)
    {
        var hash = (uint)StringComparer.Ordinal.GetHashCode(userId);
        return _lockStripes[hash % _lockStripes.Length];
    }

    private static string CacheKey(string userId) => $"YetkiKapsami_{userId}";
    private static string VersionKey(string userId) => $"YetkiKapsami_Ver_{userId}";
}
