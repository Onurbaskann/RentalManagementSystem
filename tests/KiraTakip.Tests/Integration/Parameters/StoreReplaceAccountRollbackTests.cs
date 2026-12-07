using Castle.DynamicProxy;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Persistence;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Store;
using KiraTakip.Models.Entities;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Payments;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests.Integration.Parameters;

[Collection("Database collection")]
public sealed class StoreReplaceAccountRollbackTests(DatabaseFixture fixture)
{
    private sealed class FailingProtector : IStoreAccountCredentialProtector
    {
        public string Protect(string plaintext) => throw new InvalidOperationException("protect failed");
        public string Unprotect(string protectedValue) => protectedValue;
    }

    // Dış transaction yok: interceptor kendi transaction'ını açar, rollback gerçektir; veri sonda elle silinir.
    [Fact]
    public async Task ReplaceAccount_WriteFailsAfterOldAccountDeactivated_ThroughProxy_RollsBackToActiveOldAccount()
    {
        var code = $"RB{Guid.NewGuid():N}".ToUpperInvariant();
        int storeId = 0;
        int oldAccountId = 0;
        try
        {
            await using (var setup = fixture.CreateContext())
            {
                var store = new Store { Code = code, Name = code, IsActive = true };
                setup.Stores.Add(store);
                await setup.SaveChangesAsync();
                storeId = store.Id;
                var account = new StoreAccount
                {
                    StoreId = storeId,
                    ProviderCode = PaymentProviderCodes.Paratika,
                    Currency = CurrencyCodes.Try,
                    MerchantId = "old-merchant",
                    MerchantUser = "old-user",
                    ProtectedMerchantPassword = "x",
                    ValidFrom = new DateTime(2026, 1, 1),
                    IsActive = true
                };
                setup.StoreAccounts.Add(account);
                await setup.SaveChangesAsync();
                oldAccountId = account.Id;
            }

            await using (var context = fixture.CreateContext())
            {
                Assert.Null(context.Database.CurrentTransaction);
                var storeRepository = new StoreRepository(context);
                var accountRepository = new StoreAccountRepository(context);
                var service = new StoreService(
                    storeRepository,
                    accountRepository,
                    new StoreBusinessRules(storeRepository, accountRepository),
                    new FailingProtector(),
                    new UnitOfWork(context),
                    TestBusinessClock.Create(),
                    new SqlServerUniqueConstraintViolationDetector(), new TestOperationalPolicyProvider());
                var interceptor = new TransactionInterceptor(context, NullLogger<TransactionInterceptor>.Instance);
                var proxy = new ProxyGenerator().CreateInterfaceProxyWithTarget<IStoreService>(
                    service, interceptor.ToInterceptor());

                await Assert.ThrowsAsync<InvalidOperationException>(() => proxy.ReplaceAccountAsync(
                    new CreateStoreAccountVersionInput(
                        storeId, PaymentProviderCodes.Paratika, CurrencyCodes.Try, "new-merchant", "new-user", "secret")));
            }

            await using var verify = fixture.CreateContext();
            var accounts = await verify.StoreAccounts.AsNoTracking().Where(a => a.StoreId == storeId).ToListAsync();
            var only = Assert.Single(accounts);
            Assert.Equal(oldAccountId, only.Id);
            Assert.True(only.IsActive);
            Assert.Null(only.ValidUntil);
        }
        finally
        {
            await using var cleanup = fixture.CreateContext();
            if (storeId != 0)
            {
                await cleanup.StoreAccounts.IgnoreQueryFilters().Where(a => a.StoreId == storeId).ExecuteDeleteAsync();
                await cleanup.Stores.IgnoreQueryFilters().Where(s => s.Id == storeId).ExecuteDeleteAsync();
                var storeAuditId = storeId.ToString();
                await cleanup.AuditLogs
                    .Where(a => a.EntityType == nameof(Store) && a.EntityId == storeAuditId)
                    .ExecuteDeleteAsync();
            }

            if (oldAccountId != 0)
            {
                var accountAuditId = oldAccountId.ToString();
                await cleanup.AuditLogs
                    .Where(a => a.EntityType == nameof(StoreAccount) && a.EntityId == accountAuditId)
                    .ExecuteDeleteAsync();
            }
        }
    }
}
