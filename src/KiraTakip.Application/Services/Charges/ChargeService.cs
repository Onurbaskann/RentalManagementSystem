using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Models.Dtos.Charge;

namespace KiraTakip.Services.Charges;

public class ChargeService(
    IChargeRepository chargeRepository,
    IPaymentAllocationRepository paymentAllocationRepository,
    ILeaseRepository leaseRepository,
    IChargeLineItemRepository chargeLineItemRepository,
    IPermissionScopeReader scopeReader,
    IUnitOfWork unitOfWork,
    IBusinessClock clock) : IChargeService
{
    // ── Listeleme (K) ────────────────────────────────────────────────────
    public async Task<List<ChargeListItemDto>> GetListAsync(GetChargesInput input)
    {
        return await chargeRepository.GetListAsync(input.LeaseId, scopeReader.SpaceScope);
    }

    public async Task<PagedResult<ChargeListItemDto>> GetPagedAsync(GetChargesPageInput input)
    {
        return await chargeRepository.GetPagedListAsync(
            input.Query,
            input.LeaseId,
            scopeReader.SpaceScope,
            input.SpaceId);
    }

    // K: kayıt yoksa null (çağıran NotFound), kapsam dışıysa Forbidden.
    public async Task<ChargeDetailDto?> GetDetailsAsync(GetChargeDetailsInput input)
    {
        var charge = await chargeRepository.GetDetailsAsync(input.Id);
        if (charge == null) return null;

        Guard.Forbidden(
            !scopeReader.GlobalAccess
                && (string.IsNullOrEmpty(charge.SpacePath) || !scopeReader.IsSpaceInScope(charge.SpacePath)),
            "Bu tahakkuk için işlem yetkiniz bulunmuyor.",
            "CHARGE_FORBIDDEN");

        return charge;
    }

    // KT
    public async Task<ChargeDetailDto> GetTenantDetailsAsync(GetTenantChargeDetailsInput input)
        => Guard.NotFound(
            await chargeRepository.GetTenantDetailsAsync(
                input.ChargeId,
                input.TenantId,
                scopeReader.SpaceScope),
            "Tahakkuk bulunamadı.",
            "TENANT_CHARGE_NOT_FOUND");

    public Task<ChargeIndexOptionsDto> GetIndexOptionsAsync(GetChargeIndexOptionsInput input)
        => chargeRepository.GetIndexOptionsAsync(input, scopeReader.SpaceScope);

    public Task<CurrentLeaseChargeDto> GetCurrentLeaseChargeAsync(GetCurrentLeaseChargeInput input)
        => chargeRepository.GetCurrentLeaseChargeAsync(input);

    public Task<TenantLeaseChargeDataDto> GetTenantLeaseDataAsync(
        GetTenantLeaseChargeDataInput input)
        => chargeRepository.GetTenantLeaseDataAsync(input);

    public Task<ManualLeaseChargeSummaryDto> GetManualLeaseChargeSummaryAsync(
        GetManualLeaseChargeSummaryInput input)
        => chargeRepository.GetManualLeaseChargeSummaryAsync(input);

    public async Task<TenantChargeIndexDataDto> GetTenantChargeIndexAsync(
        GetTenantChargeIndexInput input)
    {
        var scope = scopeReader.SpaceScope;
        var charges = await chargeRepository.GetTenantPagedListAsync(input, scope);
        var overview = await chargeRepository.GetTenantChargeOverviewAsync(
            input.TenantId,
            input.Today,
            scope);
        var collectedAmount = await paymentAllocationRepository.GetTenantApprovedTotalAsync(
            input.TenantId,
            scope);
        var units = await leaseRepository.GetActiveLeaseSpacesByTenantIdAsync(
            input.TenantId,
            scope);

        return new TenantChargeIndexDataDto(
            charges,
            overview.TotalChargeAmount,
            collectedAmount,
            overview.RemainingDebtAmount,
            overview.OverdueRemainingAmount,
            units,
            overview.AvailableYears);
    }

    // ── Business: Gecikme Güncelleme (S, E4: kullanıcı kapsamından bağımsız sistem bakımı; reader okumaz) ──
    public async Task UpdateDelaysAsync()
    {
        var chargesToMarkOverdue = await chargeRepository.GetChargesToMarkOverdueAsync(clock.Today);
        if (chargesToMarkOverdue.Count == 0) return;

        foreach (var charge in chargesToMarkOverdue)
        {
            charge.Status = ChargeStatus.Overdue;

            await chargeRepository.UpdateAsync(charge);
        }

        await unitOfWork.SaveChangesAsync();
    }

    // ── İş Kuralı: Ödenen Tutarı Güncelleme (I/S: ödeme önceden yetkilendirildi; K yardımcılarına bağlanmaz) ──
    public async Task UpdatePaidAmountAsync(UpdateChargePaidAmountInput input)
    {
        var lineItem = Guard.NotFound(
            await chargeLineItemRepository.GetForPaymentUpdateAsync(input.ChargeLineItemId),
            "Tahakkuk kalemi bulunamadı.",
            "CHARGE_LINE_ITEM_NOT_FOUND");
        var balance = Guard.NotFound(
            await chargeLineItemRepository.GetPaymentBalanceAsync(input.ChargeLineItemId),
            "Tahakkuk kalemi bulunamadı.",
            "CHARGE_LINE_ITEM_NOT_FOUND");
        lineItem.PaidAmount = balance.ApprovedAmount;
        await unitOfWork.SaveChangesAsync();

        var charge = Guard.NotFound(
            await chargeRepository.GetByIdAsync(input.ChargeId),
            "Tahakkuk bulunamadı.");

        var paidAmount = await chargeLineItemRepository.GetChargePaidAmountTotalAsync(input.ChargeId);

        charge.PaidAmount = paidAmount;
        charge.Status = ChargeStatusPolicy.DetermineStatus(
            paidAmount,
            charge.TotalAmount,
            charge.DueDate,
            clock.Today);

        await chargeRepository.UpdateAsync(charge);
        await unitOfWork.SaveChangesAsync();
    }
}
