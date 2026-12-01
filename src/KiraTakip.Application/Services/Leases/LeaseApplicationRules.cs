using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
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
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Leases;

public class LeaseApplicationRules(
    ILeaseRepository leaseRepository,
    ILeaseRateOverrideRepository leaseRateOverrideRepository,
    IChargeTypeRepository chargeTypeRepository,
    ITenantRepository tenantRepository,
    IChargeGenerationService chargeGenerationService,
    IDocumentRepository documentRepository,
    IDocumentTypeRepository documentTypeRepository,
    ILeaseReviewHistoryRepository reviewHistoryRepository,
    IPermissionScopeReader scopeReader,
    ISpaceLockRepository lockRepository,
    IPreAllocationRepository preAllocationRepository,
    IBusinessClock clock) : ILeaseApplicationRules
{
    private const string SpaceIdsField = "SpaceIds";

    public async Task<IReadOnlyList<ValidatedLeaseApplication>> ValidateApplicationDataAsync(
        IReadOnlyList<int> spaceIds,
        int tenantId,
        DateTime startDate,
        DateTime endDate,
        int dueDay,
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        bool isRentFree,
        decimal? rentedArea = null,
        bool isGroupFlow = false)
    {
        Guard.InvalidField(
            !LeaseSchedulePolicy.HasValidDateRange(startDate, endDate),
            nameof(endDate),
            "Bitiş tarihi başlangıç tarihinden sonra olmalıdır.",
            "Lease.InvalidDateRange");
        Guard.InvalidField(
            !LeaseSchedulePolicy.IsValidDueDay(dueDay),
            nameof(dueDay),
            "Vade günü 1-31 arasında olmalıdır.",
            "Lease.InvalidDueDay");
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
            "Lease.GroupSpaceNotShared");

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
            if (isGroupFlow)
                Guard.InvalidField(
                    !space.IsShared,
                    SpaceIdsField,
                    "Paylaşımlı grup yalnız paylaşımlı alanlarda açılabilir.",
                    "Lease.GroupSpaceNotShared");
            else
                Guard.InvalidField(
                    space.IsShared,
                    SpaceIdsField,
                    "Paylaşımlı alan yalnız paylaşımlı grup akışında kiralanabilir.",
                    "Lease.SharedSpaceGroupOnly");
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

        var validated = spaces
            .Select(space => new ValidatedLeaseApplication(space, rentedArea ?? space.Area))
            .ToList();
        Guard.InvalidField(
            validated.Any(item => item.RentedArea <= 0),
            "RentedArea",
            "Kiralanan m² sıfırdan büyük olmalıdır.",
            "Lease.RentedAreaRequired");
        await EnsureRateOverridesAsync(rateOverrides, validated.Sum(item => item.RentedArea), isRentFree);

        return validated;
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
            if (request.IsGroupFlow)
                Guard.InvalidField(
                    !space.IsShared,
                    SpaceIdsField,
                    "Paylaşımlı grup yalnız paylaşımlı alanlarda açılabilir.",
                    "Lease.GroupSpaceNotShared");
            else
                Guard.InvalidField(
                    space.IsShared,
                    SpaceIdsField,
                    "Paylaşımlı alan yalnız paylaşımlı grup akışında kiralanabilir.",
                    "Lease.SharedSpaceGroupOnly");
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
        bool updateRate,
        bool canOverrideRate,
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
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
        var now = clock.Now;
        Guard.InvalidField(
            lease.Status == LeaseStatus.Ended && newEndDate.Date < now.Date,
            "NewEndDate",
            "Süresi dolmuş sözleşme için yeni bitiş tarihi bugünden önce olamaz.",
            "Lease.ExtendEndedRequiresFutureEnd");

        Guard.Conflict(
            lease.Areas.Count > 1,
            "Çok alanlı sözleşme uzatması F3'te açılacak.",
            LeaseErrorCodes.MultiSpaceApprovalDisabled);
        var area = Guard.NotFound(
            lease.Areas.OrderBy(item => item.Id).FirstOrDefault(),
            "Sözleşmede alan bulunamadı.",
            "Lease.SpaceMissing");
        Guard.Conflict(
            !area.Space.IsActive || area.Space.Usage != SpaceUsage.Rentable,
            "Alan artık aktif ve kiralanabilir olmadığından sözleşme uzatılamaz.",
            "Lease.SpaceNotRentable");
        Guard.Conflict(
            lease.LeaseGroupId != null && area.Space.Area != area.SnapshotArea,
            "Alanın yüzölçümü sözleşmeden sonra değişmiş; grubu yeniden yapılandırın.",
            "Lease.SpaceAreaChanged");
        await EnsureNoOccupancyAsync(
            [(area.SpaceId, area.Space.Path)],
            lease.EndDate.Date.AddDays(1),
            newEndDate,
            "NewEndDate",
            lease.Id,
            excludeLeaseGroupId ?? lease.LeaseGroupId,
            now);
        Guard.Forbidden(
            updateRate && !canOverrideRate,
            "Sözleşme tarifesini değiştirme yetkiniz bulunmuyor.",
            "Lease.OverrideRateForbidden");
        await EnsureRateOverridesAsync(rateOverrides, area.RentedArea, lease.IsRentFree);
        Guard.InvalidField(
            isVatApplied && !RentIncreasePolicy.IsValidVatRate(vatRate),
            "VatRate",
            "KDV oranı 0-100 arasında olmalıdır.",
            "Lease.InvalidVatRate");
    }

    public async Task EnsureRateOverridesAsync(
        IReadOnlyCollection<LeaseRateOverrideInput> rateOverrides,
        decimal area,
        bool isRentFree = false)
    {
        if (rateOverrides.Count == 0) return;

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
        string? explanation)
    {
        Guard.Conflict(
            lease.Areas.Count > 1,
            "Çok alanlı sözleşme onayı F3'te açılacak.",
            LeaseErrorCodes.MultiSpaceApprovalDisabled);
        var storedArea = Guard.NotFound(
            lease.Areas.OrderBy(item => item.Id).FirstOrDefault(),
            "Sözleşmede alan bulunamadı.",
            "Lease.SpaceMissing");
        var validated = (await ValidateApplicationDataAsync(
            [storedArea.SpaceId],
            lease.TenantId,
            lease.StartDate,
            lease.EndDate,
            lease.DueDay,
            (await leaseRateOverrideRepository.GetWithChargeTypeAsync(lease.Id))
                .Select(rate => new LeaseRateOverrideInput(
                    rate.ChargeTypeId,
                    rate.UnitValue,
                    rate.CalculationMethod,
                    rate.KdvRate))
                .ToList(),
            lease.IsRentFree,
            storedArea.RentedArea,
            isGroupFlow: lease.LeaseGroupId != null)).Single();
        await EnsureNoOccupancyAsync(
            [(validated.Space.SpaceId, validated.Space.Path)],
            lease.StartDate,
            lease.EndDate,
            SpaceIdsField,
            lease.Id,
            lease.LeaseGroupId);
        await leaseRepository.ReplaceLeaseAreasAsync(
            lease.Id,
            [(validated.Space, validated.RentedArea)]);
        Guard.Conflict(
            await leaseRepository.HasChargesAsync(lease.Id),
            "Taslak başvuruda beklenmeyen tahakkuk bulundu.",
            "Lease.DraftHasCharges");
        Guard.Conflict(
            await leaseRepository.HasCreationActivityAsync(lease.Id),
            "Taslak başvuruda beklenmeyen oluşturma geçmişi bulundu.",
            "Lease.DraftHasCreationActivity");
        await EnsureRequiredDocumentsAsync(lease.Id);

        var previews = await chargeGenerationService.ComposeLineItemsCoreAsync(
            new ComposeLeaseLineItemsInput(
                storedArea.SpaceId,
                lease.TenantId,
                lease.StartDate,
                lease.Id));
        if (!lease.IsRentFree)
        {
            var rentPreview = previews.SingleOrDefault(preview =>
                string.Equals(preview.ChargeTypeCode, BorcTipiConsts.Kira, StringComparison.OrdinalIgnoreCase));
            Guard.Conflict(
                rentPreview == null,
                "Kira Bedeli borç tipi aktif olmadan ücretli sözleşme onaylanamaz.",
                "Lease.ActiveRentChargeTypeRequired");
            Guard.Conflict(
                !rentPreview!.IsRateFound || rentPreview.Amount <= 0,
                "Ücretli sözleşme için pozitif bir kira bedeli tarifesi tanımlanmalıdır.",
                "Lease.PositiveRentRateRequired");
        }
        lease.IsKdvApplied = previews.Any(preview =>
            preview.Behavior == ChargeTypeBehavior.MonthlyFixed && preview.KdvRate > 0);
        var monthlyAmount = previews
            .Where(preview => string.Equals(
                preview.ChargeTypeCode,
                BorcTipiConsts.Kira,
                StringComparison.OrdinalIgnoreCase))
            .Sum(preview => preview.Amount);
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
            TransactionDate = DateTime.UtcNow,
            Description = "Sözleşme başvurusu onaylandı.",
            NewRentAmount = monthlyAmount
        });
    }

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
            ActionDate = DateTime.UtcNow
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

    public static List<LeaseRateOverride> BuildRateOverrides(
        int leaseId,
        IEnumerable<LeaseRateOverrideInput> inputs)
        => inputs.Select(input => new LeaseRateOverride
        {
            LeaseId = leaseId,
            ChargeTypeId = input.ChargeTypeId,
            UnitValue = input.UnitValue,
            CalculationMethod = input.CalculationMethod,
            KdvRate = input.VatRate
        }).ToList();

    public static string NormalizeRequiredExplanation(string? explanation)
    {
        var normalized = explanation?.Trim();
        Guard.Against(
            string.IsNullOrEmpty(normalized) || normalized.Length > 1000,
            "Açıklama zorunludur ve en fazla 1000 karakter olabilir.",
            "Lease.InvalidExplanation");
        return normalized!;
    }

    public static string? NormalizeOptionalExplanation(string? explanation)
    {
        var normalized = explanation?.Trim();
        if (string.IsNullOrEmpty(normalized)) return null;
        Guard.Against(
            normalized.Length > 1000,
            "Açıklama en fazla 1000 karakter olabilir.",
            "Lease.InvalidExplanation");
        return normalized;
    }
}
