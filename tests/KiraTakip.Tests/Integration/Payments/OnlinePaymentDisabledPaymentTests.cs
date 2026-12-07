using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

// Payment.OnlinePaymentEnabled kapalıyken ödeme girişi, kiracı bildirimi, dekont ve onay/red mağazasız çalışır.
[Collection("Database collection")]
public class OnlinePaymentDisabledPaymentTests : IDisposable
{
    private static readonly byte[] PdfContent = "%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF"u8.ToArray();
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public OnlinePaymentDisabledPaymentTests(DatabaseFixture fixture)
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

    [Fact]
    public async Task Create_WhenDisabled_SavesPaymentWithoutStoreAndCanBeApproved()
    {
        var seed = await SeedChargeWithoutRoutingAsync();
        var service = CreateService(onlinePaymentEnabled: false);

        var paymentId = await service.CreateAsync(new CreatePaymentInput(
            seed.ChargeId, Today, 400m, PaymentChannel.Eft, PaymentSourceType.Manual,
            null, seed.UserId, seed.LineItemId));
        await service.ApproveAsync(new ApprovePaymentInput(paymentId, seed.UserId));

        var payment = await _context.PaymentAllocations.AsNoTracking().SingleAsync(item => item.Id == paymentId);
        Assert.Null(payment.StoreAccountId);
        Assert.Equal(PaymentStatus.Approved, payment.Status);
        Assert.Equal(400m, (await _context.Charges.AsNoTracking().SingleAsync(item => item.Id == seed.ChargeId)).PaidAmount);
    }

    [Fact]
    public async Task Repository_WhenPaymentHasNoStore_ReturnsEmptyStoreFields()
    {
        var seed = await SeedChargeWithoutRoutingAsync();
        var paymentId = await CreateService(onlinePaymentEnabled: false).CreateAsync(new CreatePaymentInput(
            seed.ChargeId, Today, 100m, PaymentChannel.Cash, PaymentSourceType.Manual,
            null, seed.UserId, seed.LineItemId));
        var repository = new PaymentAllocationRepository(_context);

        var detail = await repository.GetDetailsAsync(paymentId, TestScopes.Global().SpaceScope);
        var list = await repository.GetListAsync(seed.ChargeId, TestScopes.Global().SpaceScope);
        var page = await repository.GetPagedListAsync(new TableQuery { Size = 50 }, seed.ChargeId, TestScopes.Global().SpaceScope);

        Assert.NotNull(detail);
        Assert.Null(detail.StoreAccountId);
        Assert.Equal(string.Empty, detail.StoreName);
        Assert.Equal(string.Empty, detail.StoreProviderCode);
        var listItem = Assert.Single(list);
        Assert.Null(listItem.StoreId);
        Assert.Equal(string.Empty, listItem.StoreName);
        Assert.Null(Assert.Single(page.Items).StoreId);
    }

    [Fact]
    public async Task TenantReport_WhenDisabled_SavesPaymentWithoutStoreAndReceiptAndCanBeRejected()
    {
        var seed = await SeedChargeWithoutRoutingAsync();
        var service = CreateService(onlinePaymentEnabled: false);

        await service.ReportTenantPaymentAsync(new ReportTenantPaymentInput(
            seed.TenantId, seed.ChargeId, Today, 250m, PaymentChannel.BankTransfer, "Havale",
            seed.UserId, "dekont.pdf", "application/pdf", PdfContent, seed.LineItemId));
        var payment = await _context.PaymentAllocations.AsNoTracking().SingleAsync(item => item.ChargeId == seed.ChargeId);
        await service.RejectAsync(new RejectPaymentInput(payment.Id, "Dekont okunamıyor"));

        Assert.Null(payment.StoreAccountId);
        Assert.True(await _context.Belgeler.AnyAsync(document =>
            document.OwnerType == DocumentOwnerType.Payment && document.OwnerId == payment.Id));
        Assert.Equal(
            PaymentStatus.Rejected,
            (await _context.PaymentAllocations.AsNoTracking().SingleAsync(item => item.Id == payment.Id)).Status);
    }

    [Fact]
    public async Task Create_WhenDisabled_RejectsCardChannel()
    {
        var seed = await SeedChargeWithoutRoutingAsync();
        var service = CreateService(onlinePaymentEnabled: false);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => service.CreateAsync(
            new CreatePaymentInput(seed.ChargeId, Today, 100m, PaymentChannel.Card, PaymentSourceType.Manual,
                null, seed.UserId, seed.LineItemId)));

