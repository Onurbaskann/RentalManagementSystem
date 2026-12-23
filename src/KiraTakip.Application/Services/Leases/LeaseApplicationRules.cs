using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Domain.Charges;
using KiraTakip.Domain.Leases;
using KiraTakip.Domain.Pricing;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Documents;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Leases;

public class LeaseApplicationRules(
    ILeaseRepository leaseRepository,
    ILeaseRateRepository leaseRateRepository,
    IChargeTypeRepository chargeTypeRepository,
    ITenantRepository tenantRepository,
    IChargeGenerationService chargeGenerationService,
    IDocumentRepository documentRepository,
    IDocumentTypeRepository documentTypeRepository,
    ILeaseReviewHistoryRepository reviewHistoryRepository,
    IPermissionScopeReader scopeReader,
    ISpaceLockRepository lockRepository,
    IPreAllocationRepository preAllocationRepository,
    IBusinessClock clock,
    ILeaseRateFreezeService rateFreezeService,
    IOperationalPolicyProvider operationalPolicyProvider) : ILeaseApplicationRules
{
    private const string SpaceIdsField = "SpaceIds";
    private const string BilledAreasField = "BilledAreas";

    public async Task<IReadOnlyList<ValidatedLeaseApplication>> ValidateApplicationDataAsync(
        IReadOnlyList<int> spaceIds,
        int tenantId,
        DateTime startDate,
        DateTime endDate,
        int paymentGraceDays,
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        bool isRentFree,
        decimal? rentedArea = null,
        bool isGroupFlow = false,
        LeaseBilledAreaRequest? billedAreas = null,
        LeaseBillingTerms? billingTerms = null)
    {
        Guard.InvalidField(
            !LeaseSchedulePolicy.HasValidDateRange(startDate, endDate),
            nameof(endDate),
            "Bitiş tarihi başlangıç tarihinden sonra olmalıdır.",
            "Lease.InvalidDateRange");
        Guard.InvalidField(
            !LeaseSchedulePolicy.IsValidPaymentGraceDays(paymentGraceDays),
            "PaymentGraceDays",
            "Ödeme ek süresi 0-30 gün arasında olmalıdır.",
            LeaseErrorCodes.InvalidPaymentGraceDays);
        Guard.InvalidField(
            spaceIds.Count == 0,
            SpaceIdsField,
            "En az bir alan seçilmelidir.",
            LeaseErrorCodes.SpaceRequired);
        Guard.InvalidField(
            spaceIds.Distinct().Count() != spaceIds.Count,
            SpaceIdsField,
            "Aynı alan birden fazla kez seçilemez.",
            LeaseErrorCodes.DuplicateSpace);
        Guard.InvalidField(
            isGroupFlow && spaceIds.Count != 1,
            SpaceIdsField,
            "Paylaşımlı grup tek alan içerir.",
            "LeaseGroup.SingleSpaceRequired");

        EnsureBillingTerms(billingTerms, startDate, endDate, isGroupFlow);

        var accessScope = scopeReader.SpaceScope;
        var spaces = new List<LeaseSpaceContextDto>();
        foreach (var spaceId in spaceIds)
        {
            var space = Guard.NotFound(
                await leaseRepository.GetSpaceContextAsync(spaceId),
                "Seçilen alan bulunamadı.",
                "Lease.SpaceNotFound");
            Guard.Forbidden(
                !accessScope.Includes(space.Path),
                "Bu sözleşme yetki kapsamınızın dışındadır.",
                "Lease.OutOfScope");
            Guard.InvalidField(
                !space.IsActive,
                SpaceIdsField,
                "Seçilen alan aktif değildir.",
                "Lease.SpaceNotActive");
            Guard.InvalidField(
                space.Usage != SpaceUsage.Rentable,
                SpaceIdsField,
                "Seçilen alan kiralanabilir değildir.",
                "Lease.SpaceNotRentable");
            spaces.Add(space);
        }

        Guard.InvalidField(
            SpaceTreePolicy.FindNestedPairs(spaces.Select(space => (space.SpaceId, space.Path))).Count > 0,
            SpaceIdsField,
            "Aynı sözleşmede bir alan ile üst ya da alt alanı birlikte seçilemez.",
            LeaseErrorCodes.NestedSpaces);
        Guard.InvalidField(
            await tenantRepository.GetByIdAsync(tenantId) == null,
            nameof(tenantId),
            "Seçilen kiracı bulunamadı.",
            "Lease.TenantNotFound");
        Guard.Forbidden(
            !await leaseRepository.IsTenantInScopeAsync(tenantId, accessScope),
            "Seçilen kiracı yetki kapsamınızın dışındadır.",
            "Lease.TenantOutOfScope");

        var inputs = billedAreas?.Inputs ?? [];
        Guard.InvalidField(
            inputs.Any(input => spaces.All(space => space.SpaceId != input.SpaceId)),
            BilledAreasField,
            "Faturalanan m² seçili olmayan bir alan için girilemez.",
            LeaseErrorCodes.BilledAreaSpaceNotSelected);
        Guard.InvalidField(
            inputs.GroupBy(input => input.SpaceId).Any(group => group.Count() > 1),
            BilledAreasField,
            "Aynı alan için birden fazla faturalanan m² girilemez.",
            LeaseErrorCodes.BilledAreaDuplicate);
        var validated = spaces
            .Select(space => new ValidatedLeaseApplication(
                space,
                inputs.FirstOrDefault(input => input.SpaceId == space.SpaceId)?.BilledArea
                    ?? rentedArea
                    ?? billedAreas?.StoredAreas.GetValueOrDefault(space.SpaceId, space.Area)
                    ?? space.Area))
            .ToList();
        Guard.InvalidField(
            validated.Any(item => item.RentedArea <= 0),
            "RentedArea",
            "Kiralanan m² sıfırdan büyük olmalıdır.",
            "Lease.RentedAreaRequired");
        Guard.InvalidField(
            billedAreas is { CanEdit: false }
                && validated.Any(item => item.RentedArea != billedAreas.StoredAreas.GetValueOrDefault(item.Space.SpaceId, item.Space.Area)),
            BilledAreasField,
            "Faturalanan m² değerini değiştirme yetkiniz bulunmuyor.",
            LeaseErrorCodes.BilledAreaForbidden);
        await EnsureRateOverridesAsync(rateOverrides, validated.Sum(item => item.RentedArea), isRentFree);
        var anchoredMonthly = operationalPolicyProvider.Current.AnchoredMonthlyPeriods;
        if (billingTerms is { BillingPeriod: not BillingPeriod.Monthly }
            || (anchoredMonthly && (isGroupFlow || billingTerms is { BillingPeriod: BillingPeriod.Monthly })))
            await EnsureOnlyRentChargesAsync(rateOverrides);

        return validated;
    }

    private static void EnsureBillingTerms(
        LeaseBillingTerms? terms,
        DateTime startDate,
        DateTime endDate,
        bool isGroupFlow)
    {
        if (terms is null) return;

        Guard.InvalidField(
            !LeaseInputRules.IsValidBillingPeriod(terms.BillingPeriod),
            "BillingPeriod",
            "Geçerli bir faturalama dönemi seçilmelidir.",
            LeaseErrorCodes.InvalidBillingPeriod);
        Guard.InvalidField(
            isGroupFlow && terms.BillingPeriod != BillingPeriod.Monthly,
            "BillingPeriod",
            "Paylaşımlı grup sözleşmelerinde faturalama dönemi aylıktır.",
            LeaseErrorCodes.GroupBillingPeriodMustBeMonthly);
        Guard.InvalidField(
            terms.IsTufeIncreaseEnabled && !LeaseInputRules.IsTufeIncreaseAllowed(startDate, endDate),
            "IsTufeIncreaseEnabled",
            "TÜFE artışı yalnız süresi 1 yılı aşan sözleşmelerde uygulanır.",
            LeaseErrorCodes.TufeIncreaseNotAllowed);
    }

    private async Task EnsureOnlyRentChargesAsync(IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides)
    {
        if (rateOverrides.Count == 0) return;

        var rentChargeTypeIds = (await chargeTypeRepository.GetActiveGenerationTypesAsync())
            .Where(chargeType => string.Equals(chargeType.Code, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase))
            .Select(chargeType => chargeType.Id)
            .ToHashSet();
        Guard.InvalidField(
            rateOverrides.Any(rate => !rentChargeTypeIds.Contains(rate.ChargeTypeId)),
            "LeaseLineItems",
            "3 veya 12 aylık ya da başlangıç gününe bağlı aylık sözleşmeye kira dışında borç kalemi eklenemez.",
            LeaseErrorCodes.BillingPeriodNonRentChargeForbidden);
    }

    public async Task<LeasePlacementPlan> PlaceAsync(LeasePlacementRequest request)
    {
        var tenantIds = request.TenantIds.Distinct().Order().ToList();
        var draftSpaceIds = request.Spaces.Select(space => space.SpaceId).ToList();
        await lockRepository.AcquireTenantPreAllocationLockAsync(tenantIds);

        var preliminary = PlanOnDraft(
            draftSpaceIds,
            request,
            await preAllocationRepository.GetActiveByTenantsAsync(tenantIds, clock.Now));
        var lockedRoots = request.Spaces
            .Select(space => SpaceTreePolicy.GetRootId(space.Path))
            .Concat(preliminary.ToConvert.Concat(preliminary.ToRemove)
                .Select(item => SpaceTreePolicy.GetRootId(item.Space.Path)))
            .Concat((request.AdditionalLockPaths ?? []).Select(SpaceTreePolicy.GetRootId))
            .ToHashSet();
        await lockRepository.AcquireRootLockAsync(lockedRoots, SpaceLockMode.Exclusive);

        var now = clock.Now;
        var freshSpaces = await RereadSpacesAsync(request);
        var plan = PlanOnDraft(
            draftSpaceIds,
            request,
            await preAllocationRepository.GetActiveByTenantsAsync(tenantIds, now)) with { Now = now, Spaces = freshSpaces };
        var affected = plan.ToConvert.Concat(plan.ToRemove).ToList();
        var removeIds = plan.ToRemove.Select(item => item.Id).ToHashSet();
        Guard.Forbidden(
            plan.ToRemove.Any(item => !scopeReader.IsSpaceInScope(item.Space.Path)),
            "Yetki kapsamınız dışındaki bir ön tahsisi kaldıracak taslak oluşturulamaz.",
            LeaseErrorCodes.PreAllocationOutOfScope);
        Guard.Conflict(
            affected.Any(item => !lockedRoots.Contains(SpaceTreePolicy.GetRootId(item.Space.Path)))
                || !removeIds.SetEquals(request.ShownPreAllocationIds ?? []),
            "Kaldırılacak ön tahsis listesi değişti. Listeyi yeniden gözden geçirin.",
            LeaseErrorCodes.PreAllocationListChanged);
        Guard.Conflict(
            plan.ToRemove.Count > 0 && !request.ConfirmPreAllocationRemoval,
            "Kiracının başka alanlardaki ön tahsisleri bu taslakla kaldırılacak. Devam etmek için kaldırmayı onaylayın.",
            LeaseErrorCodes.PreAllocationRemovalNotConfirmed);

        var spaces = freshSpaces.Select(space => (space.SpaceId, space.Path)).ToList();
        await EnsureNoBlockersAsync(
            spaces,
            request.StartDate,
            request.EndDate,
            SpaceIdsField,
            new OccupancyExclusions(
                affected.Select(item => item.Id).ToList(),
                request.ExcludeLeaseId,
                request.ExcludeLeaseGroupId),
            now);
        foreach (var space in spaces)
            Guard.InvalidField(
                await leaseRepository.HasOpenApplicationForSpaceAsync(
                    space.SpaceId, request.ExcludeLeaseId, request.ExcludeLeaseGroupId),
                SpaceIdsField,
                "Seçilen alan için açık bir sözleşme başvurusu bulunmaktadır.",
                "Lease.OpenApplicationConflict");

        return plan;
    }

    private async Task<IReadOnlyList<LeaseSpaceContextDto>> RereadSpacesAsync(LeasePlacementRequest request)
    {
        var fresh = new List<LeaseSpaceContextDto>();
        foreach (var original in request.Spaces)
        {
            var space = Guard.NotFound(
                await leaseRepository.GetSpaceContextAsync(original.SpaceId),
                "Seçilen alan bulunamadı.",
                "Lease.SpaceNotFound");
            Guard.Conflict(
                space.Path != original.Path || (request.IsGroupFlow && space.Area != original.Area),
                "Alan başka bir işlemle değişti. İşlemi yeniden deneyin.",
                "Lease.ConcurrencyConflict");
            Guard.InvalidField(
                !space.IsActive,
                SpaceIdsField,
                "Seçilen alan aktif değildir.",
                "Lease.SpaceNotActive");
            Guard.InvalidField(
                space.Usage != SpaceUsage.Rentable,
                SpaceIdsField,
                "Seçilen alan kiralanabilir değildir.",
                "Lease.SpaceNotRentable");
            fresh.Add(space);
        }

        return fresh;
    }

    public async Task ApplyPreAllocationPlanAsync(
        LeasePlacementPlan plan,
        IReadOnlyCollection<LeasePlanTarget> targets,
        string actorUserId)
    {
        foreach (var group in plan.ToConvert.GroupBy(item => item.TenantId))
        {
            var target = targets.Single(item => item.TenantId == group.Key);
            await ChangeStatusAsync(
                group.Select(item => item.Id).ToList(),
                PreAllocationStatus.Converted,
                target.LeaseId,
                null,
                plan.Now,
                actorUserId);
        }

        foreach (var group in plan.ToRemove.GroupBy(item => item.TenantId))
        {
            var target = targets.Single(item => item.TenantId == group.Key);
            await ChangeStatusAsync(
                group.Select(item => item.Id).ToList(),
                PreAllocationStatus.Removed,
                null,
                $"Başka alan için taslak: {target.LeaseNo}",
                plan.Now,
                actorUserId);
        }
    }

    public Task AcquireRootLocksAsync(IReadOnlyCollection<string> spacePaths)
        => spacePaths.Count == 0
            ? Task.CompletedTask
            : lockRepository.AcquireRootLockAsync(
                spacePaths.Select(SpaceTreePolicy.GetRootId),
                SpaceLockMode.Exclusive);

    public Task EnsureNoOccupancyAsync(
        IReadOnlyCollection<(int SpaceId, string Path)> spaces,
        DateTime from,
        DateTime to,
        string field,
        int? excludeLeaseId = null,
        int? excludeLeaseGroupId = null,
        DateTime? now = null)
        => EnsureNoBlockersAsync(
            spaces,
            from,
            to,
            field,
            new OccupancyExclusions(null, excludeLeaseId, excludeLeaseGroupId),
            now ?? clock.Now);

    private async Task EnsureNoBlockersAsync(
        IReadOnlyCollection<(int SpaceId, string Path)> spaces,
        DateTime from,
        DateTime to,
        string field,
        OccupancyExclusions exclusions,
        DateTime now)
    {
        var paths = spaces.Select(space => space.Path).ToList();
        var records = (await leaseRepository.GetLeaseOccupancyAsync(paths, from, to))
            .Concat(await preAllocationRepository.GetActiveOverlappingAsync(paths, from, to, now))
            .ToList();
        foreach (var space in spaces)
            Guard.InvalidField(
                SpaceOccupancyPolicy.GetBlockers(space, from, to, records, exclusions).Count > 0,
                field,
                "Seçilen alanda bu tarih aralığıyla çakışan sözleşme ya da ön tahsis bulunmaktadır.",
                LeaseErrorCodes.SpaceOccupied);
    }

    private static LeasePlacementPlan PlanOnDraft(
        IReadOnlyCollection<int> draftSpaceIds,
        LeasePlacementRequest request,
        IReadOnlyList<PreAllocation> active)
    {
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft(
            draftSpaceIds,
            request.StartDate,
            request.EndDate,
            active.Select(item => (item.Id, item.SpaceId, item.StartDate, item.EndDate)));
        return new LeasePlacementPlan(
            default,
            request.Spaces,
            active.Where(item => toConvert.Contains(item.Id)).ToList(),
            active.Where(item => toRemove.Contains(item.Id)).ToList());
    }

    private async Task ChangeStatusAsync(
        IReadOnlyCollection<int> ids,
        PreAllocationStatus status,
        int? leaseId,
        string? reason,
        DateTime changedAt,
        string actorUserId)
    {
        var changed = await preAllocationRepository.TryChangeStatusAsync(
            ids, status, leaseId, reason, changedAt, actorUserId);
        Guard.Conflict(
            changed != ids.Count,
            "Ön tahsis durumu başka bir işlemle değişti. İşlemi yeniden deneyin.",
            LeaseErrorCodes.PreAllocationListChanged);
    }

    public async Task EnsureExtensionAllowedAsync(
        Lease lease,
        DateTime newEndDate,
        bool isVatApplied,
        decimal vatRate,
        int? excludeLeaseGroupId = null)
    {
        Guard.Conflict(
            !LeaseLifecycle.CanExtend(lease.Status),
            "Yalnız aktif veya süresi dolmuş sözleşme uzatılabilir.",
            "Lease.NotActive");
        Guard.Conflict(
            !LeaseSchedulePolicy.CanExtend(lease.EndDate, newEndDate),
            "Yeni bitiş tarihi mevcut bitiş tarihinden büyük olmalıdır.",
            "Lease.InvalidExtensionDate");
        var schedule = BillingSchedule.From(lease.BillingPeriod, operationalPolicyProvider.Current.AnchoredMonthlyPeriods);
        Guard.InvalidField(
            !schedule.IsCalendarMonthly
                && newEndDate.Date != BillingPeriodPolicy.GetContainingPeriodEnd(lease.StartDate, schedule.Months, newEndDate),
            "NewEndDate",
            "Yeni bitiş tarihi bir fatura döneminin son günü olmalıdır.",
            LeaseErrorCodes.ExtensionEndNotPeriodEnd);
        var now = clock.Now;
        Guard.InvalidField(
            lease.Status == LeaseStatus.Ended && newEndDate.Date < now.Date,
            "NewEndDate",
            "Süresi dolmuş sözleşme için yeni bitiş tarihi bugünden önce olamaz.",
            "Lease.ExtendEndedRequiresFutureEnd");

        var areas = lease.Areas.OrderBy(item => item.Id).ToList();
        Guard.NotFound(
            areas.FirstOrDefault(),
            "Sözleşmede alan bulunamadı.",
            "Lease.SpaceMissing");
        Guard.Conflict(
            areas.Any(area => !area.Space.IsActive || area.Space.Usage != SpaceUsage.Rentable),
            "Alanlardan biri artık aktif ve kiralanabilir olmadığından sözleşme uzatılamaz.",
            LeaseErrorCodes.SpaceNotRentable);
        Guard.Conflict(
            lease.LeaseGroupId != null && areas.Any(area => area.Space.Area != area.SnapshotArea),
            "Alanın yüzölçümü sözleşmeden sonra değişmiş; grubu yeniden yapılandırın.",
            "Lease.SpaceAreaChanged");
        await EnsureNoOccupancyAsync(
            areas.Select(area => (area.SpaceId, area.Space.Path)).ToList(),
            lease.EndDate.Date.AddDays(1),
            newEndDate,
            "NewEndDate",
            lease.Id,
            excludeLeaseGroupId ?? lease.LeaseGroupId,
            now);
        Guard.InvalidField(
            isVatApplied && !RentIncreasePolicy.IsValidVatRate(vatRate),
            "VatRate",
            KiraTakip.Domain.Financial.VatPolicy.InvalidRateMessage,
            "Lease.InvalidVatRate");
    }

    public Task<LeaseExtensionPreviewDto> GetExtensionPreviewAsync(Lease lease, DateTime newEndDate)
        => rateFreezeService.GetExtensionPreviewAsync(new GetLeaseRateExtensionPreviewInput(lease, newEndDate));

    public Task<IReadOnlyList<LeaseExtensionRateLineDto>> GetRegenerationRatesAsync(Lease lease, DateTime startMonth)
        => rateFreezeService.GetRegenerationRatesAsync(new GetLeaseRegenerationRatesInput(lease, startMonth));

    public Task<IReadOnlyList<string>> GetStoreMismatchesAsync(
        Lease lease, DateTime effectiveFrom, DateTime endDate, IReadOnlyList<LeaseExtensionRateLineDto> lines)
        => rateFreezeService.GetStoreMismatchesAsync(new GetLeaseRateStoreMismatchesInput(lease, effectiveFrom, endDate, lines));

    public async Task<IReadOnlyList<LeaseRate>> ApplyRegenerationRatesAsync(
        Lease lease,
        DateTime startMonth,
        bool canOverrideRate,
        IReadOnlyList<LeaseRateFreezeDecision> decisions)
    {
        await lockRepository.AcquirePaymentRoutingLockAsync(SpaceLockMode.Shared);
        return await rateFreezeService.ApplyRegenerationAsync(new ApplyLeaseRateRegenerationInput(lease, startMonth, decisions, canOverrideRate));
    }

    public async Task<IReadOnlyList<LeaseRate>> ApplyExtensionRatesAsync(
        Lease lease,
        DateTime newEndDate,
        bool canOverrideRate,
        IReadOnlyList<LeaseRateFreezeDecision> decisions)
    {
        await lockRepository.AcquirePaymentRoutingLockAsync(SpaceLockMode.Shared);
        return await rateFreezeService.ApplyExtensionAsync(new ApplyLeaseRateExtensionInput(lease, newEndDate, decisions, canOverrideRate));
    }

    public async Task EnsureRateOverridesAsync(
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        decimal area,
        bool isRentFree = false)
    {
        if (rateOverrides.Count == 0) return;

        Guard.InvalidField(
            LeaseInputRules.HasDuplicateChargeType(rateOverrides.Select(rate => rate.ChargeTypeId)),
            "LeaseLineItems",
            "Aynı borç tipi birden fazla kez gönderilemez.",
            LeaseErrorCodes.DuplicateChargeType);
        var validChargeTypeIds = (await chargeTypeRepository.GetActiveGenerationTypesAsync())
            .ToList();
        var rentChargeTypeIds = validChargeTypeIds
            .Where(chargeType => string.Equals(
                chargeType.Code,
                BorcTipiConsts.Kira,
                StringComparison.OrdinalIgnoreCase))
            .Select(chargeType => chargeType.Id)
            .ToHashSet();
        Guard.InvalidField(
            isRentFree && rateOverrides.Any(rate => rentChargeTypeIds.Contains(rate.ChargeTypeId)),
            "LeaseLineItems",
            "Bedelsiz sözleşmeye kira bedeli tarifesi eklenemez.",
            "Lease.RentFreeRentRateForbidden");
        var validChargeTypeIdSet = validChargeTypeIds
            .Select(chargeType => chargeType.Id)
            .ToHashSet();
        Guard.InvalidField(
            rateOverrides.Any(rate => !validChargeTypeIdSet.Contains(rate.ChargeTypeId)),
            "LeaseLineItems",
            "Geçersiz veya pasif bir borç tipi için sözleşme tarifesi oluşturulamaz.",
            "Lease.InvalidChargeType");
        Guard.InvalidField(
            rateOverrides.Any(rate => !RateValuePolicy.IsValid(rate.UnitValue, rate.VatRate, rate.CalculationMethod)),
            "LeaseLineItems",
            "Sözleşme tarifesi değerlerinden biri geçersiz.",
            "Lease.InvalidRateValue");
        Guard.InvalidField(
            rateOverrides.Any(rate => !LeaseRatePolicy.CanUseCalculationMethod(area, rate.CalculationMethod)),
            "LeaseLineItems",
            "Yüzölçümü tanımlı olmayan alan için m² hesaplama yöntemi kullanılamaz.",
            "Lease.SpaceAreaRequired");
    }

    public async Task ActivateAsync(
        Lease lease,
        string actorUserId,
        string? explanation,
        IReadOnlyList<LeaseRateFreezeDecision>? rateDecisions = null)
    {
        var storedAreas = lease.Areas.OrderBy(item => item.Id).ToList();
        Guard.NotFound(
            storedAreas.FirstOrDefault(),
            "Sözleşmede alan bulunamadı.",
            "Lease.SpaceMissing");
        var validatedSpaces = await ValidateApplicationDataAsync(
            storedAreas.Select(area => area.SpaceId).ToList(),
            lease.TenantId,
            lease.StartDate,
            lease.EndDate,
            lease.PaymentGraceDays,
            (await leaseRateRepository.GetWithChargeTypeAsync(lease.Id))
                .Select(rate => new LeaseRateOverrideInput(
                    rate.ChargeTypeId,
                    rate.UnitValue!.Value,
                    rate.CalculationMethod!.Value,
                    rate.KdvRate!.Value))
                .ToList(),
            lease.IsRentFree,
            storedAreas.Count == 1 ? storedAreas[0].RentedArea : null,
            isGroupFlow: lease.LeaseGroupId != null);
        var validated = validatedSpaces
            .Select(item => item with
            {
                RentedArea = storedAreas.Single(area => area.SpaceId == item.Space.SpaceId).RentedArea
            })
            .ToList();
        await EnsureNoOccupancyAsync(
            validated.Select(item => (item.Space.SpaceId, item.Space.Path)).ToList(),
            lease.StartDate,
            lease.EndDate,
            SpaceIdsField,
            lease.Id,
            lease.LeaseGroupId);
        await leaseRepository.ReplaceLeaseAreasAsync(
            lease.Id,
            validated.Select(item => (item.Space, item.RentedArea)).ToList());
        Guard.Conflict(
            await leaseRepository.HasChargesAsync(lease.Id),
            "Taslak başvuruda beklenmeyen tahakkuk bulundu.",
            "Lease.DraftHasCharges");
        Guard.Conflict(
            await leaseRepository.HasCreationActivityAsync(lease.Id),
            "Taslak başvuruda beklenmeyen oluşturma geçmişi bulundu.",
            "Lease.DraftHasCreationActivity");
        await EnsureRequiredDocumentsAsync(lease.Id);

        var decisions = rateDecisions ?? [];
        var plan = await rateFreezeService.BuildPlanAsync(new BuildLeaseRateFreezePlanInput(
            lease,
            new DateTime(lease.StartDate.Year, lease.StartDate.Month, 1),
            clock.Today.Year));
        var planDecisions = new LeaseRateFreezePlanDecisionsInput(plan, decisions);
        rateFreezeService.ValidateDecisions(planDecisions);
        await lockRepository.AcquirePaymentRoutingLockAsync(SpaceLockMode.Shared);
        await rateFreezeService.EnsurePaymentStoresAsync(planDecisions);
        var summary = rateFreezeService.CalculateSummary(planDecisions);
        Guard.Conflict(
            !lease.IsRentFree && summary.MonthlyRentAmount <= 0,
            "Ücretli sözleşme için pozitif bir kira bedeli tarifesi tanımlanmalıdır.",
            LeaseErrorCodes.PositiveRentRateRequired);
        await rateFreezeService.ApplyAsync(planDecisions);
        lease.IsKdvApplied = summary.IsKdvApplied;
        var monthlyAmount = summary.MonthlyRentAmount;
        lease.Status = LeaseStatus.Active;
        await AddReviewAsync(
            lease,
            LeaseReviewActionType.Approved,
            LeaseStatus.Draft,
            LeaseStatus.Active,
            actorUserId,
            NormalizeOptionalExplanation(explanation));
        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = lease.Id,
            ActivityType = LeaseActivityType.Creation,
            TransactionDate = clock.Now,
            Description = "Sözleşme başvurusu onaylandı.",
            NewRentAmount = monthlyAmount
        });
    }

    public Task<LeaseApprovalPreviewDto> GetApprovalPreviewAsync(Lease lease)
        => rateFreezeService.GetApprovalPreviewAsync(new GetLeaseRateApprovalPreviewInput(lease));

    public async Task AddReviewAsync(
        Lease lease,
        LeaseReviewActionType actionType,
        LeaseStatus? fromStatus,
        LeaseStatus? toStatus,
        string actorUserId,
        string? explanation = null)
        => await reviewHistoryRepository.AddAsync(new LeaseReviewHistory
        {
            LeaseId = lease.Id,
            ActionType = actionType,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            Explanation = explanation,
            ActorUserId = actorUserId,
            ActionDate = clock.Now
        });

    private async Task EnsureRequiredDocumentsAsync(int leaseId)
    {
        var requiredTypes = await documentTypeRepository.GetForTargetAsync(
            DocumentOwnerType.Lease,
            requiredOnly: true);
        if (requiredTypes.Count == 0) return;

        var documents = await documentRepository.GetListAsync(DocumentOwnerType.Lease, leaseId);
        var existingTypeIds = documents.Select(document => document.DocumentTypeId).ToHashSet();
        Guard.Conflict(
            requiredTypes.Any(type => !existingTypeIds.Contains(type.Id)),
            "Zorunlu sözleşme belgeleri tamamlanmadan başvuru onaylanamaz.",
            "Lease.RequiredDocumentsMissing");
    }

    public static List<LeaseRate> BuildRateOverrides(
        int leaseId,
        IEnumerable<LeaseRateOverrideInput> inputs)
        => inputs.Select(input => new LeaseRate
        {
            LeaseId = leaseId,
            ChargeTypeId = input.ChargeTypeId,
            UnitValue = input.UnitValue,
            CalculationMethod = input.CalculationMethod,
            KdvRate = input.VatRate
        }).ToList();

    public static IReadOnlyList<LeaseRateFreezeDecision> BuildExtensionDecisions(
        Lease lease,
        IReadOnlyList<LeaseRateFreezeDecision>? decisions,
        IEnumerable<LeaseRateOverrideInput> rateOverrides)
    {
        var explicitDecisions = decisions ?? [];
        var given = explicitDecisions.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).ToHashSet();
        var fromOverrides = rateOverrides.SelectMany(rate => lease.Areas
            .OrderBy(area => area.Id)
            .Where(area => !given.Contains((area.Id, rate.ChargeTypeId)))
            .Select(area => new LeaseRateFreezeDecision(
                area.Id, rate.ChargeTypeId, false, rate.CalculationMethod, rate.UnitValue, rate.VatRate)));
        return explicitDecisions.Concat(fromOverrides).ToList();
    }

    public static string NormalizeRequiredExplanation(string? explanation)
    {
        var normalized = explanation?.Trim();
        Guard.Against(
            string.IsNullOrEmpty(normalized) || normalized.Length > LeaseInputRules.ExplanationMaxLength,
            $"Açıklama zorunludur ve en fazla {LeaseInputRules.ExplanationMaxLength} karakter olabilir.",
            "Lease.InvalidExplanation");
        return normalized!;
    }

    public static string? NormalizeOptionalExplanation(string? explanation)
    {
        var normalized = explanation?.Trim();
        if (string.IsNullOrEmpty(normalized)) return null;
        Guard.Against(
            normalized.Length > LeaseInputRules.ExplanationMaxLength,
            $"Açıklama en fazla {LeaseInputRules.ExplanationMaxLength} karakter olabilir.",
            "Lease.InvalidExplanation");
        return normalized;
    }
}
