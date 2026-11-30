using KiraTakip.Data;
using KiraTakip.Services.Interfaces.Identity;

namespace KiraTakip.Services.Identity;

public class PermissionScopeCacheInvalidator(
    IPermissionScopeCache scopeCache,
    ApplicationDbContext db,
    IPermissionCacheTransactionState transactionState) : IPermissionScopeCacheInvalidator
{
    public void InvalidateAfterCommit(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;

        var currentTx = db.Database.CurrentTransaction;
        if (currentTx == null)
            scopeCache.Invalidate(userId);
        else
            transactionState.AddPendingScope(currentTx.TransactionId, userId);
    }

    public void InvalidateManyAfterCommit(IEnumerable<string> userIds)
    {
        if (userIds == null) return;

        var currentTx = db.Database.CurrentTransaction;
        if (currentTx == null)
            scopeCache.InvalidateMany(userIds);
        else
            transactionState.AddPendingScopeRange(currentTx.TransactionId, userIds);
    }
}
