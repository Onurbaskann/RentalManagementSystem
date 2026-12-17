using KiraTakip.Data;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Repositories.Identity;

internal static class IdentityTokenLock
{
    public static Task AcquireAsync(ApplicationDbContext context, string resource, CancellationToken ct)
    {
        if (context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Kimlik token kaydı kilidi aktif transaction gerektirir.");

        return context.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = {resource},
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 10000;
            IF @result < 0
                THROW 51000, 'Kimlik token kaydı kilidi alınamadı.', 1;
            """, ct);
    }
}
