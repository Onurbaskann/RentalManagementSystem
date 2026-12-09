using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;

namespace KiraTakip.Services.Interfaces.Spaces;

public interface ISpaceScopeService
{
    Task<SpaceAccessScope> BuildAsync(BuildTargetSpaceScopeInput input, CancellationToken ct = default);
}
