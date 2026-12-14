using Castle.DynamicProxy;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Payments;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests.Integration.Payments;

[Collection("Database collection")]
public sealed class PaymentReceiptRollbackTests(DatabaseFixture fixture)
{
    // Dış transaction yok: interceptor kendi transaction'ını açar. Allocation kaydedildikten SONRA belge eklemesi
    // (desteklenmeyen uzantı, metadata geçerli) hata verir; rollback gerçektir. Test yalnız kendi kayıtlarını siler.
    [Fact]
    public async Task Report_ReceiptAttachFailsAfterAllocationSaved_ThroughProxy_RollsBackAllocationAndDocument()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        string? userId = null;
        int storeId = 0, accountId = 0, spaceTypeId = 0, spaceId = 0, tenantId = 0, categoryId = 0;
        int leaseId = 0, chargeId = 0, lineItemId = 0;
        try
        {
            await using (var setup = fixture.CreateContext())
            {
                var chargeType = await setup.ChargeTypes.AsNoTracking().FirstAsync();
                var user = new ApplicationUser
                {
                    Id = Guid.NewGuid().ToString(),
                    UserName = $"rb-{suffix}@test.local",
                    NormalizedUserName = $"RB-{suffix}@TEST.LOCAL",
                    Email = $"rb-{suffix}@test.local",
                    NormalizedEmail = $"RB-{suffix}@TEST.LOCAL",
                    EmailConfirmed = true,
                    IsActive = true
                };
                var store = new Store { Name = $"RB Mağaza {suffix}", Code = $"RB-{suffix}", IsActive = true };
                store.Accounts.Add(new StoreAccount
                {
                    ProviderCode = PaymentProviderCodes.Paratika,
                    Currency = CurrencyCodes.Try,
                    MerchantId = $"RB-{suffix}",
                    MerchantUser = "rb-user",
                    ProtectedMerchantPassword = "protected",
                    ValidFrom = new DateTime(2026, 1, 1),
                    IsActive = true
                });
                var spaceType = new SpaceType { Code = $"RB_{suffix}", Name = $"RB Tür {suffix}" };
                setup.AddRange(user, store, spaceType);
                await setup.SaveChangesAsync();
                userId = user.Id;
                storeId = store.Id;
                accountId = store.Accounts.Single().Id;
                spaceTypeId = spaceType.Id;

                var space = new Space
                {
                    SpaceTypeId = spaceType.Id,
                    Name = $"RB Alan {suffix}",
                    Code = $"RB_{suffix}",
                    Area = 100m,
                    Depth = 0
                };
                var tenant = new Tenant
                {
                    TenantCategory = TestTenantCategory.New(),
                    TenantNo = $"RB-{suffix}",
                    Name = $"RB Kiracı {suffix}"
                };
                setup.AddRange(space, tenant);
                await setup.SaveChangesAsync();
                spaceId = space.Id;
                tenantId = tenant.Id;
                categoryId = tenant.TenantCategoryId;
                space.Path = KiraTakip.Domain.Spaces.SpaceTreePolicy.BuildPath(null, space.Id);

                var lease = new Lease
                {
                    LeaseNo = $"RB-{suffix}",
                    TenantId = tenant.Id,
                    StartDate = new DateTime(2026, 1, 1),
                    EndDate = new DateTime(2026, 12, 31),
                    Status = LeaseStatus.Active,
                    Areas = [new LeaseArea { SpaceId = space.Id, RentedArea = 50m, SnapshotPath = space.Path }]
                };
                setup.Leases.Add(lease);
                await setup.SaveChangesAsync();
                leaseId = lease.Id;

                var charge = new Charge
                {
                    ChargeNo = $"RB-{suffix}",
                    TenantId = tenant.Id,
                    SpaceId = space.Id,
                    LeaseId = lease.Id,
                    PeriodStart = new DateTime(2026, 1, 1),
                    PeriodEnd = new DateTime(2026, 1, 31),
                    DueDate = new DateTime(2026, 2, 5),
                    ExpectedAmount = 1000m,
                    TotalAmount = 1000m,
                    PaidAmount = 0m,
                    Status = ChargeStatus.Pending,
                    LineItems =
                    [
                        new ChargeLineItem
                        {
                            ChargeTypeId = chargeType.Id,
                            Description = "RB kalemi",
                            Amount = 1000m,
                            TotalAmount = 1000m
                        }
                    ]
                };
                setup.Charges.Add(charge);
                await setup.SaveChangesAsync();
                chargeId = charge.Id;
                lineItemId = charge.LineItems.Single().Id;
                Assert.True(await setup.DocumentTypes.AnyAsync(
                    type => type.IsSystem && type.TargetEntity == DocumentOwnerType.Payment));
            }

            await using var context = fixture.CreateContext();
            Assert.Null(context.Database.CurrentTransaction);
            var scope = TestScopes.Global();
            var clock = TestBusinessClock.Create();
            var unitOfWork = new UnitOfWork(context);
            var paymentRepository = new PaymentAllocationRepository(context);
            var lineItemRepository = new ChargeLineItemRepository(context);
            var chargeService = new ChargeService(
                new ChargeRepository(context), new PaymentAllocationRepository(context),
                new LeaseRepository(context, clock), lineItemRepository, scope, unitOfWork, clock);
            var documentService = new DocumentService(
                new DocumentRepository(context), new DocumentContentRepository(context), new DocumentTypeRepository(context),
                new TenantRepository(context, clock), new LeaseRepository(context, clock), paymentRepository,
                new PaymentTestDocumentAccessPolicy(), scope, new PaymentTestUserContext(), unitOfWork, clock);
            var service = new PaymentService(
                paymentRepository, unitOfWork, chargeService, documentService, lineItemRepository,
                new FixedPaymentStoreResolver(storeId, accountId), new PaymentBusinessRules(), scope, clock, new TestOperationalPolicyProvider());
            var interceptor = new TransactionInterceptor(context, NullLogger<TransactionInterceptor>.Instance);
            var proxy = new ProxyGenerator().CreateInterfaceProxyWithTarget<IPaymentService>(
                service, interceptor.ToInterceptor());

            var exception = await Assert.ThrowsAsync<BusinessException>(() => proxy.ReportTenantPaymentAsync(
                new ReportTenantPaymentInput(
                    tenantId, chargeId, new DateTime(2026, 2, 2), 100m, PaymentChannel.BankTransfer, null,
                    userId!, "dekont.zzz", "application/octet-stream", [1, 2, 3], lineItemId)));
            Assert.Equal("Document.UnsupportedExtension", exception.Code);

            await using var verify = fixture.CreateContext();
            Assert.False(await verify.PaymentAllocations.AnyAsync(item => item.ChargeId == chargeId));
            Assert.False(await verify.Belgeler.IgnoreQueryFilters().AnyAsync(item =>
                item.OwnerType == DocumentOwnerType.Payment
                && verify.PaymentAllocations.Any(payment => payment.Id == item.OwnerId && payment.ChargeId == chargeId)));
            Assert.Equal(0m, await verify.Charges.Where(item => item.Id == chargeId).Select(item => item.PaidAmount).SingleAsync());
        }
        finally
        {
            await CleanupAsync(userId, storeId, accountId, spaceTypeId, spaceId, tenantId, categoryId,
                leaseId, chargeId, lineItemId);
        }
    }

    private async Task CleanupAsync(
        string? userId, int storeId, int accountId, int spaceTypeId, int spaceId,
        int tenantId, int categoryId, int leaseId, int chargeId, int lineItemId)
    {
        await using var ctx = fixture.CreateContext();
        var auditIds = new Dictionary<string, List<string>>();
        void Track<T>(int id) { if (id != 0) { auditIds.TryAdd(typeof(T).Name, []); auditIds[typeof(T).Name].Add(id.ToString()); } }

        if (chargeId != 0)
        {
            var paymentIds = await ctx.PaymentAllocations.IgnoreQueryFilters()
                .Where(item => item.ChargeId == chargeId).Select(item => item.Id).ToListAsync();
            if (paymentIds.Count > 0)
            {
                var documentIds = await ctx.Belgeler.IgnoreQueryFilters()
                    .Where(item => item.OwnerType == DocumentOwnerType.Payment && paymentIds.Contains(item.OwnerId))
                    .Select(item => item.Id).ToListAsync();
                await ctx.DocumentContents.Where(item => documentIds.Contains(item.DocumentId)).ExecuteDeleteAsync();
                await ctx.Belgeler.IgnoreQueryFilters().Where(item => documentIds.Contains(item.Id)).ExecuteDeleteAsync();
                await ctx.PaymentAllocations.IgnoreQueryFilters().Where(item => paymentIds.Contains(item.Id)).ExecuteDeleteAsync();
                foreach (var id in paymentIds) Track<PaymentAllocation>(id);
                foreach (var id in documentIds) Track<Document>(id);
            }
            await ctx.ChargeLineItems.IgnoreQueryFilters().Where(item => item.ChargeId == chargeId).ExecuteDeleteAsync();
            await ctx.Charges.IgnoreQueryFilters().Where(item => item.Id == chargeId).ExecuteDeleteAsync();
            Track<Charge>(chargeId);
            Track<ChargeLineItem>(lineItemId);
        }
        if (leaseId != 0)
        {
            await ctx.LeaseAreas.IgnoreQueryFilters().Where(item => item.LeaseId == leaseId).ExecuteDeleteAsync();
            await ctx.Leases.IgnoreQueryFilters().Where(item => item.Id == leaseId).ExecuteDeleteAsync();
            Track<Lease>(leaseId);
        }
        if (tenantId != 0)
        {
            await ctx.Tenants.IgnoreQueryFilters().Where(item => item.Id == tenantId).ExecuteDeleteAsync();
            Track<Tenant>(tenantId);
        }
        if (categoryId != 0)
        {
            await ctx.Kategoriler.IgnoreQueryFilters().Where(item => item.Id == categoryId).ExecuteDeleteAsync();
            Track<Category>(categoryId);
        }
        if (spaceId != 0)
        {
            await ctx.Spaces.IgnoreQueryFilters().Where(item => item.Id == spaceId).ExecuteDeleteAsync();
            Track<Space>(spaceId);
        }
        if (spaceTypeId != 0)
        {
            await ctx.SpaceTypes.IgnoreQueryFilters().Where(item => item.Id == spaceTypeId).ExecuteDeleteAsync();
            Track<SpaceType>(spaceTypeId);
        }
        if (accountId != 0)
        {
            await ctx.StoreAccounts.IgnoreQueryFilters().Where(item => item.Id == accountId).ExecuteDeleteAsync();
            Track<StoreAccount>(accountId);
        }
        if (storeId != 0)
        {
            await ctx.Stores.IgnoreQueryFilters().Where(item => item.Id == storeId).ExecuteDeleteAsync();
            Track<Store>(storeId);
        }
        if (userId != null)
            await ctx.Users.Where(item => item.Id == userId).ExecuteDeleteAsync();

        foreach (var (type, entityIds) in auditIds)
            await ctx.AuditLogs.Where(log => log.EntityType == type && log.EntityId != null && entityIds.Contains(log.EntityId))
                .ExecuteDeleteAsync();
        if (userId != null)
            await ctx.AuditLogs.Where(log => log.EntityType == nameof(ApplicationUser) && log.EntityId == userId)
                .ExecuteDeleteAsync();
    }
}

internal sealed class FixedPaymentStoreResolver(int storeId, int storeAccountId) : IPaymentStoreResolver
{
    public Task<ResolvedPaymentStoreAccountDto> ResolveAsync(ResolvePaymentStoreInput input, CancellationToken cancellationToken = default)
        => Task.FromResult(new ResolvedPaymentStoreAccountDto(
            0, input.SpaceId, input.ChargeTypeId, input.SpaceId, storeId, storeAccountId,
            PaymentProviderCodes.Paratika, CurrencyCodes.Try));
}
