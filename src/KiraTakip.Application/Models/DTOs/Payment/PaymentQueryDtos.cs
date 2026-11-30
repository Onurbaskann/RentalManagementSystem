using KiraTakip.Models.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Payment;

public record GetPaymentsInput(
    int? ChargeId = null);

public record GetPagedPaymentsInput(
    TableQuery Query,
    int? ChargeId = null);

public record GetPaymentByIdInput(
    int PaymentId);

public record GetPaymentCreationContextInput(
    int ChargeId);

public record CreatePaymentInput(
    int ChargeId,
    DateTime PaymentDate,
    decimal Amount,
    PaymentChannel PaymentChannel,
    PaymentSourceType PaymentSourceType,
    string? Description,
    string CreatedByUserId,
    int? ChargeLineItemId,
    string? PosReferenceNo = null);

public record ReportTenantPaymentInput(
    int TenantId,
    int ChargeId,
    DateTime PaymentDate,
    decimal Amount,
    PaymentChannel PaymentChannel,
    string? Description,
    string CreatedByUserId,
    string ReceiptFileName,
    string ReceiptMimeType,
    byte[] ReceiptContent,
    int? ChargeLineItemId);

public record ApprovePaymentInput(
    int PaymentId,
    string ApprovedByUserId);

public record RejectPaymentInput(
    int PaymentId,
    string Reason);
