using KiraTakip.Data;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Identity;
using Microsoft.EntityFrameworkCore;
using KiraTakip.Models.Dtos.TenantUser;

namespace KiraTakip.Repositories.Identity;

public class InvitationRepository(ApplicationDbContext ctx) : RepositoryBase<Invitation>(ctx), IInvitationRepository
{
    public Task<List<TenantInvitationListItemDto>> GetPendingTenantListAsync(
        int tenantId,
        DateTime now,
        CancellationToken ct = default)
        => _dbSet.AsNoTracking()
            .Where(invitation => invitation.TenantId == tenantId
                && invitation.Status == InvitationStatus.Pending
                && invitation.ExpiresAt > now)
            .OrderByDescending(invitation => invitation.CreatedAt)
            .Select(invitation => new TenantInvitationListItemDto(
                invitation.Id,
                invitation.Email,
                invitation.FullName ?? string.Empty,
                invitation.Role != null ? invitation.Role.Name : "—",
                invitation.CreatedAt,
                invitation.ExpiresAt))
            .ToListAsync(ct);

    public Task<bool> HasPendingForTenantEmailAsync(
        int tenantId,
        string email,
        DateTime now,
        CancellationToken ct = default)
        => _dbSet.AsNoTracking().AnyAsync(invitation =>
            invitation.TenantId == tenantId
            && invitation.Email == email
            && invitation.Status == InvitationStatus.Pending
            && invitation.ExpiresAt > now,
            ct);
    public Task<Invitation?> GetByIdAndTenantIdAsync(
        int id,
        int tenantId,
        CancellationToken ct = default)
        => _dbSet.AsNoTracking().FirstOrDefaultAsync(
            invitation => invitation.Id == id && invitation.TenantId == tenantId,
            ct);
    public Task<Invitation?> GetInternalByIdAsync(int id, CancellationToken ct = default)
        => _dbSet.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(invitation => invitation.Id == id && invitation.TenantId == null, ct);

    public Task AcquireMutationLockAsync(int id, CancellationToken ct = default)
        => IdentityTokenLock.AcquireAsync(_ctx, $"KiraTakip.Identity.Invitation.{id}", ct);

    public Task<int?> GetIdByTokenHashIgnoringFiltersAsync(string tokenHash, CancellationToken ct = default)
        => _dbSet.IgnoreQueryFilters().AsNoTracking()
            .Where(invitation => invitation.TokenHash == tokenHash)
            .Select(invitation => (int?)invitation.Id)
            .FirstOrDefaultAsync(ct);

    public async Task<Invitation?> GetFreshForMutationAsync(int id, bool ignoreQueryFilters, CancellationToken ct = default)
    {
        foreach (var tracked in _dbSet.Local.Where(invitation => invitation.Id == id).ToList())
            _ctx.Entry(tracked).State = EntityState.Detached;

        var query = ignoreQueryFilters ? _dbSet.IgnoreQueryFilters() : _dbSet;
        return await query.FirstOrDefaultAsync(invitation => invitation.Id == id, ct);
    }

    public Task<List<Invitation>> GetPendingInternalAsync(CancellationToken ct = default)
        => _dbSet
            .Where(invitation => invitation.Status == InvitationStatus.Pending && invitation.TenantId == null)
            .Include(invitation => invitation.Role)
            .OrderByDescending(invitation => invitation.CreatedAt)
            .ToListAsync(ct);
}
