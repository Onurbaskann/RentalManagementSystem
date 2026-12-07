using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Concurrency;

[Collection("Database collection")]
public sealed class RegenerationPaymentRaceTests(DatabaseFixture fixture)
{
    private static readonly DateTime Start = ConcurrencyTestHarness.LeaseStart;
    private static readonly DateTime Feb = new(2030, 2, 1);

    [Fact]
    public async Task AdminPayment_WaitingOnLineItemLock_ShouldBeRejectedAfterRegenerationCancelsCharge()
    {
        var harness = new ConcurrencyTestHarness(fixture);
        await harness.InitializeAsync();
        var leaseId = 0;
        var storeId = 0;
        try
        {
            var seed = await harness.SeedAsync();
            int oldChargeId;
            int oldLineItemId;
            await using (var setup = fixture.CreateContext())
            {
                var leaseHarness = new LeaseServiceTestHarness(setup);
                var lease = await ConcurrencyTestHarness.Proxy<ILeaseService>(
                        setup, leaseHarness.CreateService(seed.ApplicantId))
                    .CreateDraftAsync(new CreateLeaseDraftInput(
                        [seed.SpaceId], seed.TenantId, Start, new DateTime(2030, 3, 31),
                        DueDateRuleType.FixedDayOfMonth, 10, "Yarış testi",
                        leaseHarness.Rates(seed), seed.ApplicantId));
                leaseId = lease.Id;
                await setup.Leases.Where(item => item.Id == leaseId)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, LeaseStatus.Active));
                setup.ChangeTracker.Clear();
                await LeaseRateFreezing.FreezeAsync(setup, leaseId);
                await CreateGeneration(setup).GenerateForLeaseAsync(new GenerateLeaseChargesInput(leaseId));

                var store = new Store
                {
                    Name = $"Yarış Mağaza {seed.Suffix}",
                    Code = $"RACESTORE_{seed.Suffix}",
                    IsActive = true
                };
                store.Accounts.Add(new StoreAccount
                {
                    ProviderCode = PaymentProviderCodes.Paratika,
                    Currency = CurrencyCodes.Try,
                    MerchantId = $"MERCHANT-{seed.Suffix}",
                    MerchantUser = "test-user",
                    ProtectedMerchantPassword = "protected",
                    ValidFrom = new DateTime(2026, 1, 1),
                    IsActive = true
                });
                setup.Stores.Add(store);
                await setup.SaveChangesAsync();
                storeId = store.Id;

                var febCharge = await setup.Charges.AsNoTracking()
                    .Include(charge => charge.LineItems)
                    .SingleAsync(charge => charge.LeaseId == leaseId && charge.PeriodStart == Feb);
                oldChargeId = febCharge.Id;
                oldLineItemId = febCharge.LineItems.First().Id;
                setup.OnlinePaymentTransactions.Add(new OnlinePaymentTransaction
                {
                    ChargeLineItemId = oldLineItemId,
                    StoreAccountId = store.Accounts.Single().Id,
                    InitiatedByUserId = seed.ApplicantId,
                    ProviderCode = PaymentProviderCodes.Paratika,
                    MerchantPaymentId = Guid.NewGuid().ToString("N"),
                    Amount = 200m,
                    Currency = CurrencyCodes.Try,
                    Status = OnlinePaymentTransactionStatus.Failed
                });
                await setup.SaveChangesAsync();
            }

            await using var holderContext = fixture.CreateContext();
            await using var holderTransaction = await holderContext.Database.BeginTransactionAsync();
            await new ChargeLineItemRepository(holderContext).AcquirePaymentLockAsync(oldLineItemId);

            var payment = harness.Start(async () =>
            {
                await using var context = fixture.CreateContext();
                await using var transaction = await context.Database.BeginTransactionAsync();
                await CreatePaymentService(context).CreateAsync(new CreatePaymentInput(
                    oldChargeId, Feb, 100m, PaymentChannel.Eft, PaymentSourceType.Manual,
                    null, seed.ApplicantId, oldLineItemId));
                await transaction.CommitAsync();
            });
            Assert.False(await ConcurrencyTestHarness.CompletesWithinAsync(payment, ConcurrencyTestHarness.BlockedProbe));

            await CreateGeneration(holderContext).RegenerateAsync(new RegenerateLeaseChargesInput(leaseId, Start, string.Empty));
            await holderTransaction.CommitAsync();
            var outcome = await payment.WaitAsync(ConcurrencyTestHarness.CompletionLimit);

