using KiraTakip.Models.Dtos;
using KiraTakip.Services.Interfaces.Identity;

namespace KiraTakip.Services.Identity;

public class PermissionScopeContext : IPermissionScopeReader, IPermissionScopeInitializer
{
    private SpaceAccessScope? _spaceScope;
    private bool _globalAccess;

    public string? InitializedUserId { get; private set; }

    public bool GlobalAccess
    {
        get
        {
            EnsureInitialized();
            return _globalAccess;
        }
    }

    public SpaceAccessScope SpaceScope
    {
        get
        {
            EnsureInitialized();
            return _spaceScope!;
        }
    }

    public bool IsSpaceInScope(string spacePath) => SpaceScope.Includes(spacePath);

    public bool AreAllSpacesInScope(IReadOnlyCollection<string> spacePaths)
        => GlobalAccess || (spacePaths.Count > 0 && spacePaths.All(SpaceScope.Includes));

    public void InitializeUser(string userId, UserScopeDto dto)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(dto);
        if (InitializedUserId != null)
            throw new InvalidOperationException("Yetki kapsamı bu istekte zaten başlatılmış.");

        _globalAccess = dto.GlobalAccess;
        _spaceScope = new SpaceAccessScope(dto.GlobalAccess, dto.SpaceRootPaths);
        InitializedUserId = userId;
    }

    private void EnsureInitialized()
    {
        if (InitializedUserId == null)
            throw new InvalidOperationException("Yetki kapsamı bu istekte başlatılmadı.");
    }
}
