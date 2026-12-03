using KiraTakip.Data;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.ExcelAktarim;

public sealed record ApplyCounts(int Spaces, int Addresses, int Histories, int Tenants, int Categories, int SpaceTypes, int TenantUsers);

public static class DbInspector
{
    public static async Task<DbSnapshot> InspectAsync(ApplicationDbContext ctx, CancellationToken ct = default)
    {
        var snapshot = new DbSnapshot();
        try
        {
            foreach (var code in await ctx.SpaceTypes.IgnoreQueryFilters().Select(t => t.Code).ToListAsync(ct))
                snapshot.SpaceTypeCodes.Add(code);

            var categories = await ctx.Kategoriler.IgnoreQueryFilters()
                .Where(c => c.Type == CategoryType.Tenant)
                .Select(c => new { c.Code, c.Name })
                .ToListAsync(ct);
            snapshot.TenantCategories.AddRange(categories.Select(c => (c.Code, c.Name)));
            snapshot.SpaceCount = await ctx.Spaces.IgnoreQueryFilters().CountAsync(ct);
            snapshot.TenantCount = await ctx.Tenants.IgnoreQueryFilters().CountAsync(ct);
        }
        catch (Exception ex)
        {
            snapshot.Error = ex.GetType().Name;
        }

        return snapshot;
    }
}
