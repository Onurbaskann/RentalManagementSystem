using Castle.DynamicProxy;
using KiraTakip.Data;
using KiraTakip.Domain.Payments;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Documents;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Documents;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Payments;
using KiraTakip.Tests.Integration.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KiraTakip.Tests.Integration.Payments;

[Collection("Database collection")]
public sealed class PaymentInputRulesServiceTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime Date = new(2026, 2, 2);

    private PaymentService Service(IPaymentStoreResolver? resolver = null)
    {
        var scope = TestScopes.Global();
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
            resolver ?? new PaymentStoreResolver(new PaymentStoreRoutingRepository(Ctx)), new PaymentBusinessRules(), scope, TestBusinessClock.Create(), new TestOperationalPolicyProvider());
    }

    private static CreatePaymentInput CreateInput(ScopeMatrix matrix) => new(
        matrix.A1.Charge.Id, Date, 100m, PaymentChannel.Eft, PaymentSourceType.Manual,
        null, matrix.UserId, matrix.A1.LineItem.Id);

    private static ReportTenantPaymentInput ReportInput(ScopeMatrix matrix) => new(
        matrix.A1.Tenant.Id, matrix.A1.Charge.Id, Date, 100m, PaymentChannel.BankTransfer, null,
        matrix.UserId, "dekont.pdf", "application/pdf", [1, 2, 3], matrix.A1.LineItem.Id);

    private async Task AssertRejectsAsync(Func<Task> action, string code, string field)
    {
        var before = await Ctx.PaymentAllocations.CountAsync();
        var documentsBefore = await Ctx.Belgeler.CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(action);

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        Ctx.ChangeTracker.Clear();
        Assert.Equal(before, await Ctx.PaymentAllocations.CountAsync());
        Assert.Equal(documentsBefore, await Ctx.Belgeler.CountAsync());
    }

    [Fact]
    public async Task Create_DefaultPaymentDate_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().CreateAsync(CreateInput(matrix) with { PaymentDate = default }),
            "Payment.PaymentDateRequired", "PaymentDate");
    }

    [Fact]
    public async Task Create_UndefinedChannel_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().CreateAsync(CreateInput(matrix) with { PaymentChannel = (PaymentChannel)999 }),
            "Payment.PaymentChannelInvalid", "PaymentChannel");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Create_MissingLineItem_RejectedWithoutAutoSelection(int? lineItemId)
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().CreateAsync(CreateInput(matrix) with { ChargeLineItemId = lineItemId }),
            "Payment.ChargeLineItemRequired", "ChargeLineItemId");
    }

    [Fact]
    public async Task Create_PosReferenceNoTooLong_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().CreateAsync(CreateInput(matrix) with
            {
                PosReferenceNo = new string('x', PaymentInputRules.PosReferenceNoMaxLength + 1)
            }),
            "Payment.PosReferenceNoTooLong", "PosReferenceNo");
    }

    [Theory]
    [InlineData("0.009", "Payment.AmountTooSmall")]
    [InlineData("0.001", "Payment.AmountTooSmall")]
    [InlineData("0", "Payment.AmountTooSmall")]
    [InlineData("1.001", "Payment.AmountTooManyDecimals")]
    [InlineData("0.019", "Payment.AmountTooManyDecimals")]
    public async Task Create_InvalidAmount_RejectedWithoutWrite(string amount, string code)
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().CreateAsync(CreateInput(matrix) with { Amount = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture) }),
            code, "Amount");
    }

    [Theory]
    [InlineData("0.009", "Payment.AmountTooSmall")]
    [InlineData("0.001", "Payment.AmountTooSmall")]
    [InlineData("1.001", "Payment.AmountTooManyDecimals")]
    public async Task Report_InvalidAmount_RejectedWithoutWrite(string amount, string code)
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().ReportTenantPaymentAsync(ReportInput(matrix) with { Amount = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture) }),
            code, "Amount");
    }

    private async Task<IPaymentStoreResolver> FixedResolverAsync(ScopeMatrix matrix)
        => new FixedPaymentStoreResolver(
            await Ctx.StoreAccounts.Where(account => account.Id == matrix.StoreAccountId)
                .Select(account => account.StoreId).SingleAsync(),
            matrix.StoreAccountId);

    [Fact]
    public async Task Create_MinimumAmount_AcceptedAndStoredExactly()
    {
        var matrix = await SeedAsync();

        var id = await Service(await FixedResolverAsync(matrix)).CreateAsync(CreateInput(matrix) with { Amount = PaymentInputRules.AmountMin });

        Ctx.ChangeTracker.Clear();
        Assert.Equal(0.01m, await Ctx.PaymentAllocations.AsNoTracking()
            .Where(item => item.Id == id).Select(item => item.Amount).SingleAsync());
    }

    [Fact]
    public async Task Report_MinimumAmount_AcceptedAndStoredExactly()
    {
        var matrix = await SeedAsync();
        var before = await Ctx.PaymentAllocations.CountAsync(item => item.ChargeId == matrix.A1.Charge.Id);

        await Service(await FixedResolverAsync(matrix)).ReportTenantPaymentAsync(ReportInput(matrix) with { Amount = PaymentInputRules.AmountMin });

        Ctx.ChangeTracker.Clear();
        var stored = await Ctx.PaymentAllocations.AsNoTracking()
            .Where(item => item.ChargeId == matrix.A1.Charge.Id && item.Amount == 0.01m).CountAsync();
        Assert.Equal(1, stored);
        Assert.Equal(before + 1, await Ctx.PaymentAllocations.CountAsync(item => item.ChargeId == matrix.A1.Charge.Id));
    }

    [Fact]
    public async Task Report_DefaultPaymentDate_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().ReportTenantPaymentAsync(ReportInput(matrix) with { PaymentDate = default }),
            "Payment.PaymentDateRequired", "PaymentDate");
    }

    [Fact]
    public async Task Report_UndefinedChannel_RejectedWithoutWrite()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().ReportTenantPaymentAsync(ReportInput(matrix) with { PaymentChannel = (PaymentChannel)999 }),
            "Payment.PaymentChannelInvalid", "PaymentChannel");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Report_MissingLineItem_RejectedWithoutAutoSelection(int? lineItemId)
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().ReportTenantPaymentAsync(ReportInput(matrix) with { ChargeLineItemId = lineItemId }),
            "Payment.ChargeLineItemRequired", "ChargeLineItemId");
    }

    [Fact]
    public async Task Report_EmptyReceipt_RejectedBeforeAllocationWritten()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().ReportTenantPaymentAsync(ReportInput(matrix) with { ReceiptContent = [] }),
            "Document.ContentEmpty", "Receipt");
    }

    [Fact]
    public async Task Report_ReceiptFileNameTooLong_RejectedBeforeAllocationWritten()
    {
        var matrix = await SeedAsync();
        var name = new string('a', 252) + ".pdf";
        await AssertRejectsAsync(
            () => Service().ReportTenantPaymentAsync(ReportInput(matrix) with { ReceiptFileName = name }),
            "Document.FileNameTooLong", "Receipt");
    }

    [Fact]
    public async Task Report_ReceiptMimeTypeTooLong_RejectedBeforeAllocationWritten()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().ReportTenantPaymentAsync(ReportInput(matrix) with { ReceiptMimeType = new string('m', 101) }),
            "Document.MimeTypeTooLong", "Receipt");
    }

    [Fact]
    public async Task Report_RejectedReceipt_ThroughTransactionalProxy_RejectedBeforeAllocation()
    {
        var matrix = await SeedAsync();
        var interceptor = new TransactionInterceptor(Ctx, NullLogger<TransactionInterceptor>.Instance);
        var proxy = new ProxyGenerator().CreateInterfaceProxyWithTarget<IPaymentService>(
            Service(), interceptor.ToInterceptor());

        await AssertRejectsAsync(
            () => proxy.ReportTenantPaymentAsync(ReportInput(matrix) with { ReceiptContent = [] }),
            "Document.ContentEmpty", "Receipt");
        Assert.Equal(1, await Ctx.PaymentAllocations.CountAsync(item => item.ChargeId == matrix.A1.Charge.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Reject_BlankReason_RejectedAndStatusUnchanged(string? reason)
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().RejectAsync(new RejectPaymentInput(matrix.A1.Payment.Id, reason!)),
            "Payment.RejectionReasonRequired", "Reason");
        Assert.Equal(PaymentStatus.PendingApproval, await StoredStatusAsync(matrix.A1.Payment.Id));
    }

    [Fact]
    public async Task Reject_ReasonOverLimit_RejectedAndStatusUnchanged()
    {
        var matrix = await SeedAsync();
        await AssertRejectsAsync(
            () => Service().RejectAsync(new RejectPaymentInput(
                matrix.A1.Payment.Id, new string('r', PaymentInputRules.RejectionReasonMaxLength + 1))),
            "Payment.RejectionReasonTooLong", "Reason");
        Assert.Equal(PaymentStatus.PendingApproval, await StoredStatusAsync(matrix.A1.Payment.Id));
    }

    [Fact]
    public async Task Reject_ReasonAtLimit_Accepted()
    {
        var matrix = await SeedAsync();
        var reason = new string('r', PaymentInputRules.RejectionReasonMaxLength);

        await Service().RejectAsync(new RejectPaymentInput(matrix.A1.Payment.Id, reason));

        Ctx.ChangeTracker.Clear();
        var stored = await Ctx.PaymentAllocations.AsNoTracking().SingleAsync(item => item.Id == matrix.A1.Payment.Id);
        Assert.Equal(PaymentStatus.Rejected, stored.Status);
        Assert.Equal(reason, stored.RejectionReason);
    }

    private async Task<PaymentStatus> StoredStatusAsync(int paymentId)
    {
        Ctx.ChangeTracker.Clear();
        return await Ctx.PaymentAllocations.AsNoTracking()
            .Where(item => item.Id == paymentId).Select(item => item.Status).SingleAsync();
    }
}
