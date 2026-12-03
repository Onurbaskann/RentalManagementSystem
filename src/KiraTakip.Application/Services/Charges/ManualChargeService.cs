using KiraTakip.Data;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Common;
using KiraTakip.Domain.Financial;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Models.Dtos.ManualCharge;
using KiraTakip.Models.Dtos.Charge;

namespace KiraTakip.Services.Charges;

public class ManualChargeService(
    IChargeRepository chargeRepository,
    ILeaseRepository leaseRepository,
    IChargeTypeRepository chargeTypeRepository,
    ISpaceRepository spaceRepository,
    ITenantRepository tenantRepository,
    IPermissionScopeReader scopeReader,
    ISpaceLockRepository lockRepository,
    IUnitOfWork unitOfWork) : IManualChargeService, ITransactionalService
{
    public Task<PagedResult<ManualChargeListItemDto>> GetPageAsync(GetManualChargesPageInput input)
        => chargeRepository.GetManualChargePagedListAsync(
            input.Query,
            scopeReader.SpaceScope,
            input.Relation,
            input.LeaseId);

    public Task<int> GetCancelledCountAsync()
        => chargeRepository.GetCancelledManualChargeCountAsync(scopeReader.SpaceScope);

    public Task<List<LeaseDropdownDto>> GetActiveLeasesAsync()
        => leaseRepository.GetActiveDropdownAsync(scopeReader.SpaceScope);

    // G: borç tipi kataloğu
    public Task<List<ChargeTypeLookupDto>> GetManualChargeTypesAsync()
        => chargeTypeRepository.GetManualChargeTypesAsync();

    public Task<List<ChargeSpaceOptionDto>> GetActiveSpacesAsync()
        => chargeRepository.GetManualChargeSpaceOptionsAsync(scopeReader.SpaceScope);

    public async Task CreateAsync(CreateManualChargeInput input)
    {
        ValidateCreateInput(input);

        var scope = scopeReader.SpaceScope;

        if (input.LeaseId.HasValue && input.LeaseId.Value > 0)
        {
            var leasePaths = await leaseRepository.GetSpacePathsByLeaseAsync(input.LeaseId.Value, scope);
            ThrowIfLeaseNotVisible(leasePaths);
            await lockRepository.AcquireRootLockAsync(leasePaths.Select(SpaceTreePolicy.GetRootId));
            ThrowIfLeaseNotVisible(await leaseRepository.GetSpacePathsByLeaseAsync(input.LeaseId.Value, scope));
        }

        var space = await spaceRepository.GetNoTrackingAsync(input.SpaceId);
        Guard.InvalidField(
            space == null || space.IsDeleted,
            nameof(input.SpaceId),
            "Alan bulunamadı.",
            "MANUAL_CHARGE_SPACE_NOT_FOUND");

        Guard.Forbidden(
            !scope.Includes(space!.Path),
            "Bu alan için işlem yetkiniz bulunmuyor.",
            "MANUAL_CHARGE_SPACE_FORBIDDEN");

        Guard.InvalidField(
            !space.IsActive,
            nameof(input.SpaceId),
            "Pasif alan için manuel borç oluşturulamaz.",
            "MANUAL_CHARGE_SPACE_NOT_ACTIVE");

        var tenant = await tenantRepository.GetByIdAsync(input.TenantId);
        Guard.InvalidField(
            tenant == null,
            nameof(input.TenantId),
            "Kiracı bulunamadı.",
            "MANUAL_CHARGE_TENANT_NOT_FOUND");
        var selectedTenant = tenant!;

        Guard.Forbidden(
            !await leaseRepository.IsTenantInScopeAsync(selectedTenant.Id, scope),
            "Bu kiracı için işlem yetkiniz bulunmuyor.",
            "MANUAL_CHARGE_TENANT_FORBIDDEN");

        int? leaseId = null;
        int? leaseAreaId = null;
        if (input.LeaseId.HasValue && input.LeaseId.Value > 0)
        {
            var lease = await leaseRepository.GetWithAreasAsync(input.LeaseId.Value);
            Guard.InvalidField(
                lease == null,
                nameof(input.LeaseId),
                "Sözleşme bulunamadı.",
                "MANUAL_CHARGE_LEASE_NOT_FOUND");
            var selectedLease = lease!;
            var leaseValidation = ManualChargePolicy.ValidateLease(
                selectedLease.Status,
                selectedLease.TenantId,
                input.TenantId,
                selectedLease.Areas.Select(area => area.SpaceId).ToList(),
                input.SpaceId);

            Guard.InvalidField(
                leaseValidation == ManualChargeLeaseValidationResult.Terminated,
                nameof(input.LeaseId),
                "Feshedilmiş sözleşme için manuel borç oluşturulamaz.",
                "MANUAL_CHARGE_LEASE_TERMINATED");
            Guard.InvalidField(
                leaseValidation == ManualChargeLeaseValidationResult.NotActive,
                nameof(input.LeaseId),
                "Sona ermiş sözleşme için manuel borç oluşturulamaz.",
                "MANUAL_CHARGE_LEASE_ENDED");
            Guard.InvalidField(
                leaseValidation == ManualChargeLeaseValidationResult.TenantMismatch,
                nameof(input.LeaseId),
                "Seçilen kiracı, sözleşmenin kiracısıyla eşleşmiyor.",
                "MANUAL_CHARGE_LEASE_TENANT_MISMATCH");
            Guard.InvalidField(
                leaseValidation == ManualChargeLeaseValidationResult.SpaceMismatch,
                nameof(input.LeaseId),
                "Seçilen alan, sözleşmenin alanıyla eşleşmiyor.",
                "MANUAL_CHARGE_LEASE_SPACE_MISMATCH");
            leaseId = selectedLease.Id;
            leaseAreaId = selectedLease.Areas.First(area => area.SpaceId == input.SpaceId).Id;
        }

        var chargeType = await chargeTypeRepository.GetActiveManualByIdAsync(input.ChargeTypeId);
        Guard.InvalidField(
            chargeType == null,
            nameof(input.ChargeTypeId),
            "Geçersiz borç tipi.",
            "MANUAL_CHARGE_TYPE_INVALID");

        var amounts = ManualChargePolicy.CalculateAmounts(
            input.Amount,
            input.IsVatApplied,
            input.VatRate);
        var vatAmount = amounts.VatAmount;
        var totalAmount = amounts.TotalAmount;
        var vatRate = amounts.VatRate;

        var lineItem = new ChargeLineItem
        {
            ChargeTypeId = chargeType!.Id,
            Description = input.Description,
            CalculationMethod = CalculationMethod.Fixed,
            UnitValue = input.Amount,
            Multiplier = 1m,
            Amount = input.Amount,
            KdvRate = vatRate,
            KdvAmount = vatAmount,
            TotalAmount = totalAmount,
            SourceType = LineItemSourceType.ManualInput
        };
        if (leaseAreaId.HasValue)
        {
            lineItem.Details.Add(new ChargeLineItemDetail
            {
                LeaseAreaId = leaseAreaId.Value,
                CalculationMethod = CalculationMethod.Fixed,
                UnitValue = input.Amount,
                Multiplier = 1m,
                KdvRate = vatRate,
                Amount = input.Amount,
                KdvAmount = vatAmount
            });
        }

        var charge = new Charge
        {
            ChargeNo = await GenerateChargeNoAsync(),
            TenantId = input.TenantId,
            SpaceId = leaseId.HasValue ? null : input.SpaceId,
            LeaseId = leaseId,
            PeriodStart = input.DueDate,
            PeriodEnd = input.DueDate.AddDays(1),
            DueDate = input.DueDate,
            ExpectedAmount = input.Amount,
            KdvAmount = vatAmount,
            TotalAmount = totalAmount,
            PaidAmount = 0,
            Status = ChargeStatus.Pending,
            SourceType = ChargeSourceType.Manual,
            CancellationNote = input.Note,
            LineItems = new List<ChargeLineItem> { lineItem }
        };

        await chargeRepository.AddAsync(charge);
        await unitOfWork.SaveChangesAsync();
    }

    public async Task CancelAsync(CancelManualChargeInput input)
    {
        Guard.InvalidField(
            !ManualChargeInputRules.IsReasonProvided(input.Reason),
            nameof(input.Reason),
            "İptal nedeni zorunludur.",
            "ManualCharge.ReasonRequired");

        var charge = Guard.NotFound(
            await chargeRepository.GetManualChargeByIdAsync(
                input.ChargeId,
                scopeReader.SpaceScope),
            "Manuel borç kaydı bulunamadı.",
            "MANUAL_CHARGE_NOT_FOUND");

        var hasPayment = ManualChargePolicy.HasApprovedPayment(
            charge.Allocations.Select(allocation => allocation.Status));
        var cancellationValidation = ManualChargePolicy.ValidateCancellation(
            charge.Status,
            hasPayment);

        Guard.Conflict(
            cancellationValidation == ManualChargeCancellationValidationResult.AlreadyCancelled,
            "Bu kayıt zaten iptal edilmiş.",
            "MANUAL_CHARGE_ALREADY_CANCELLED");

        Guard.Conflict(
            cancellationValidation == ManualChargeCancellationValidationResult.HasApprovedPayment,
            "Ödemesi alınmış manuel borç iptal edilemez.",
            "MANUAL_CHARGE_HAS_PAYMENT");

        Guard.InvalidField(
            !ManualChargeInputRules.IsCancellationReasonWithinLimit(charge.CancellationNote, input.Reason),
            nameof(input.Reason),
            $"İptal nedeni en fazla {ManualChargeInputRules.CancellationReasonMaxLength(charge.CancellationNote)} karakter olabilir (mevcut not ve ayraç dahil toplam {ManualChargeInputRules.CancellationNoteMaxLength}).",
            "ManualCharge.ReasonTooLong");

        charge.Status = ChargeStatus.Cancelled;
        charge.CancellationNote = ManualChargeInputRules.CombineCancellationNote(charge.CancellationNote, input.Reason);

        await unitOfWork.SaveChangesAsync();
    }

    private static void ValidateCreateInput(CreateManualChargeInput input)
    {
        Guard.InvalidField(
            !ManualChargeInputRules.IsAmountAtLeastMin(input.Amount),
            nameof(input.Amount),
            $"Tutar en az {ManualChargeInputRules.AmountMin.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} olmalıdır.",
            "ManualCharge.AmountTooSmall");
        Guard.InvalidField(
            !ManualChargeInputRules.HasValidAmountDecimals(input.Amount),
            nameof(input.Amount),
            $"Tutar en fazla {ManualChargeInputRules.AmountDecimals} ondalık basamak içerebilir.",
            "ManualCharge.AmountTooManyDecimals");
        Guard.InvalidField(
            !ManualChargeInputRules.IsAmountAtMostMax(input.Amount),
            nameof(input.Amount),
            $"Tutar en fazla {ManualChargeInputRules.AmountMax:N2} olabilir.",
            "ManualCharge.AmountTooLarge");
        Guard.InvalidField(
            !ManualChargeInputRules.IsValidVatRate(input.VatRate),
            nameof(input.VatRate),
            VatPolicy.InvalidRateMessage,
            "ManualCharge.VatRateOutOfRange");
        Guard.InvalidField(
            !ManualChargeInputRules.IsDueDateProvided(input.DueDate),
            nameof(input.DueDate),
            "Vade tarihi zorunludur.",
            "ManualCharge.DueDateRequired");
        Guard.InvalidField(
            !ManualChargeInputRules.IsDueDateWithinRange(input.DueDate),
            nameof(input.DueDate),
            "Vade tarihi geçerli aralığın dışındadır.",
            "ManualCharge.DueDateOutOfRange");
        Guard.InvalidField(
            !FieldRules.IsRequired(input.Description),
            nameof(input.Description),
            "Açıklama zorunludur.",
            "ManualCharge.DescriptionRequired");
        Guard.InvalidField(
            !ManualChargeInputRules.IsValidDescription(input.Description),
            nameof(input.Description),
            $"Açıklama en fazla {ManualChargeInputRules.DescriptionMaxLength} karakter olabilir.",
            "ManualCharge.DescriptionTooLong");
        Guard.InvalidField(
            !ManualChargeInputRules.IsValidNote(input.Note),
            nameof(input.Note),
            $"Not en fazla {ManualChargeInputRules.NoteMaxLength} karakter olabilir.",
            "ManualCharge.NoteTooLong");
    }

    private static void ThrowIfLeaseNotVisible(IReadOnlyList<string> leasePaths)
        => Guard.InvalidField(
            leasePaths.Count == 0,
            nameof(CreateManualChargeInput.LeaseId),
            "Sözleşme bulunamadı.",
            "MANUAL_CHARGE_LEASE_NOT_FOUND");

    private async Task<string> GenerateChargeNoAsync()
    {
        var existingChargeNos = await chargeRepository.GetExistingChargeNosAsync();
        var usedChargeNos = existingChargeNos.ToHashSet();

        if (ChargeNumberPolicy.TryGenerateNextChargeNo(usedChargeNos, out var chargeNo))
            return chargeNo;

        throw new BusinessException(
            "Tahakkuk No üretilemedi.",
            ErrorType.Failure,
            "Charge.NumberGenerationFailed");
    }
}
