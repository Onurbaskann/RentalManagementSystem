using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Services.Spaces;

public class SpaceScopeService(ISpaceRepository spaces) : ISpaceScopeService
{
    public async Task<SpaceAccessScope> BuildAsync(BuildTargetSpaceScopeInput input, CancellationToken ct = default)
    {
        if (input.TargetHasGlobalAccess || input.TargetSpaceIds.Count == 0)
            return new SpaceAccessScope(input.TargetHasGlobalAccess, []);

        var paths = (await spaces.GetPathsAsync(input.TargetSpaceIds, ct)).Distinct(StringComparer.Ordinal).ToList();
        var roots = paths
            .Where(p => !paths.Any(o => o != p && SpaceTreePolicy.IsAncestorOrSelf(o, p)))
            .ToList();
        return new SpaceAccessScope(false, roots);
    }
}
