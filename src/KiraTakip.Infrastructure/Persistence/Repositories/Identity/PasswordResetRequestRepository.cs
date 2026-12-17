using KiraTakip.Data;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Common;
using KiraTakip.Repositories.Interfaces.Identity;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Identity;

public class PasswordResetRequestRepository(ApplicationDbContext context)
    : RepositoryBase<PasswordResetRequest>(context), IPasswordResetRequestRepository
{
    public Task<int> CountRecentPendingAsync(string userId, DateTime cutoff, CancellationToken ct = default)
        => _dbSet.CountAsync(request => request.UserId == userId
            && request.Status == PasswordResetStatus.Pending
            && request.CreatedAt >= cutoff, ct);

    public Task<int?> GetIdByTokenHashIgnoringFiltersAsync(string tokenHash, CancellationToken ct = default)
        => _dbSet.IgnoreQueryFilters().AsNoTracking()
            .Where(request => request.TokenHash == tokenHash)
            .Select(request => (int?)request.Id)
            .FirstOrDefaultAsync(ct);

    public Task AcquireMutationLockAsync(int id, CancellationToken ct = default)
        => IdentityTokenLock.AcquireAsync(_ctx, $"KiraTakip.Identity.PasswordReset.{id}", ct);

    public async Task<PasswordResetRequest?> GetFreshForMutationAsync(int id, CancellationToken ct = default)
    {
        foreach (var tracked in _dbSet.Local.Where(request => request.Id == id).ToList())
            _ctx.Entry(tracked).State = EntityState.Detached;

        return await _dbSet.IgnoreQueryFilters().FirstOrDefaultAsync(request => request.Id == id, ct);
    }
}
