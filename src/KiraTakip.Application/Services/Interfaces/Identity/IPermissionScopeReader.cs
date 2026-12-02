using KiraTakip.Models.Dtos;

namespace KiraTakip.Services.Interfaces.Identity;

public interface IPermissionScopeReader
{
    bool GlobalAccess { get; }
    SpaceAccessScope SpaceScope { get; }
    bool IsSpaceInScope(string spacePath);
    bool AreAllSpacesInScope(IReadOnlyCollection<string> spacePaths);
}
