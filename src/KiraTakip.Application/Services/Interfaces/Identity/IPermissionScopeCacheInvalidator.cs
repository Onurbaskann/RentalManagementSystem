namespace KiraTakip.Services.Interfaces.Identity;

public interface IPermissionScopeCacheInvalidator
{
    void InvalidateAfterCommit(string userId);
    void InvalidateManyAfterCommit(IEnumerable<string> userIds);
}
