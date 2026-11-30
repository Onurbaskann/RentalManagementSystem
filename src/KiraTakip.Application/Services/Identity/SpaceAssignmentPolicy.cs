using KiraTakip.Models.Dtos;

namespace KiraTakip.Services.Identity;

/// <summary>
/// Kullanıcıya alan kapsamı atama kuralları (S2/D1/D4). Kapsam karşılaştırması
/// <see cref="SpaceAccessScope.Includes"/> ve kök yoluna dayanır; aynı kapsamın farklı yazımı
/// (ör. ata + çocuk seçimi ile yalnız ata) "içinde" sayılır.
/// </summary>
public static class SpaceAssignmentPolicy
{
    /// <summary>Hedef kullanıcının kapsamı, işlemi yapanın kapsamının içinde mi.</summary>
    public static bool IsWithin(SpaceAccessScope actor, SpaceAccessScope target)
        => actor.HasGlobalAccess
            || (!target.HasGlobalAccess && target.RootPaths.All(actor.Includes));

    /// <summary>
    /// Eski atamalardan, işlemi yapanın göremediği (kapsam dışı ya da yolu çözülemeyen) olanlar;
    /// düzenlemede silinmez, forma gelmese de korunur. Global yapan için boştur.
    /// </summary>
    public static HashSet<int> GetPreservedIds(
        SpaceAccessScope actor,
        IEnumerable<int> previousSpaceIds,
        IReadOnlyDictionary<int, string> pathById)
    {
        if (actor.HasGlobalAccess)
            return [];

        return previousSpaceIds
            .Where(id => !pathById.TryGetValue(id, out var path) || !actor.Includes(path))
            .ToHashSet();
    }
}
