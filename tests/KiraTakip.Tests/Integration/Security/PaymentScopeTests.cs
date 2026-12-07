using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Data;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Payments;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class PaymentScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private PaymentService Service(PermissionScopeContext scope)
    {
        var unitOfWork = new UnitOfWork(Ctx);
        var paymentRepository = new PaymentAllocationRepository(Ctx);
        var lineItemRepository = new ChargeLineItemRepository(Ctx);
        var chargeService = new ChargeService(
            new ChargeRepository(Ctx), new PaymentAllocationRepository(Ctx), new LeaseRepository(Ctx, TestBusinessClock.Create()),
            lineItemRepository, scope, unitOfWork, TestBusinessClock.Create());
        var documentService = new DocumentService(
            new DocumentRepository(Ctx), new DocumentContentRepository(Ctx), new DocumentTypeRepository(Ctx),
            new TenantRepository(Ctx, TestBusinessClock.Create()), new LeaseRepository(Ctx, TestBusinessClock.Create()), paymentRepository,
            new PaymentTestDocumentAccessPolicy(), scope, new PaymentTestUserContext(), unitOfWork, TestBusinessClock.Create());
        return new PaymentService(
            paymentRepository, unitOfWork, chargeService, documentService, lineItemRepository,
            new PaymentStoreResolver(new PaymentStoreRoutingRepository(Ctx)), new PaymentBusinessRules(), scope, TestBusinessClock.Create(), new TestOperationalPolicyProvider());
    }

    private Task<PaymentStatus> StoredStatusAsync(int paymentId)
        => Ctx.PaymentAllocations.AsNoTracking()
            .Where(payment => payment.Id == paymentId).Select(payment => payment.Status).SingleAsync();

    [Fact]
    public async Task List_GlobalUser_SeesAllPayments()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeGlobal());
        var expected = matrix.Sites.Select(site => site.Payment.Id).ToArray();

        ScopeAssert.Contains((await service.GetAllAsync(new GetPaymentsInput())).Select(item => item.Id), expected);
        var page = await service.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 1000 }));
        ScopeAssert.Contains(page.Items.Select(item => item.Id), expected);
    }

    [Fact]
    public async Task List_RootScope_SeesOnlySubtreeNotSiblingOrNumericPrefixRoot()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());
        var expected = new[] { matrix.A1.Payment.Id, matrix.A2.Payment.Id };

        ScopeAssert.Exactly((await service.GetAllAsync(new GetPaymentsInput())).Select(item => item.Id), expected);
        var page = await service.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 100 }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), expected);
        Assert.Equal(expected.Length, page.Total);
    }

    [Fact]
    public async Task List_LeafScope_HidesSiblingBranch()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA1());

        ScopeAssert.Exactly((await service.GetAllAsync(new GetPaymentsInput())).Select(item => item.Id), matrix.A1.Payment.Id);
        var page = await service.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 100 }));
        ScopeAssert.Exactly(page.Items.Select(item => item.Id), matrix.A1.Payment.Id);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_ZeroRootScope_SeesNothing()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeNone());

        Assert.Empty(await service.GetAllAsync(new GetPaymentsInput()));
        var page = await service.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 100 }));
        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task GetById_InScopeReturnsPayment_OutOfScopeAndZeroRootReturnNull()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());

        Assert.NotNull(await service.GetByIdAsync(new GetPaymentByIdInput(matrix.A1.Payment.Id)));
        Assert.Null(await service.GetByIdAsync(new GetPaymentByIdInput(matrix.B.Payment.Id)));
        Assert.Null(await service.GetByIdAsync(new GetPaymentByIdInput(matrix.Prefix.Payment.Id)));
        Assert.Null(await Service(matrix.ScopeNone()).GetByIdAsync(new GetPaymentByIdInput(matrix.A1.Payment.Id)));
        Assert.NotNull(await Service(matrix.ScopeGlobal()).GetByIdAsync(new GetPaymentByIdInput(matrix.B.Payment.Id)));
    }

    [Fact]
    public async Task Create_OutOfScopeCharge_IsForbiddenAndDbUnchanged()
    {
        var matrix = await SeedAsync();
        var before = await Ctx.PaymentAllocations.CountAsync(payment => payment.ChargeId == matrix.B.Charge.Id);

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA()).CreateAsync(new CreatePaymentInput(
                matrix.B.Charge.Id, new DateTime(2026, 2, 2), 100m, PaymentChannel.Eft, PaymentSourceType.Manual,
                null, matrix.UserId, matrix.B.LineItem.Id)),
            ErrorType.Forbidden, "CHARGE_FORBIDDEN");

        Assert.Equal(before, await Ctx.PaymentAllocations.CountAsync(payment => payment.ChargeId == matrix.B.Charge.Id));
    }

    [Fact]
    public async Task ApproveAndReject_OutOfScopePayment_AreNotFoundAndStatusUnchanged()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA());

        await ScopeAssert.RejectsAsync(
            () => service.ApproveAsync(new ApprovePaymentInput(matrix.B.Payment.Id, matrix.UserId)),
            ErrorType.NotFound, "PAYMENT_NOT_FOUND");
        await ScopeAssert.RejectsAsync(
            () => service.RejectAsync(new RejectPaymentInput(matrix.Prefix.Payment.Id, "Yetkisiz")),
            ErrorType.NotFound, "PAYMENT_NOT_FOUND");

        Assert.Equal(PaymentStatus.PendingApproval, await StoredStatusAsync(matrix.B.Payment.Id));
        Assert.Equal(PaymentStatus.PendingApproval, await StoredStatusAsync(matrix.Prefix.Payment.Id));
    }

    [Fact]
    public async Task Approve_InScopePayment_Succeeds()
    {
        var matrix = await SeedAsync();

        await Service(matrix.ScopeA1()).ApproveAsync(new ApprovePaymentInput(matrix.A1.Payment.Id, matrix.UserId));

        Assert.Equal(PaymentStatus.Approved, await StoredStatusAsync(matrix.A1.Payment.Id));
    }

    [Fact]
    public async Task Create_WithExplicitLineItem_BindsSelectedLineItem()
    {
        var matrix = await SeedAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var secondType = new ChargeType
        {
            Name = $"İkinci Kalem {suffix}",
            Code = $"SK2_{suffix}",
            IsActive = true,
            SortOrder = 5000,
            Behavior = ChargeTypeBehavior.UserManual
        };
        Ctx.ChargeTypes.Add(secondType);
        await Ctx.SaveChangesAsync();
        var storeId = await Ctx.StoreAccounts
            .Where(account => account.Id == matrix.StoreAccountId).Select(account => account.StoreId).SingleAsync();
        var charge = matrix.A1.Charge;
        var secondItem = new ChargeLineItem
        {
            ChargeId = charge.Id,
            ChargeTypeId = secondType.Id,
            Description = "Ödenmemiş kalem",
            Amount = 500m,
            TotalAmount = 500m
        };
        Ctx.ChargeLineItems.Add(secondItem);
        Ctx.PaymentStoreRoutings.AddRange(
            new PaymentStoreRouting { ChargeTypeId = secondType.Id, SpaceId = null, StoreId = storeId, IsActive = true },
            new PaymentStoreRouting { ChargeTypeId = matrix.ChargeType.Id, SpaceId = null, StoreId = storeId, IsActive = true });
        Ctx.PaymentAllocations.Add(new PaymentAllocation
        {
            EntryDate = TestBusinessClock.Create().Now,
            PaymentNo = $"TEST-{Guid.NewGuid():N}"[..20],
            ChargeId = charge.Id,
            ChargeLineItemId = matrix.A1.LineItem.Id,
            StoreAccountId = matrix.StoreAccountId,
            CreatedByUserId = matrix.UserId,
            PaymentDate = new DateTime(2026, 2, 1),
            Amount = 500m,
            PaymentChannel = PaymentChannel.Eft,
            Status = PaymentStatus.Approved
        });
        await Ctx.SaveChangesAsync();

        var paymentId = await Service(matrix.ScopeGlobal()).CreateAsync(new CreatePaymentInput(
            charge.Id, new DateTime(2026, 2, 2), 200m, PaymentChannel.Eft, PaymentSourceType.Manual,
            null, matrix.UserId, secondItem.Id));

        var created = await Ctx.PaymentAllocations.AsNoTracking().SingleAsync(payment => payment.Id == paymentId);
        Assert.Equal(secondItem.Id, created.ChargeLineItemId);
    }

    [Fact]
    public async Task NumericPrefixScope_HidesPrefixRootPayments()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeNumericPrefix());
        var hidden = matrix.Prefix.Payment.Id;

        Assert.DoesNotContain(hidden, (await service.GetAllAsync(new GetPaymentsInput())).Select(item => item.Id));
        var page = await service.GetPagedAsync(new GetPagedPaymentsInput(new TableQuery { Size = 1000 }));
        Assert.DoesNotContain(hidden, page.Items.Select(item => item.Id));
        Assert.Null(await service.GetByIdAsync(new GetPaymentByIdInput(hidden)));
        await ScopeAssert.RejectsAsync(
            () => service.ApproveAsync(new ApprovePaymentInput(hidden, matrix.UserId)),
            ErrorType.NotFound, "PAYMENT_NOT_FOUND");
        Assert.Equal(PaymentStatus.PendingApproval, await StoredStatusAsync(hidden));
    }
}
