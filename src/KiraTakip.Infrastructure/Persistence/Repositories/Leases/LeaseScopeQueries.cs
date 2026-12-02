using System.Linq.Expressions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;

namespace KiraTakip.Repositories.Leases;

// Sözleşme görünürlüğünün tek ifadesi (K32/K47): sözleşmeyi, faturasını ve ödemesini yalnız silinmemiş
// TÜM alanları kapsamda olan görür. Alansız sözleşme yalnız global erişimliye görünür (fail-closed).
internal static class LeaseScopeQueries
{
    public static Expression<Func<Lease, bool>> AllAreasInScope(SpaceAccessScope scope)
    {
        var roots = scope.RootPaths.ToList();
        return lease => lease.Areas.Any()
            && !lease.Areas.Any(area => !roots.Any(root => area.Space.Path.StartsWith(root)));
    }

    // Tenant düzeyi görünürlük (S1) için: alanlardan EN AZ BİRİ kapsamdaysa.
    public static Expression<Func<Lease, bool>> AnyAreaInScope(SpaceAccessScope scope)
    {
        var roots = scope.RootPaths.ToList();
        return lease => lease.Areas.Any(area => roots.Any(root => area.Space.Path.StartsWith(root)));
    }

    public static IQueryable<Lease> ApplyAllAreasScope(IQueryable<Lease> query, SpaceAccessScope scope)
        => scope.HasGlobalAccess ? query : query.Where(AllAreasInScope(scope));

    public static IQueryable<Lease> ApplyAnyAreaScope(IQueryable<Lease> query, SpaceAccessScope scope)
        => scope.HasGlobalAccess ? query : query.Where(AnyAreaInScope(scope));
}