        Assert.Equal("Payment.PaymentChannelCardDisabled", exception.Code);
        Assert.False(await _context.PaymentAllocations.AnyAsync(item => item.ChargeId == seed.ChargeId));
    }

    [Fact]
    public async Task TenantReport_WhenDisabled_RejectsCardChannel()
    {
        var seed = await SeedChargeWithoutRoutingAsync();
        var service = CreateService(onlinePaymentEnabled: false);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => service.ReportTenantPaymentAsync(
            new ReportTenantPaymentInput(seed.TenantId, seed.ChargeId, Today, 100m, PaymentChannel.Card, null,
                seed.UserId, "dekont.pdf", "application/pdf", PdfContent, seed.LineItemId)));

        Assert.Equal("Payment.PaymentChannelCardDisabled", exception.Code);
    }

    [Fact]
    public async Task Create_WhenEnabled_StillRequiresRouting()
    {
        var seed = await SeedChargeWithoutRoutingAsync();
        var service = CreateService(onlinePaymentEnabled: true);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => service.CreateAsync(
            new CreatePaymentInput(seed.ChargeId, Today, 100m, PaymentChannel.Eft, PaymentSourceType.Manual,
                null, seed.UserId, seed.LineItemId)));

        Assert.StartsWith("PAYMENT_ROUTING_", exception.Code);
    }

    private static DateTime Today => TestBusinessClock.Create().Today;

    private PaymentService CreateService(bool onlinePaymentEnabled)
    {
        var scopeReader = TestScopes.Global();
        var clock = TestBusinessClock.Create();
        var unitOfWork = new UnitOfWork(_context);
        var paymentRepository = new PaymentAllocationRepository(_context);
        var lineItemRepository = new ChargeLineItemRepository(_context);
        var chargeService = new ChargeService(
            new ChargeRepository(_context), new PaymentAllocationRepository(_context),
            new LeaseRepository(_context, clock), lineItemRepository, scopeReader, unitOfWork, clock);
        var documentService = new DocumentService(
            new DocumentRepository(_context), new DocumentContentRepository(_context), new DocumentTypeRepository(_context),
            new TenantRepository(_context, clock), new LeaseRepository(_context, clock), paymentRepository,
            new PaymentTestDocumentAccessPolicy(), scopeReader, new PaymentTestUserContext(), unitOfWork, clock);

        return new PaymentService(
            paymentRepository, unitOfWork, chargeService, documentService, lineItemRepository,
            new PaymentStoreResolver(new PaymentStoreRoutingRepository(_context)),
            new PaymentBusinessRules(), scopeReader, clock,
            new TestOperationalPolicyProvider(new OperationalPolicySettings { OnlinePaymentEnabled = onlinePaymentEnabled }));
    }

    private async Task<(int TenantId, int ChargeId, int LineItemId, string UserId)> SeedChargeWithoutRoutingAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), TenantNo = $"OPD-{suffix}", Name = $"Mağazasız Kiracı {suffix}" };
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid().ToString(),
            UserName = $"opd-{suffix}@test.local",
            NormalizedUserName = $"OPD-{suffix}@TEST.LOCAL",
            Email = $"opd-{suffix}@test.local",
            NormalizedEmail = $"OPD-{suffix}@TEST.LOCAL",
            EmailConfirmed = true,
            IsActive = true
        };
        var chargeType = new ChargeType
        {
            Name = $"Mağazasız Tip {suffix}",
            Code = $"OPD_{suffix}",
            IsActive = true,
            SortOrder = 10,
            Behavior = ChargeTypeBehavior.UserManual
        };
        _context.AddRange(tenant, user, chargeType);
        await _context.SaveChangesAsync();

        var space = await SpaceTestSeed.AddRootAsync(_context, $"Mağazasız Ofis {suffix}", 40m);
        var charge = new Charge
        {
            ChargeNo = $"OPD-{suffix}",
            TenantId = tenant.Id,
            SpaceId = space.Id,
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
                    Description = "Mağazasız kalem",
                    Amount = 1000m,
                    TotalAmount = 1000m
                }
            ]
        };
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();

        return (tenant.Id, charge.Id, charge.LineItems.Single().Id, user.Id);
    }
}
