using KiraTakip.Data;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.ExcelAktarim;

public static class DomainCleaner
{
    public static async Task ClearAsync(ApplicationDbContext ctx, CancellationToken ct = default)
    {
        await ctx.KullaniciYetkiKapsamlari.IgnoreQueryFilters().ExecuteDeleteAsync(ct);

        await ctx.OnlinePaymentEvents.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.OnlinePaymentTransactions.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.PaymentMatches.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.PaymentAllocations.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.BankTransactions.IgnoreQueryFilters().ExecuteDeleteAsync(ct);

        await ctx.ChargeLineItemDetails.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.ChargeLineItems.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.Charges.IgnoreQueryFilters().ExecuteDeleteAsync(ct);

        await ctx.ReservationAttendees.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.Reservations.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.RezervasyonTarifeler.IgnoreQueryFilters().ExecuteDeleteAsync(ct);

        await ctx.PreAllocations.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.SozlesmeTarifeler.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.SozlesmeIncelemeGecmisleri.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.SozlesmeIslemGecmisleri.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.LeaseAreas.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.Leases.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.LeaseGroups.IgnoreQueryFilters().ExecuteUpdateAsync(g => g.SetProperty(x => x.PreviousGroupId, (int?)null), ct);
        await ctx.LeaseGroups.IgnoreQueryFilters().ExecuteDeleteAsync(ct);

        await ctx.PaymentStoreRoutings.IgnoreQueryFilters().Where(r => r.SpaceId != null).ExecuteDeleteAsync(ct);

        await ctx.SpaceRates.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.SpaceAttributeValues.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.SpaceAddresses.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.SpaceHistories.IgnoreQueryFilters().ExecuteDeleteAsync(ct);

        var maxDepth = await ctx.Spaces.IgnoreQueryFilters().Select(s => (int?)s.Depth).MaxAsync(ct) ?? -1;
        for (var depth = maxDepth; depth >= 0; depth--)
        {
            var current = depth;
            await ctx.Spaces.IgnoreQueryFilters().Where(s => s.Depth == current).ExecuteDeleteAsync(ct);
        }

        await ctx.Belgeler.IgnoreQueryFilters().ExecuteUpdateAsync(d => d.SetProperty(x => x.ReplacedByDocumentId, (int?)null), ct);
        await ctx.DocumentContents.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
        await ctx.Belgeler.IgnoreQueryFilters().ExecuteDeleteAsync(ct);

        await ClearTenantIdentityAsync(ctx, ct);

        await ctx.Tenants.IgnoreQueryFilters().ExecuteDeleteAsync(ct);
    }

    private static async Task ClearTenantIdentityAsync(ApplicationDbContext ctx, CancellationToken ct)
    {
        var tenantUserIds = ctx.Users.IgnoreQueryFilters()
            .Where(u => u.UserType == UserType.Tenant)
            .Select(u => u.Id);

        await ctx.Davetiyeler.IgnoreQueryFilters()
            .Where(i => i.UserType == UserType.Tenant || i.TenantId != null)
            .ExecuteDeleteAsync(ct);
        await ctx.SifreSifirlamaTalepleri.IgnoreQueryFilters()
            .Where(r => tenantUserIds.Contains(r.UserId)).ExecuteDeleteAsync(ct);
        await ctx.UserRoller.IgnoreQueryFilters()
            .Where(r => tenantUserIds.Contains(r.UserId)).ExecuteDeleteAsync(ct);
        await ctx.UserPermissions.IgnoreQueryFilters()
            .Where(p => tenantUserIds.Contains(p.UserId)).ExecuteDeleteAsync(ct);
        await ctx.UserClaims.Where(c => tenantUserIds.Contains(c.UserId)).ExecuteDeleteAsync(ct);
        await ctx.UserLogins.Where(l => tenantUserIds.Contains(l.UserId)).ExecuteDeleteAsync(ct);
        await ctx.UserTokens.Where(t => tenantUserIds.Contains(t.UserId)).ExecuteDeleteAsync(ct);
        await ctx.Users.IgnoreQueryFilters().Where(u => u.UserType == UserType.Tenant).ExecuteDeleteAsync(ct);

        var tenantRoleIds = ctx.Roller.IgnoreQueryFilters()
            .Where(r => r.Scope == RoleScope.Tenant && r.TenantId != null)
            .Select(r => r.Id);

        await ctx.RolPermissions.Where(p => tenantRoleIds.Contains(p.RoleId)).ExecuteDeleteAsync(ct);
        await ctx.UserRoller.IgnoreQueryFilters().Where(r => tenantRoleIds.Contains(r.RoleId)).ExecuteDeleteAsync(ct);
        await ctx.Roller.IgnoreQueryFilters()
            .Where(r => r.Scope == RoleScope.Tenant && r.TenantId != null)
            .ExecuteDeleteAsync(ct);
    }
}