            Assert.False(outcome.Succeeded);
            Assert.Equal("PAYMENT_CHARGE_CANCELLED", outcome.Code);
            await using var verify = fixture.CreateContext();
            var old = await verify.Charges.AsNoTracking().SingleAsync(charge => charge.Id == oldChargeId);
            Assert.True(old.IsReplacedByRegeneration);
            Assert.False(await verify.PaymentAllocations.AnyAsync(item => item.ChargeId == oldChargeId));
            var current = await verify.Charges.AsNoTracking().SingleAsync(charge =>
                charge.LeaseId == leaseId && charge.PeriodStart == Feb && !charge.IsReplacedByRegeneration);
            Assert.Equal(oldChargeId, current.ReplacesChargeId);
            Assert.NotEqual(ChargeStatus.Cancelled, current.Status);
        }
        finally
        {
            await using (var cleanup = fixture.CreateContext())
            {
                var chargeIds = await cleanup.Charges.IgnoreQueryFilters()
                    .Where(charge => charge.LeaseId == leaseId).Select(charge => charge.Id).ToListAsync();
                await cleanup.OnlinePaymentEvents.IgnoreQueryFilters()
                    .Where(item => chargeIds.Contains(item.OnlinePaymentTransaction.ChargeLineItem.ChargeId))
                    .ExecuteDeleteAsync();
                await cleanup.OnlinePaymentTransactions.IgnoreQueryFilters()
                    .Where(item => chargeIds.Contains(item.ChargeLineItem.ChargeId)).ExecuteDeleteAsync();
                await cleanup.PaymentAllocations.IgnoreQueryFilters()
                    .Where(item => chargeIds.Contains(item.ChargeId)).ExecuteDeleteAsync();
                await cleanup.Charges.IgnoreQueryFilters().Where(charge => chargeIds.Contains(charge.Id))
                    .ExecuteUpdateAsync(setters => setters.SetProperty(charge => charge.ReplacesChargeId, (int?)null));
                await cleanup.Charges.IgnoreQueryFilters().Where(charge => chargeIds.Contains(charge.Id))
                    .ExecuteDeleteAsync();
                await cleanup.StoreAccounts.IgnoreQueryFilters().Where(item => item.StoreId == storeId)
                    .ExecuteDeleteAsync();
                await cleanup.Stores.IgnoreQueryFilters().Where(item => item.Id == storeId).ExecuteDeleteAsync();
            }

            await harness.DisposeAsync();
        }
    }

    private static ChargeGenerationService CreateGeneration(ApplicationDbContext context) => new(
        new ChargeRepository(context),
        new ChargeTypeRepository(context),
        new UnitOfWork(context),
        new RateResolverService(
            new LeaseRateRepository(context),
            new SpaceRateResolver(
                new SpaceRepository(context, TestBusinessClock.Create()),
                new SpaceRateRepository(context),
                new RateScheduleRepository(context)),
            new LeaseRepository(context, TestBusinessClock.Create()),
            new TenantRepository(context, TestBusinessClock.Create())),
        new LeaseRepository(context, TestBusinessClock.Create()),
        new LeaseRateRepository(context),
        new SpaceRepository(context, TestBusinessClock.Create()),
        new TenantRepository(context, TestBusinessClock.Create()),
        TestScopes.Global(), TestBusinessClock.Create(), new ChargeLineItemRepository(context));

    private static PaymentService CreatePaymentService(ApplicationDbContext context)
    {
        var scopeReader = TestScopes.Global();
        var unitOfWork = new UnitOfWork(context);
        var paymentRepository = new PaymentAllocationRepository(context);
        var chargeLineItemRepository = new ChargeLineItemRepository(context);
        var chargeService = new ChargeService(
            new ChargeRepository(context),
            new PaymentAllocationRepository(context),
            new LeaseRepository(context, TestBusinessClock.Create()),
            chargeLineItemRepository,
            scopeReader,
            unitOfWork, TestBusinessClock.Create());
        var documentService = new DocumentService(
            new DocumentRepository(context),
            new DocumentContentRepository(context),
            new DocumentTypeRepository(context),
            new TenantRepository(context, TestBusinessClock.Create()),
            new LeaseRepository(context, TestBusinessClock.Create()),
            paymentRepository,
            new PaymentTestDocumentAccessPolicy(),
            scopeReader,
            new PaymentTestUserContext(),
            unitOfWork, TestBusinessClock.Create());
        return new PaymentService(
            paymentRepository,
            unitOfWork,
            chargeService,
            documentService,
            chargeLineItemRepository,
            new PaymentStoreResolver(new PaymentStoreRoutingRepository(context)),
            new PaymentBusinessRules(),
            scopeReader, TestBusinessClock.Create(), new TestOperationalPolicyProvider());
    }
}
