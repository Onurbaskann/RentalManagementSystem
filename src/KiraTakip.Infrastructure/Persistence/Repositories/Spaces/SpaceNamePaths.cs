using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Spaces;

// Kimlik yolundan ("/1/5/") okunur ad yolu ("Bina A / Kat 1 / Salon") üretir.
internal static class SpaceNamePaths
{
    public const string Separator = " / ";

    public static async Task<IReadOnlyDictionary<int, string>> LoadAncestorNamesAsync(
        ApplicationDbContext ctx,
        IEnumerable<string> paths)
    {
        var ids = paths
            .SelectMany(SpaceTreePolicy.GetAncestorIds)
            .Distinct()
            .ToList();
        if (ids.Count == 0) return new Dictionary<int, string>();

        return await ctx.Spaces.AsNoTracking()
            .Where(space => ids.Contains(space.Id))
            .ToDictionaryAsync(space => space.Id, space => space.Name);
    }

    public static string Build(string path, string ownName, IReadOnlyDictionary<int, string> ancestorNames)
        => string.Join(
            Separator,
            SpaceTreePolicy.GetAncestorIds(path)
                .Where(ancestorNames.ContainsKey)
                .Select(id => ancestorNames[id])
                .Append(ownName));
}
