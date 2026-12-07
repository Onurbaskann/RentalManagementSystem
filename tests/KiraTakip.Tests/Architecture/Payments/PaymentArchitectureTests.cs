using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.Charge;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class PaymentArchitectureTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public PaymentArchitectureTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    private PaymentService CreateService(PermissionScopeContext? scopeContext = null)
    {
        var scope = scopeContext ?? TestScopes.Global();
        var unitOfWork = new UnitOfWork(_context);
        var paymentRepository = new PaymentAllocationRepository(_context);
        var chargeLineItemRepository = new ChargeLineItemRepository(_context);
        var chargeService = new ChargeService(
            new ChargeRepository(_context),
            new PaymentAllocationRepository(_context),
            new LeaseRepository(_context, TestBusinessClock.Create()),
            chargeLineItemRepository,
            scope,
            unitOfWork, TestBusinessClock.Create());
        var documentService = new DocumentService(
            new DocumentRepository(_context),
            new DocumentContentRepository(_context),
            new DocumentTypeRepository(_context),
            new TenantRepository(_context, TestBusinessClock.Create()),
            new LeaseRepository(_context, TestBusinessClock.Create()),
            paymentRepository,
            new PaymentTestDocumentAccessPolicy(),
            scope,
            new PaymentTestUserContext(),
            unitOfWork, TestBusinessClock.Create());
        var storeResolver = new PaymentStoreResolver(new PaymentStoreRoutingRepository(_context));

        return new PaymentService(
            paymentRepository,
            unitOfWork,
            chargeService,
            documentService,
            chargeLineItemRepository,
            storeResolver,
            new PaymentBusinessRules(),
            scope, TestBusinessClock.Create(), new TestOperationalPolicyProvider());
    }

    private async Task<(
        Space Space,
        Tenant Tenant,
        Lease Lease,
        Charge Charge,
        ApplicationUser User,
        ChargeType ChargeType,
        ChargeLineItem LineItem,
        int StoreAccountId)> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant
        {
            TenantCategory = TestTenantCategory.New(),
            Name = $"Ödeme Kiracı {suffix}",
            TenantNo = $"PAY-{suffix}"
        };
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"payment-{suffix}@test.local",
            NormalizedUserName = $"PAYMENT-{suffix}@TEST.LOCAL",
            Email = $"payment-{suffix}@test.local",
            NormalizedEmail = $"PAYMENT-{suffix}@TEST.LOCAL",
            EmailConfirmed = true,
            IsActive = true
        };
        var chargeType = new ChargeType
        {
            Name = $"Ödeme Borç Tipi {suffix}",
            Code = $"PAYCT_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.UserManual
        };
        var store = new Store
        {
            Name = $"Ödeme Mağazası {suffix}",
            Code = $"PAYSTORE_{suffix}",
            IsActive = true
        };
        store.Accounts.Add(new StoreAccount
        {
            ProviderCode = PaymentProviderCodes.Paratika,
            Currency = CurrencyCodes.Try,
            MerchantId = $"MERCHANT-{suffix}",
            MerchantUser = "test-user",
            ProtectedMerchantPassword = "protected",
            ValidFrom = DateTime.UtcNow,
            IsActive = true
        });

        _context.Tenants.Add(tenant);
        _context.Users.Add(user);
        _context.ChargeTypes.Add(chargeType);
        _context.Stores.Add(store);
        await _context.SaveChangesAsync();

        var space = await SpaceTestSeed.AddRootAsync(_context, $"Ödeme Ofis {suffix}", 50);

        var lease = new Lease
        {
            LeaseNo = $"TEST-{suffix}",
            TenantId = tenant.Id,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = LeaseStatus.Active
        };
        _context.Leases.Add(lease);
        await _context.SaveChangesAsync();
        _context.LeaseAreas.Add(new LeaseArea
        {
            LeaseId = lease.Id,
            SpaceId = space.Id,
            RentedArea = space.Area,
            SnapshotCode = space.Code,
            SnapshotName = space.Name,
            SnapshotPath = space.Path,
            SnapshotArea = space.Area
        });
        await _context.SaveChangesAsync();

        var charge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            SpaceId = space.Id,
            LeaseId = lease.Id,
            PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 1, 31),
            DueDate = new DateTime(2026, 2, 5),
            ExpectedAmount = 1000m,
            TotalAmount = 1000m,
            PaidAmount = 0m,
            Status = ChargeStatus.Pending
        };
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();

        var lineItem = new ChargeLineItem
        {
            ChargeId = charge.Id,
            ChargeTypeId = chargeType.Id,
            Description = "Test kalemi",
            Amount = 1000m,
            TotalAmount = 1000m
        };
        _context.ChargeLineItems.Add(lineItem);

        _context.PaymentStoreRoutings.Add(new PaymentStoreRouting
        {
            ChargeTypeId = chargeType.Id,
            SpaceId = null,
            StoreId = store.Id,
            IsActive = true
        });
        await _context.SaveChangesAsync();

        return (space, tenant, lease, charge, user, chargeType, lineItem, store.Accounts.Single().Id);
    }

    [Fact]
    public async Task Create_SingleLineItemCharge_BindsLineItemAndResolvedStoreAccount()
    {
        var seed = await SeedAsync();
        var service = CreateService(TestScopes.For(seed.Space.Path));

        var paymentId = await service.CreateAsync(new CreatePaymentInput(
            seed.Charge.Id,
            new DateTime(2026, 2, 1),
            400m,
            PaymentChannel.Eft,
            PaymentSourceType.Manual,
            "Test ödeme",
            seed.User.Id,
            seed.LineItem.Id));

        var payment = await _context.PaymentAllocations.FindAsync(paymentId);
        Assert.NotNull(payment);
        Assert.Equal(seed.Lease.Id, payment.LeaseId);
        Assert.Equal(seed.Charge.Id, payment.ChargeId);
        Assert.Equal(seed.LineItem.Id, payment.ChargeLineItemId);
        Assert.Equal(seed.StoreAccountId, payment.StoreAccountId);

        var details = await service.GetByIdAsync(new GetPaymentByIdInput(paymentId));
        Assert.NotNull(details);
        var inaccessibleDetails = await CreateService(TestScopes.For()).GetByIdAsync(
            new GetPaymentByIdInput(paymentId));
        Assert.Null(inaccessibleDetails);
    }

    [Fact]
    public async Task Create_OutOfScopeCharge_IsForbidden()
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(() => CreateService(TestScopes.For()).CreateAsync(
            new CreatePaymentInput(
                seed.Charge.Id,
                new DateTime(2026, 2, 1),
                400m,
                PaymentChannel.Eft,
                PaymentSourceType.Manual,
                null,
                seed.User.Id,
                seed.LineItem.Id)));

        Assert.Equal("CHARGE_FORBIDDEN", exception.Code);
    }

    [Fact]
    public async Task Create_AmountAboveLineItemAvailable_IsRejected()
    {
        var seed = await SeedAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => CreateService().CreateAsync(
            new CreatePaymentInput(
                seed.Charge.Id,
                new DateTime(2026, 2, 1),
                1000.01m,
                PaymentChannel.Eft,
                PaymentSourceType.Manual,
                null,
                seed.User.Id,
                seed.LineItem.Id)));

        Assert.Equal("PAYMENT_AMOUNT_EXCEEDS_LINE_ITEM_AVAILABLE", exception.Code);
    }

    [Fact]
    public async Task Create_AdminFlow_SubtractsPendingPaymentsFromAvailableAmount()
    {
        var seed = await SeedAsync();
        _context.PaymentAllocations.Add(new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = seed.Charge.Id,
            ChargeLineItemId = seed.LineItem.Id,
            StoreAccountId = seed.StoreAccountId,
            LeaseId = seed.Lease.Id,
            CreatedByUserId = seed.User.Id,
            PaymentDate = new DateTime(2026, 2, 1),
            Amount = 700m,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.PendingApproval
        });
        await _context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => CreateService().CreateAsync(
            new CreatePaymentInput(
                seed.Charge.Id,
                new DateTime(2026, 2, 2),
                400m,
                PaymentChannel.Eft,
                PaymentSourceType.Manual,
                null,
                seed.User.Id,
                seed.LineItem.Id)));

        Assert.Equal("PAYMENT_AMOUNT_EXCEEDS_LINE_ITEM_AVAILABLE", exception.Code);
    }

    [Fact]
    public async Task Create_MultiLineItemChargeWithoutSelection_RequiresLineItem()
    {
        var seed = await SeedAsync();
        _context.ChargeLineItems.Add(new ChargeLineItem
        {
            ChargeId = seed.Charge.Id,
            ChargeTypeId = seed.ChargeType.Id,
            Description = "İkinci kalem",
            KdvRate = 10m,
            Amount = 500m,
            TotalAmount = 500m
        });
        await _context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => CreateService().CreateAsync(
            new CreatePaymentInput(
                seed.Charge.Id,
                new DateTime(2026, 2, 1),
                100m,
                PaymentChannel.Eft,
                PaymentSourceType.Manual,
                null,
                seed.User.Id,
                null)));

        Assert.Equal("Payment.ChargeLineItemRequired", exception.Code);
        Assert.Equal("ChargeLineItemId", exception.Field);
    }

    [Fact]
    public async Task Create_LineItemFromAnotherCharge_IsRejected()
    {
        var seed = await SeedAsync();
        var otherCharge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            SpaceId = seed.Space.Id,
            LeaseId = seed.Lease.Id,
            PeriodStart = new DateTime(2026, 3, 1),
            PeriodEnd = new DateTime(2026, 3, 31),
            DueDate = new DateTime(2026, 4, 5),
            ExpectedAmount = 500m,
            TotalAmount = 500m,
            PaidAmount = 0m,
            Status = ChargeStatus.Pending
        };
        _context.Charges.Add(otherCharge);
        await _context.SaveChangesAsync();
        var otherLineItem = new ChargeLineItem
        {
            ChargeId = otherCharge.Id,
            ChargeTypeId = seed.ChargeType.Id,
            Description = "Diğer tahakkuk kalemi",
            Amount = 500m,
            TotalAmount = 500m
        };
        _context.ChargeLineItems.Add(otherLineItem);
        await _context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(() => CreateService().CreateAsync(
            new CreatePaymentInput(
                seed.Charge.Id,
                new DateTime(2026, 2, 1),
                100m,
                PaymentChannel.Eft,
                PaymentSourceType.Manual,
                null,
                seed.User.Id,
                ChargeLineItemId: otherLineItem.Id)));

        Assert.Equal("PAYMENT_LINE_ITEM_CHARGE_MISMATCH", exception.Code);
    }

    [Fact]
    public async Task Create_WhenRoutingMissing_BlocksPaymentAndWritesNoAllocation()
    {
        var seed = await SeedAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var chargeTypeNoRouting = new ChargeType
        {
            Name = $"Yönlendirmesiz {suffix}",
            Code = $"NR_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.UserManual
        };
        _context.ChargeTypes.Add(chargeTypeNoRouting);
        await _context.SaveChangesAsync();

        var charge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            SpaceId = seed.Space.Id,
            LeaseId = seed.Lease.Id,
            PeriodStart = new DateTime(2026, 4, 1),
            PeriodEnd = new DateTime(2026, 4, 30),
            DueDate = new DateTime(2026, 5, 5),
            ExpectedAmount = 300m,
            TotalAmount = 300m,
            PaidAmount = 0m,
            Status = ChargeStatus.Pending
        };
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();
        var noRoutingLineItem = new ChargeLineItem
        {
            ChargeId = charge.Id,
            ChargeTypeId = chargeTypeNoRouting.Id,
            Description = "Yönlendirmesiz kalem",
            Amount = 300m,
            TotalAmount = 300m
        };
        _context.ChargeLineItems.Add(noRoutingLineItem);
        await _context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(() => CreateService().CreateAsync(
            new CreatePaymentInput(
                charge.Id,
                new DateTime(2026, 4, 2),
                100m,
                PaymentChannel.Eft,
                PaymentSourceType.Manual,
                null,
                seed.User.Id,
                noRoutingLineItem.Id)));

        Assert.Equal("PAYMENT_ROUTING_NOT_FOUND", exception.Code);
        Assert.False(await _context.PaymentAllocations.AnyAsync(payment => payment.ChargeId == charge.Id));
    }

    [Fact]
    public async Task Create_SnapshotsResolvedStoreAccountAndIgnoresLaterRoutingChange()
    {
        var seed = await SeedAsync();
        var service = CreateService();

        var firstPaymentId = await service.CreateAsync(new CreatePaymentInput(
            seed.Charge.Id,
            new DateTime(2026, 2, 1),
            100m,
            PaymentChannel.Eft,
            PaymentSourceType.Manual,
            null,
            seed.User.Id,
            seed.LineItem.Id));

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var storeB = new Store { Name = $"Mağaza B {suffix}", Code = $"STOREB_{suffix}", IsActive = true };
        storeB.Accounts.Add(new StoreAccount
        {
            ProviderCode = PaymentProviderCodes.Paratika,
            Currency = CurrencyCodes.Try,
            MerchantId = $"MERCHANT-B-{suffix}",
            MerchantUser = "b-user",
            ProtectedMerchantPassword = "protected",
            ValidFrom = DateTime.UtcNow,
            IsActive = true
        });
        _context.Stores.Add(storeB);
        await _context.SaveChangesAsync();
        var storeAccountBId = storeB.Accounts.Single().Id;

        var routing = await _context.PaymentStoreRoutings.SingleAsync(item =>
            item.ChargeTypeId == seed.ChargeType.Id && item.SpaceId == null);
        routing.StoreId = storeB.Id;
        await _context.SaveChangesAsync();

        var secondPaymentId = await service.CreateAsync(new CreatePaymentInput(
            seed.Charge.Id,
            new DateTime(2026, 2, 2),
            100m,
            PaymentChannel.Eft,
            PaymentSourceType.Manual,
            null,
            seed.User.Id,
            seed.LineItem.Id));

        var firstPayment = await _context.PaymentAllocations.FindAsync(firstPaymentId);
        var secondPayment = await _context.PaymentAllocations.FindAsync(secondPaymentId);
        Assert.Equal(seed.StoreAccountId, firstPayment!.StoreAccountId);
        Assert.Equal(storeAccountBId, secondPayment!.StoreAccountId);
    }

    [Fact]
    public async Task Approve_RechecksCurrentLineItemApprovedTotal()
    {
        var seed = await SeedAsync();
        var approvedPayment = new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = seed.Charge.Id,
            ChargeLineItemId = seed.LineItem.Id,
            StoreAccountId = seed.StoreAccountId,
            LeaseId = seed.Lease.Id,
            CreatedByUserId = seed.User.Id,
            PaymentDate = new DateTime(2026, 2, 1),
            Amount = 700m,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.Approved
        };
        var pendingPayment = new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = seed.Charge.Id,
            ChargeLineItemId = seed.LineItem.Id,
            StoreAccountId = seed.StoreAccountId,
            LeaseId = seed.Lease.Id,
            CreatedByUserId = seed.User.Id,
            PaymentDate = new DateTime(2026, 2, 2),
            Amount = 400m,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.PendingApproval
        };
        _context.PaymentAllocations.AddRange(approvedPayment, pendingPayment);
        await _context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(() => CreateService().ApproveAsync(
            new ApprovePaymentInput(
                pendingPayment.Id,
                seed.User.Id)));

        Assert.Equal("PAYMENT_APPROVAL_EXCEEDS_LINE_ITEM_REMAINING", exception.Code);
        Assert.Equal(PaymentStatus.PendingApproval, pendingPayment.Status);
    }

    [Fact]
    public async Task Approve_UpdatesChargeAndCannotRunTwice()
    {
        var seed = await SeedAsync();
        var service = CreateService();
        var paymentId = await service.CreateAsync(new CreatePaymentInput(
            seed.Charge.Id,
            new DateTime(2026, 2, 1),
            400m,
            PaymentChannel.Eft,
            PaymentSourceType.Manual,
            null,
            seed.User.Id,
            seed.LineItem.Id));

        var input = new ApprovePaymentInput(
            paymentId,
            seed.User.Id);
        await service.ApproveAsync(input);

        var charge = await _context.Charges.FindAsync(seed.Charge.Id);
        Assert.Equal(400m, charge!.PaidAmount);
        Assert.Equal(ChargeStatus.PartiallyPaid, charge.Status);
        var lineItem = await _context.ChargeLineItems.FindAsync(seed.LineItem.Id);
        Assert.Equal(400m, lineItem!.PaidAmount);

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.ApproveAsync(input));
        Assert.Equal("PAYMENT_NOT_PENDING", exception.Code);
    }

    [Fact]
    public async Task Reject_OnlyPendingPaymentCanBeRejected()
    {
        var seed = await SeedAsync();
        var service = CreateService();
        var paymentId = await service.CreateAsync(new CreatePaymentInput(
            seed.Charge.Id,
            new DateTime(2026, 2, 1),
            250m,
            PaymentChannel.BankTransfer,
            PaymentSourceType.Manual,
            null,
            seed.User.Id,
            seed.LineItem.Id));

        var input = new RejectPaymentInput(
            paymentId,
            "Dekont doğrulanamadı.");
        await service.RejectAsync(input);

        var payment = await _context.PaymentAllocations.FindAsync(paymentId);
        Assert.Equal(PaymentStatus.Rejected, payment!.Status);
        Assert.Equal("Dekont doğrulanamadı.", payment.RejectionReason);
        var lineItem = await _context.ChargeLineItems.FindAsync(seed.LineItem.Id);
        Assert.Equal(0m, lineItem!.PaidAmount);

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.RejectAsync(input));
        Assert.Equal("PAYMENT_NOT_PENDING", exception.Code);
    }

    [Fact]
    public async Task TenantReport_ApprovedAndPendingAmountsLimitNewReport()
    {
        var seed = await SeedAsync();
        _context.PaymentAllocations.Add(new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = seed.Charge.Id,
            ChargeLineItemId = seed.LineItem.Id,
            StoreAccountId = seed.StoreAccountId,
            LeaseId = seed.Lease.Id,
            CreatedByUserId = seed.User.Id,
            PaymentDate = new DateTime(2026, 2, 1),
            Amount = 700m,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.PendingApproval
        });
        await _context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            CreateService().ReportTenantPaymentAsync(new ReportTenantPaymentInput(
                seed.Tenant.Id,
                seed.Charge.Id,
                new DateTime(2026, 2, 2),
                300.01m,
                PaymentChannel.BankTransfer,
                null,
                seed.User.Id,
                "dekont.pdf",
                "application/pdf",
                [1, 2, 3],
                seed.LineItem.Id)));

        Assert.Equal("TENANT_PAYMENT_AMOUNT_EXCEEDS_AVAILABLE", exception.Code);
    }

    [Fact]
    public async Task TenantReport_CreatesPaymentAndReceiptTogether()
    {
        var seed = await SeedAsync();

        await CreateService().ReportTenantPaymentAsync(new ReportTenantPaymentInput(
            seed.Tenant.Id,
            seed.Charge.Id,
            new DateTime(2026, 2, 2),
            400m,
            PaymentChannel.BankTransfer,
            "Test ödeme bildirimi",
            seed.User.Id,
            "dekont.pdf",
            "application/pdf",
            [1, 2, 3],
            seed.LineItem.Id));

        var payment = await _context.PaymentAllocations
            .OrderByDescending(item => item.Id)
            .FirstAsync(item => item.ChargeId == seed.Charge.Id);
        var document = await _context.Belgeler
            .Include(item => item.Content)
            .SingleAsync(item => item.OwnerType == DocumentOwnerType.Payment
                && item.OwnerId == payment.Id);

        Assert.Equal(PaymentStatus.PendingApproval, payment.Status);
        Assert.Equal(seed.LineItem.Id, payment.ChargeLineItemId);
        Assert.Equal(seed.StoreAccountId, payment.StoreAccountId);
        Assert.Equal("dekont.pdf", document.FileName);
        Assert.Equal(new byte[] { 1, 2, 3 }, document.Content!.Content);
    }

    [Fact]
    public async Task GetPagedList_PeriodFromTo_FiltersByChargePeriodNotPaymentDate()
    {
        var seed = await SeedAsync();

        // İkinci tahakkuk: dönemi farklı (2025-06), ama ödeme tarihi BİRİNCİ tahakkukla aynı gün —
        // bu, PeriodFrom/PeriodTo'nun PaymentDate'ten bağımsız çalıştığını kanıtlamak için kasıtlı.
        var otherCharge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = seed.Tenant.Id,
            SpaceId = seed.Space.Id,
            LeaseId = seed.Lease.Id,
            PeriodStart = new DateTime(2025, 6, 1),
            PeriodEnd = new DateTime(2025, 6, 30),
            DueDate = new DateTime(2025, 7, 5),
            ExpectedAmount = 200m,
            TotalAmount = 200m,
            PaidAmount = 0m,
            Status = ChargeStatus.Pending
        };
        _context.Charges.Add(otherCharge);
        await _context.SaveChangesAsync();
        var otherLineItem = new ChargeLineItem
        {
            ChargeId = otherCharge.Id,
            ChargeTypeId = seed.ChargeType.Id,
            Description = "Diğer dönem kalemi",
            Amount = 200m,
            TotalAmount = 200m
        };
        _context.ChargeLineItems.Add(otherLineItem);
        await _context.SaveChangesAsync();

        var samePaymentDate = new DateTime(2026, 2, 1);
        _context.PaymentAllocations.AddRange(
            new PaymentAllocation
            {
                EntryDate = TestBusinessClock.Create().Now,
                PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
                ChargeId = seed.Charge.Id,
                ChargeLineItemId = seed.LineItem.Id,
                StoreAccountId = seed.StoreAccountId,
                LeaseId = seed.Lease.Id,
                CreatedByUserId = seed.User.Id,
                PaymentDate = samePaymentDate,
                Amount = 100m,
                PaymentChannel = PaymentChannel.Eft,
                Status = PaymentStatus.Approved
            },
            new PaymentAllocation
            {
                EntryDate = TestBusinessClock.Create().Now,
                PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
                ChargeId = otherCharge.Id,
                ChargeLineItemId = otherLineItem.Id,
                StoreAccountId = seed.StoreAccountId,
                LeaseId = seed.Lease.Id,
                CreatedByUserId = seed.User.Id,
                PaymentDate = samePaymentDate,
                Amount = 200m,
                PaymentChannel = PaymentChannel.Eft,
                Status = PaymentStatus.Approved
            });
        await _context.SaveChangesAsync();

        var repository = new PaymentAllocationRepository(_context);
        var result = await repository.GetPagedListAsync(
            new TableQuery { PeriodFrom = new DateTime(2026, 1, 1), PeriodTo = new DateTime(2026, 1, 31) },
            null,
            new SpaceAccessScope(false, [seed.Space.Path]));

        var item = Assert.Single(result.Items);
        Assert.Equal(seed.Charge.Id, item.ChargeId);
        Assert.Equal(100m, item.Amount);
    }

    [Fact]
    public async Task TenantChargeList_IsTenantScopedAndCalculatesOverdueDynamically()
    {
        var seed = await SeedAsync();
        _context.PaymentAllocations.Add(new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = seed.Charge.Id,
            ChargeLineItemId = seed.LineItem.Id,
            StoreAccountId = seed.StoreAccountId,
            LeaseId = seed.Lease.Id,
            CreatedByUserId = seed.User.Id,
            PaymentDate = new DateTime(2026, 2, 1),
            Amount = 250m,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.PendingApproval
        });
        await _context.SaveChangesAsync();

        var repository = new ChargeRepository(_context);
        var query = new TenantChargeQueryInput(1, 10, null, "gecikti", null, null, null);
        var result = await repository.GetTenantPagedListAsync(
            new GetTenantChargeIndexInput(seed.Tenant.Id, new DateTime(2026, 3, 1), query),
            new SpaceAccessScope(true, []));
        var otherTenantResult = await repository.GetTenantPagedListAsync(
            new GetTenantChargeIndexInput(seed.Tenant.Id + 1, new DateTime(2026, 3, 1), query),
            new SpaceAccessScope(true, []));

        var directSpaceScopeResult = await repository.GetTenantPagedListAsync(
            new GetTenantChargeIndexInput(
                seed.Tenant.Id,
                new DateTime(2026, 3, 1),
                query),
            new SpaceAccessScope(false, [seed.Space.Path]));
        var outsideScopeResult = await repository.GetTenantPagedListAsync(
            new GetTenantChargeIndexInput(
                seed.Tenant.Id,
                new DateTime(2026, 3, 1),
                query),
            new SpaceAccessScope(false, []));

        var item = Assert.Single(result.Items);
        Assert.Equal(ChargeStatus.Overdue, item.Status);
        Assert.Equal(250m, item.PendingPaymentAmount);
        Assert.Empty(otherTenantResult.Items);
        Assert.Empty(outsideScopeResult.Items);
        Assert.Single(directSpaceScopeResult.Items);
        Assert.Equal(ChargeStatus.Pending, seed.Charge.Status);
    }
}
