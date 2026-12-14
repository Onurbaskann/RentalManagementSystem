using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Data;
using KiraTakip.Domain.Common;
using KiraTakip.Domain.Payments;
using KiraTakip.Services.Documents;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Models.Dtos.Payment;
using KiraTakip.Models.Dtos.PaymentStoreRouting;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.Document;

namespace KiraTakip.Services.Payments;

public class PaymentService(
    IPaymentAllocationRepository paymentRepository,
    IUnitOfWork unitOfWork,
    IChargeService chargeService,
    IDocumentService documentService,
    IChargeLineItemRepository chargeLineItemRepository,
    IPaymentStoreResolver storeResolver,
    IPaymentBusinessRules paymentBusinessRules,
    IPermissionScopeReader scopeReader,
    IBusinessClock clock,
    IOperationalPolicyProvider operationalPolicyProvider) : IPaymentService, ITransactionalService
{
    // K: kapsam işlem anında reader'dan okunur.
    public Task<List<PaymentListItemDto>> GetAllAsync(GetPaymentsInput input)
        => paymentRepository.GetListAsync(
            input.ChargeId,
            scopeReader.SpaceScope);

    public Task<PagedResult<PaymentListItemDto>> GetPagedAsync(GetPagedPaymentsInput input)
        => paymentRepository.GetPagedListAsync(
            input.Query,
            input.ChargeId,
            scopeReader.SpaceScope);

    public Task<PaymentDetailDto?> GetByIdAsync(GetPaymentByIdInput input)
        => paymentRepository.GetDetailsAsync(
            input.PaymentId,
            scopeReader.SpaceScope);

    public async Task<ChargeDetailDto> GetCreationContextAsync(GetPaymentCreationContextInput input)
    {
        var charge = Guard.NotFound(
            await chargeService.GetDetailsAsync(new GetChargeDetailsInput(input.ChargeId)),
            "Tahakkuk bulunamadı.",
            "PAYMENT_CHARGE_NOT_FOUND");

        var eligibility = PaymentChargeEligibilityPolicy.CheckEligibility(
            charge.Status,
            charge.TotalAmount,
            charge.PaidAmount);

        Guard.Conflict(
            eligibility == ChargePaymentEligibility.Cancelled,
            "İptal edilmiş tahakkuka ödeme eklenemez.",
            "PAYMENT_CHARGE_CANCELLED");
        Guard.Conflict(
            eligibility == ChargePaymentEligibility.NoRemainingBalance,
            "Tahakkukun kalan borcu bulunmuyor.",
            "PAYMENT_CHARGE_PAID");

        return charge;
    }

    public async Task<int> CreateAsync(CreatePaymentInput input)
    {
        EnsureManualPaymentFields(input.PaymentDate, input.PaymentChannel, input.ChargeLineItemId, input.Amount);
        Guard.InvalidField(
            !PaymentInputRules.IsValidPosReferenceNo(input.PosReferenceNo),
            nameof(input.PosReferenceNo),
            $"POS referans no en fazla {PaymentInputRules.PosReferenceNoMaxLength} karakter olabilir.",
            "Payment.PosReferenceNoTooLong");

        var charge = await GetCreationContextAsync(
            new GetPaymentCreationContextInput(input.ChargeId));

        var lineItemId = input.ChargeLineItemId!.Value;
        await chargeLineItemRepository.AcquirePaymentLockAsync(lineItemId);
        Guard.Conflict(
            await chargeLineItemRepository.IsChargeCancelledAsync(lineItemId),
            "İptal edilmiş tahakkuka ödeme eklenemez.",
            "PAYMENT_CHARGE_CANCELLED");

        var balance = Guard.NotFound(
            await chargeLineItemRepository.GetPaymentBalanceAsync(lineItemId),
            "Tahakkuk kalemi bulunamadı.",
            "PAYMENT_LINE_ITEM_NOT_FOUND");
        paymentBusinessRules.EnsureLineItemBelongsToCharge(balance, input.ChargeId);
        paymentBusinessRules.EnsureLineItemPayable(balance);
        paymentBusinessRules.EnsureAdminAmountWithinAvailable(balance, input.Amount);

        var storeAccountId = await ResolveStoreAccountIdAsync(balance.ChargeTypeId, balance.SpaceIdForRouting);

        var payment =new PaymentAllocation
        {
            PaymentNo = await GeneratePaymentNoAsync(),
            ChargeId = input.ChargeId,
            ChargeLineItemId = balance.ChargeLineItemId,
            StoreAccountId = storeAccountId,
            LeaseId = charge.LeaseId,
            PaymentDate = input.PaymentDate,
            Amount = input.Amount,
            PaymentChannel = input.PaymentChannel,
            PaymentSourceType = input.PaymentSourceType,
            PosReferenceNo = input.PosReferenceNo,
            Description = input.Description,
            CreatedByUserId = input.CreatedByUserId,
            EntryDate = clock.Now,
            Status = PaymentStatus.PendingApproval
        };

        await paymentRepository.AddAsync(payment);
        await unitOfWork.SaveChangesAsync();

        return payment.Id;
    }

    public async Task ReportTenantPaymentAsync(ReportTenantPaymentInput input)
    {
        EnsureManualPaymentFields(input.PaymentDate, input.PaymentChannel, input.ChargeLineItemId, input.Amount);
        DocumentInputGuard.Ensure(
            new UploadDocumentInput(
                DocumentOwnerType.Payment,
                0,
                0,
                input.ReceiptFileName,
                input.ReceiptMimeType,
                input.ReceiptContent),
            "Receipt");

        var charge = await chargeService.GetTenantDetailsAsync(
            new GetTenantChargeDetailsInput(
                input.ChargeId,
                input.TenantId));
        var eligibility = PaymentChargeEligibilityPolicy.CheckEligibility(
            charge.Status,
            charge.TotalAmount,
            charge.PaidAmount);

        Guard.Conflict(
            eligibility == ChargePaymentEligibility.Cancelled,
            "İptal edilmiş tahakkuka ödeme eklenemez.",
            "TENANT_PAYMENT_CHARGE_CANCELLED");
        Guard.Conflict(
            eligibility == ChargePaymentEligibility.NoRemainingBalance,
            "Tahakkukun kalan borcu bulunmuyor.",
            "TENANT_PAYMENT_CHARGE_PAID");

        var lineItemId = input.ChargeLineItemId!.Value;
        await chargeLineItemRepository.AcquirePaymentLockAsync(lineItemId);
        Guard.Conflict(
            await chargeLineItemRepository.IsChargeCancelledAsync(lineItemId),
            "İptal edilmiş tahakkuka ödeme eklenemez.",
            "TENANT_PAYMENT_CHARGE_CANCELLED");

        var balance = Guard.NotFound(
            await chargeLineItemRepository.GetPaymentBalanceAsync(lineItemId),
            "Tahakkuk kalemi bulunamadı.",
            "PAYMENT_LINE_ITEM_NOT_FOUND");
        paymentBusinessRules.EnsureLineItemBelongsToCharge(balance, input.ChargeId);
        paymentBusinessRules.EnsureLineItemPayable(balance);
        paymentBusinessRules.EnsureTenantAmountWithinAvailable(balance, input.Amount);

        var storeAccountId = await ResolveStoreAccountIdAsync(balance.ChargeTypeId, balance.SpaceIdForRouting);

        var receiptType = Guard.NotFound(
            (await documentService.GetTypesAsync(
                new GetDocumentTypesInput(DocumentOwnerType.Payment)))
                .FirstOrDefault(type => type.IsSystem),
            "Ödeme dekontu belge türü bulunamadı.",
            "TENANT_PAYMENT_RECEIPT_TYPE_NOT_FOUND");

        var payment = new PaymentAllocation
        {
            PaymentNo = await GeneratePaymentNoAsync(),
            ChargeId = input.ChargeId,
            ChargeLineItemId = balance.ChargeLineItemId,
            StoreAccountId = storeAccountId,
            LeaseId = charge.LeaseId,
            PaymentDate = input.PaymentDate,
            Amount = input.Amount,
            PaymentChannel = input.PaymentChannel,
            PaymentSourceType = PaymentSourceType.Manual,
            Description = input.Description,
            CreatedByUserId = input.CreatedByUserId,
            EntryDate = clock.Now,
            Status = PaymentStatus.PendingApproval
        };

        await paymentRepository.AddAsync(payment);
        await unitOfWork.SaveChangesAsync();

        await documentService.AttachToCreatedRecordAsync(new UploadDocumentInput(
            DocumentOwnerType.Payment,
            payment.Id,
            receiptType.Id,
            input.ReceiptFileName,
            input.ReceiptMimeType,
            input.ReceiptContent,
            InvalidateOld: false));
    }

    public async Task ApproveAsync(ApprovePaymentInput input)
    {
        var lineItemId = await paymentRepository.GetChargeLineItemIdAsync(input.PaymentId)
            ?? throw new BusinessException("Ödeme bulunamadı.", ErrorType.NotFound, "PAYMENT_NOT_FOUND");
        await chargeLineItemRepository.AcquirePaymentLockAsync(lineItemId);

        var payment = Guard.NotFound(
            await paymentRepository.GetForDecisionAsync(
                input.PaymentId,
                scopeReader.SpaceScope),
            "Ödeme bulunamadı.",
            "PAYMENT_NOT_FOUND");
        Guard.Conflict(
            !PaymentStatusTransitionPolicy.CanTransition(payment.Status, PaymentStatus.Approved),
            "Yalnızca onay bekleyen ödeme onaylanabilir.",
            "PAYMENT_NOT_PENDING");

        var balance = Guard.NotFound(
            await chargeLineItemRepository.GetPaymentBalanceAsync(payment.ChargeLineItemId),
            "Tahakkuk kalemi bulunamadı.",
            "PAYMENT_LINE_ITEM_NOT_FOUND");
        paymentBusinessRules.EnsureApprovalWithinRemaining(balance, payment.Amount);

        payment.Status = PaymentStatus.Approved;
        payment.ApprovedByUserId = input.ApprovedByUserId;
        payment.ApprovalDate = clock.Now;
        await paymentRepository.UpdateAsync(payment);
        await unitOfWork.SaveChangesAsync();

        await chargeService.UpdatePaidAmountAsync(
            new UpdateChargePaidAmountInput(payment.ChargeId, payment.ChargeLineItemId));
    }

    public async Task RejectAsync(RejectPaymentInput input)
    {
        Guard.InvalidField(
            !FieldRules.IsRequired(input.Reason),
            nameof(input.Reason),
            "Red nedeni zorunludur.",
            "Payment.RejectionReasonRequired");
        Guard.InvalidField(
            !PaymentInputRules.IsValidRejectionReason(input.Reason),
            nameof(input.Reason),
            $"Red nedeni en fazla {PaymentInputRules.RejectionReasonMaxLength} karakter olabilir.",
            "Payment.RejectionReasonTooLong");

        var lineItemId = await paymentRepository.GetChargeLineItemIdAsync(input.PaymentId)
            ?? throw new BusinessException("Ödeme bulunamadı.", ErrorType.NotFound, "PAYMENT_NOT_FOUND");
        await chargeLineItemRepository.AcquirePaymentLockAsync(lineItemId);

        var payment = Guard.NotFound(
            await paymentRepository.GetForDecisionAsync(
                input.PaymentId,
                scopeReader.SpaceScope),
            "Ödeme bulunamadı.",
            "PAYMENT_NOT_FOUND");
        Guard.Conflict(
            !PaymentStatusTransitionPolicy.CanTransition(payment.Status, PaymentStatus.Rejected),
            "Yalnızca onay bekleyen ödeme reddedilebilir.",
            "PAYMENT_NOT_PENDING");

        payment.Status = PaymentStatus.Rejected;
        payment.RejectionReason = input.Reason;
        await paymentRepository.UpdateAsync(payment);
        await unitOfWork.SaveChangesAsync();

        await chargeService.UpdatePaidAmountAsync(
            new UpdateChargePaidAmountInput(payment.ChargeId, payment.ChargeLineItemId));
    }

    private async Task<string> GeneratePaymentNoAsync()
    {
        var existingPaymentNos = await paymentRepository.GetExistingPaymentNosAsync();
        var usedPaymentNos = existingPaymentNos.ToHashSet();

        if (PaymentNumberPolicy.TryGenerateNextPaymentNo(usedPaymentNos, out var paymentNo))
            return paymentNo;

        throw new BusinessException(
            "Ödeme No üretilemedi.",
            ErrorType.Failure,
            "Payment.NumberGenerationFailed");
    }

    private async Task<int?> ResolveStoreAccountIdAsync(int chargeTypeId, int? spaceId)
    {
        if (!operationalPolicyProvider.IsOnlinePaymentEnabled())
            return null;

        return (await storeResolver.ResolveAsync(new ResolvePaymentStoreInput(chargeTypeId, spaceId))).StoreAccountId;
    }

    private void EnsureManualPaymentFields(
        DateTime paymentDate,
        PaymentChannel paymentChannel,
        int? chargeLineItemId,
        decimal amount)
    {
        Guard.InvalidField(
            !PaymentInputRules.IsAmountAtLeastMin(amount),
            "Amount",
            PaymentInputRules.AmountMinMessage,
            "Payment.AmountTooSmall");
        Guard.InvalidField(
            !PaymentInputRules.HasValidAmountDecimals(amount),
            "Amount",
            PaymentInputRules.AmountDecimalsMessage,
            "Payment.AmountTooManyDecimals");
        Guard.InvalidField(
            !PaymentInputRules.IsPaymentDateProvided(paymentDate),
            "PaymentDate",
            "Ödeme tarihi zorunludur.",
            "Payment.PaymentDateRequired");
        Guard.InvalidField(
            !PaymentInputRules.IsValidChannel(paymentChannel),
            "PaymentChannel",
            "Geçerli bir ödeme kanalı seçilmelidir.",
            "Payment.PaymentChannelInvalid");
        Guard.InvalidField(
            paymentChannel == PaymentChannel.Card && !operationalPolicyProvider.IsOnlinePaymentEnabled(),
            "PaymentChannel",
            "Sanal POS kapalıyken kart ödeme kanalı seçilemez.",
            "Payment.PaymentChannelCardDisabled");
        Guard.InvalidField(
            !PaymentInputRules.IsLineItemSelected(chargeLineItemId),
            "ChargeLineItemId",
            "Ödeme yapılacak tahakkuk kalemi seçilmelidir.",
            "Payment.ChargeLineItemRequired");
    }
}
