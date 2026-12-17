using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Domain.Leases;
using KiraTakip.Domain.Pricing;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models;
using KiraTakip.Models.Common;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Services.Documents;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Documents;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Repositories.Interfaces.Tenants;
using KiraTakip.Services.Interfaces;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Reporting;
using KiraTakip.Services.Interfaces.Settings;
using static KiraTakip.Services.Leases.LeaseApplicationRules;

namespace KiraTakip.Services.Leases;

public class LeaseService(
    ILeaseRepository leaseRepository,
    ILeaseRateRepository leaseRateRepository,
    IChargeLineItemRepository chargeLineItemRepository,
    IChargeTypeRepository chargeTypeRepository,
    ITenantRepository tenantRepository,
    IChargeGenerationService chargeGenerationService,
    IUnitOfWork uow,
    IStatisticsService statisticsService,
    ILeaseReviewHistoryRepository reviewHistoryRepository,
    IDocumentRepository documentRepository,
    IDocumentTypeRepository documentTypeRepository,
    IApplicationUserRepository applicationUserRepository,
    ICurrentUserContext currentUserContext,
    ILeaseApplicationRules rules,
    IDocumentService documentService,
    IPermissionScopeReader scopeReader,
    IBusinessClock clock,
    IPreAllocationRepository preAllocationRepository,
    IOperationalPolicyProvider operationalPolicyProvider,
    ILeaseApproverPolicy approverPolicy,
    ICurrentUserPermissions currentUserPermissions) :ILeaseService, ITransactionalService
{
    public async Task<List<LeaseListItemDto>> GetAllAsync(GetLeasesInput input)
    {
        var list = await leaseRepository.GetListAsync(input.Filter, scopeReader.SpaceScope);
        await PopulateMonthlyAmountsAsync(list);

        return list;
    }

    public async Task<LeaseDetailDto> GetDetailsAsync(GetLeaseDetailsInput input)
    {
        var details = await leaseRepository.GetDetailsAsync(input.LeaseId, scopeReader.SpaceScope);
        if (details != null) return details;

        Guard.NotFound(
            await leaseRepository.GetByIdAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        throw new BusinessException(
            "Bu sözleşme yetki kapsamınızın dışındadır.",
            ErrorType.Forbidden,
            "Lease.OutOfScope");
    }

    public async Task<LeaseDetailDto> GetTenantDetailsAsync(GetTenantLeaseDetailsInput input)
        => Guard.NotFound(
            await leaseRepository.GetTenantDetailsAsync(
                input.LeaseId,
                input.TenantId,
                scopeReader.SpaceScope),
            "Sözleşme bulunamadı.",
            "TENANT_LEASE_NOT_FOUND");

    public async Task<IReadOnlyList<LeaseSpaceRootDto>> GetSpaceTreeRootsAsync()
        => await leaseRepository.GetSpaceTreeRootsAsync(scopeReader.SpaceScope);

    public Task<List<LeaseSpaceOptionDto>> GetSpaceOptionsAsync(GetLeaseSpaceOptionsInput input)
        => leaseRepository.GetSpaceOptionsByIdsAsync(input.SpaceIds, scopeReader.SpaceScope);

    public async Task<IReadOnlyList<LeaseSpaceTreeNodeDto>> GetSpaceTreeAsync(GetLeaseSpaceTreeInput input)
    {
        Guard.InvalidField(
            !LeaseInputRules.IsStartDateProvided(input.StartDate),
            nameof(input.StartDate),
            "Başlangıç tarihi zorunludur.",
            "Lease.StartDateRequired");
        Guard.InvalidField(
            !LeaseSchedulePolicy.HasValidDateRange(input.StartDate, input.EndDate),
            nameof(input.EndDate),
            "Bitiş tarihi başlangıç tarihinden sonra olmalıdır.",
            "Lease.InvalidDateRange");

        var rows = await leaseRepository.GetSpaceTreeRowsAsync(input.RootId, scopeReader.SpaceScope);
        if (rows.Count == 0) return [];

        if (input.TenantId is { } requestedTenantId
            && !await leaseRepository.IsTenantInScopeAsync(requestedTenantId, scopeReader.SpaceScope))
            input = input with { TenantId = null };

        var rootPath = rows.Single(row => row.Id == input.RootId).Path;
        var now = clock.Now;
        var records = (await leaseRepository.GetLeaseOccupancyAsync([rootPath], input.StartDate, input.EndDate))
            .Concat(await preAllocationRepository.GetActiveOverlappingAsync(
                [rootPath], input.StartDate, input.EndDate, now))
            .ToList();
        var exclusions = new OccupancyExclusions(null, input.LeaseId, null);

        var byParent = rows
            .Where(row => row.Id != input.RootId)
            .ToLookup(row => row.ParentId ?? 0);
        var nodes = new List<LeaseSpaceTreeNodeDto>();
        void Visit(LeaseSpaceTreeRow row, int depth)
        {
            nodes.Add(new LeaseSpaceTreeNodeDto(
                row.Id,
                row.ParentId,
                row.Name,
                row.NamePath,
                row.Area,
                depth,
                DetermineNodeState(row, input, records, exclusions)));
            foreach (var child in byParent[row.Id]
                         .OrderBy(item => item.SortOrder)
                         .ThenBy(item => item.Name, StringComparer.CurrentCulture))
                Visit(child, depth + 1);
        }

        Visit(rows.Single(row => row.Id == input.RootId), 0);
        return nodes;
    }

    private static LeaseSpaceNodeState DetermineNodeState(
        LeaseSpaceTreeRow row,
        GetLeaseSpaceTreeInput input,
        IReadOnlyList<OccupancyRecord> records,
        OccupancyExclusions exclusions)
    {
        if (row.Usage != SpaceUsage.Rentable)
            return LeaseSpaceNodeState.NotSelectable;

        var blockers = SpaceOccupancyPolicy.GetBlockers(
            (row.Id, row.Path), input.StartDate, input.EndDate, records, exclusions);
        if (blockers.Any(blocker => blocker.Kind == OccupancyKind.Lease))
            return LeaseSpaceNodeState.Occupied;
        if (blockers.Count == 0)
            return LeaseSpaceNodeState.Selectable;

        return input.TenantId is { } tenantId && blockers.All(blocker => blocker.TenantId == tenantId)
            ? LeaseSpaceNodeState.OwnPreAllocation
            : LeaseSpaceNodeState.PreAllocated;
    }

    public async Task<LeasePreAllocationPreviewDto> GetPreAllocationPreviewAsync(
        GetLeasePreAllocationPreviewInput input)
    {
        Guard.InvalidField(
            !LeaseInputRules.IsStartDateProvided(input.StartDate),
            nameof(input.StartDate),
            "Başlangıç tarihi zorunludur.",
            "Lease.StartDateRequired");
        Guard.InvalidField(
            !LeaseSchedulePolicy.HasValidDateRange(input.StartDate, input.EndDate),
            nameof(input.EndDate),
            "Bitiş tarihi başlangıç tarihinden sonra olmalıdır.",
            "Lease.InvalidDateRange");
        Guard.InvalidField(
            !LeasePreAllocationPreviewInputRules.IsWithinMaxIds(input.SpaceIds.Count),
            nameof(input.SpaceIds),
            $"En fazla {LeasePreAllocationPreviewInputRules.MaxIds} alan seçilebilir.",
            "Lease.PreAllocationPreviewTooManyIds");
        Guard.InvalidField(
            !LeasePreAllocationPreviewInputRules.IsWithinMaxIds(input.TenantIds.Count),
            nameof(input.TenantIds),
            $"En fazla {LeasePreAllocationPreviewInputRules.MaxIds} kiracı seçilebilir.",
            "Lease.PreAllocationPreviewTooManyIds");

        var tenantIds = new List<int>();
        foreach (var tenantId in input.TenantIds.Where(id => id > 0).Distinct().Order())
            if (await leaseRepository.IsTenantInScopeAsync(tenantId, scopeReader.SpaceScope))
                tenantIds.Add(tenantId);
        if (tenantIds.Count == 0 || input.SpaceIds.Count == 0)
            return LeasePreAllocationPreviewDto.Empty;

        var spaceIds = (await leaseRepository.GetSpaceOptionsByIdsAsync(
                input.SpaceIds.Distinct().ToList(), scopeReader.SpaceScope))
            .Select(option => option.Id)
            .ToList();
        if (spaceIds.Count == 0)
            return LeasePreAllocationPreviewDto.Empty;

        var active = await preAllocationRepository.GetActiveByTenantsAsync(tenantIds, clock.Now);
        var (toConvert, toRemove) = PreAllocationPolicy.PlanOnDraft(
            spaceIds,
            input.StartDate,
            input.EndDate,
            active.Select(item => (item.Id, item.SpaceId, item.StartDate, item.EndDate)));

        var removeItems = active.Where(item => toRemove.Contains(item.Id)).ToList();
        var inScopeRemovals = removeItems.Where(item => scopeReader.IsSpaceInScope(item.Space.Path)).ToList();
        return new LeasePreAllocationPreviewDto(
            await ToRemindersAsync(active.Where(item => toConvert.Contains(item.Id)
                && scopeReader.IsSpaceInScope(item.Space.Path))),
            await ToRemindersAsync(inScopeRemovals),
            inScopeRemovals.Count != removeItems.Count);
    }

    private async Task<IReadOnlyList<PreAllocationReminderDto>> ToRemindersAsync(IEnumerable<PreAllocation> items)
    {
        var reminders = new List<PreAllocationReminderDto>();
        foreach (var item in items)
        {
            var space = await leaseRepository.GetSpaceContextAsync(item.SpaceId);
            reminders.Add(new PreAllocationReminderDto(
                item.Id,
                item.SpaceId,
                space?.NamePath ?? item.Space.Name,
                item.StartDate,
                item.EndDate,
                item.HoldUntil));
        }

        return reminders;
    }

    public async Task<int> CreateDraftAsync(CreateLeaseDraftInput input)
    {
        LeaseInputGuards.EnsureDueDateRuleType(input.DueDateRuleType);
        LeaseInputGuards.EnsurePerformanceBond(input.PerformanceBondAmount);
        DocumentUploadTypeGuard.EnsureAllowed(
            (input.Documents ?? []).Select(document => document.DocumentTypeId),
            await documentService.GetTypesAsync(new GetDocumentTypesInput(DocumentOwnerType.Lease)),
            "Lease");
        var actorUserId = await ResolveActorAsync();
        var validated = await rules.ValidateApplicationDataAsync(
            input.SpaceIds,
            input.TenantId,
            input.StartDate,
            input.EndDate,
            input.DueDay,
            input.RateOverrides,
            input.IsRentFree,
            billedAreas: new LeaseBilledAreaRequest(
                input.BilledAreas, await approverPolicy.CanEditBilledAreaAsync(), new Dictionary<int, decimal>()),
            billingTerms: new LeaseBillingTerms(input.BillingPeriod, input.DueDateRuleType, input.IsTufeIncreaseEnabled));
        var plan = await rules.PlaceAsync(new LeasePlacementRequest(
            validated.Select(item => item.Space).ToList(),
            [input.TenantId],
            input.StartDate,
            input.EndDate,
            input.ShownPreAllocationIds,
            input.ConfirmPreAllocationRemoval));

        var lease = new Lease
        {
            LeaseNo = await GenerateLeaseNoAsync(),
            TenantId = input.TenantId,
            StartDate = input.StartDate,
            EndDate = input.EndDate,
            Description = input.Description,
            Status = LeaseStatus.Draft,
            DueDateRuleType = input.DueDateRuleType,
            DueDay = input.DueDay,
            IsRentFree = input.IsRentFree,
            BillingPeriod = input.BillingPeriod,
            IsTufeIncreaseEnabled = input.IsTufeIncreaseEnabled,
            PerformanceBondAmount = input.PerformanceBondAmount,
            CreatedBy = actorUserId
        };
        await leaseRepository.AddAsync(lease);
        await uow.SaveChangesAsync();

        await leaseRepository.ReplaceLeaseAreasAsync(lease.Id, ToAreaRows(plan, validated));
        await leaseRateRepository.ReplaceAsync(
            lease.Id,
            lease.TenantId,
            lease.StartDate,
            BuildRateOverrides(lease.Id, input.RateOverrides));
        await reviewHistoryRepository.AddAsync(new LeaseReviewHistory
        {
            LeaseId = lease.Id,
            ActionType = LeaseReviewActionType.DraftCreated,
            ToStatus = LeaseStatus.Draft,
            ActorUserId = actorUserId,
            ActionDate = clock.Now
        });
        await AddBilledAreaChangesAsync(lease, validated, new Dictionary<int, decimal>(), actorUserId);
        await uow.SaveChangesAsync();
        await rules.ApplyPreAllocationPlanAsync(
            plan,
            [new LeasePlanTarget(input.TenantId, lease.Id, lease.LeaseNo)],
            actorUserId);

        foreach (var document in input.Documents ?? [])
        {
            await documentService.AttachToCreatedRecordAsync(new UploadDocumentInput(
                DocumentOwnerType.Lease,
                lease.Id,
                document.DocumentTypeId,
                document.FileName,
                document.MimeType,
                document.Content));
        }

        return lease.Id;
    }

    public Task<LeaseDraftEditDto?> GetDraftForEditAsync(GetLeaseDraftInput input)
        => leaseRepository.GetDraftForEditAsync(input.LeaseId, scopeReader.SpaceScope);

    public async Task<IReadOnlyList<LeaseReviewHistoryDto>> GetReviewHistoryAsync(GetLeaseReviewHistoryInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        EnsureLeaseInScope(lease);
        return await reviewHistoryRepository.GetByLeaseIdAsync(input.LeaseId);
    }

    public async Task UpdateDraftAsync(UpdateLeaseDraftInput input)
    {
        var actorUserId = await ResolveActorAsync();
        var lease = await GetApplicationForMutationAsync(
            input.LeaseId,
            actorUserId,
            input.ExpectedRowVersion,
            LeaseApplicationLifecycle.CanEditDraft,
            requireOwner: true,
            allowApprover: true);
        EnsureNotGrouped(lease);
        var plan = await ApplyApplicationChangesAsync(new ApplyApplicationChangesInput(
            lease,
            input.SpaceIds,
            input.TenantId,
            input.StartDate,
            input.EndDate,
            input.DueDateRuleType,
            input.DueDay,
            input.Description,
            input.RateOverrides,
            input.IsRentFree,
            input.BillingPeriod,
            input.IsTufeIncreaseEnabled,
            input.PerformanceBondAmount,
            input.ShownPreAllocationIds,
            input.ConfirmPreAllocationRemoval,
            LeaseApplicationLifecycle.CanEditDraft,
            input.BilledAreas,
            await approverPolicy.CanEditBilledAreaAsync(),
            actorUserId));
        await AddReviewAsync(
            lease,
            LeaseReviewActionType.DraftUpdated,
            LeaseStatus.Draft,
            LeaseStatus.Draft,
            actorUserId);
        await uow.SaveChangesAsync();
        await rules.ApplyPreAllocationPlanAsync(
            plan,
            [new LeasePlanTarget(input.TenantId, lease.Id, lease.LeaseNo)],
            actorUserId);
    }

    public async Task ResubmitRevisionAsync(ResubmitLeaseRevisionInput input)
    {
        var actorUserId = await ResolveActorAsync();
        var lease = await GetApplicationForMutationAsync(
            input.LeaseId,
            actorUserId,
            input.ExpectedRowVersion,
            status => LeaseApplicationLifecycle.CanTransition(status, LeaseStatus.Draft),
            requireOwner: true);
        EnsureNotGrouped(lease);
        var plan = await ApplyApplicationChangesAsync(new ApplyApplicationChangesInput(
            lease,
            input.SpaceIds,
            input.TenantId,
            input.StartDate,
            input.EndDate,
            input.DueDateRuleType,
            input.DueDay,
            input.Description,
            input.RateOverrides,
            input.IsRentFree,
            input.BillingPeriod,
            input.IsTufeIncreaseEnabled,
            input.PerformanceBondAmount,
            input.ShownPreAllocationIds,
            input.ConfirmPreAllocationRemoval,
            status => LeaseApplicationLifecycle.CanTransition(status, LeaseStatus.Draft),
            input.BilledAreas,
            await approverPolicy.CanEditBilledAreaAsync(),
            actorUserId));
        lease.Status = LeaseStatus.Draft;
        await AddReviewAsync(
            lease,
            LeaseReviewActionType.Resubmitted,
            LeaseStatus.RevisionRequested,
            LeaseStatus.Draft,
            actorUserId,
            NormalizeOptionalExplanation(input.Explanation));
        await uow.SaveChangesAsync();
        await rules.ApplyPreAllocationPlanAsync(
            plan,
            [new LeasePlanTarget(input.TenantId, lease.Id, lease.LeaseNo)],
            actorUserId);
    }

    public async Task RequestRevisionAsync(RequestLeaseRevisionInput input)
    {
        var actorUserId = await ResolveActorAsync();
        var lease = await GetApplicationForMutationAsync(
            input.LeaseId,
            actorUserId,
            input.ExpectedRowVersion,
            status => LeaseApplicationLifecycle.CanTransition(status, LeaseStatus.RevisionRequested),
            requireOwner: false);
        var explanation = NormalizeRequiredExplanation(input.Explanation);
        lease.Status = LeaseStatus.RevisionRequested;
        await AddReviewAsync(
            lease,
            LeaseReviewActionType.RevisionRequested,
            LeaseStatus.Draft,
            LeaseStatus.RevisionRequested,
            actorUserId,
            explanation);
        await uow.SaveChangesAsync();
    }

    public async Task DeleteDraftAsync(DeleteLeaseDraftInput input)
    {
        var actorUserId = await ResolveActorAsync();
        await LockLeaseRootsAsync(input.LeaseId);
        var lease = await GetApplicationForMutationAsync(
            input.LeaseId,
            actorUserId,
            input.ExpectedRowVersion,
            LeaseApplicationLifecycle.CanDeleteApplication,
            requireOwner: false);
        EnsureNotGrouped(lease);
        Guard.Conflict(
            await leaseRepository.HasChargesAsync(lease.Id),
            "Tahakkuk bulunan başvuru silinemez.",
            "Lease.DraftHasCharges");
        var explanation = NormalizeRequiredExplanation(input.Explanation);
        await AddReviewAsync(
            lease,
            LeaseReviewActionType.Deleted,
            lease.Status,
            null,
            actorUserId,
            explanation);
        await leaseRateRepository.SoftDeleteByLeaseIdAsync(lease.Id);
        await documentRepository.SoftDeleteByOwnerAsync(DocumentOwnerType.Lease, lease.Id);
        lease.IsDeleted = true;
        lease.IsActive = false;
        await uow.SaveChangesAsync();
    }

    public async Task ApproveAsync(ApproveLeaseInput input)
    {
        var actorUserId = await ResolveActorAsync();
        await LockLeaseRootsAsync(input.LeaseId);
        var lease = await GetApplicationForMutationAsync(
            input.LeaseId,
            actorUserId,
            input.ExpectedRowVersion,
            status => LeaseApplicationLifecycle.CanTransition(status, LeaseStatus.Active),
            requireOwner: false);
        EnsureNotGrouped(lease);
        await rules.ActivateAsync(
            lease,
            actorUserId,
            input.Explanation,
            input.RateDecisions);
        await uow.SaveChangesAsync();
        await chargeGenerationService.GenerateForLeaseAsync(
            new GenerateLeaseChargesInput(lease.Id));
    }

    public async Task<LeaseApprovalPreviewDto> GetApprovalPreviewAsync(GetLeaseApprovalPreviewInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetForDecisionAsync(input.LeaseId, scopeReader.SpaceScope),
            "Sözleşme başvurusu bulunamadı veya yetki kapsamınızın dışında.",
            "Lease.DraftNotFound");
        EnsureNotGrouped(lease);
        return await rules.GetApprovalPreviewAsync(lease);
    }

    public async Task ExtendAsync(ExtendLeaseInput input)
    {
        LeaseInputGuards.EnsureInflationRate(input.InflationRate);
        LeaseInputGuards.EnsureActivityDescription(input.Description);
        await LockLeaseRootsAsync(input.LeaseId);
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");

        EnsureLeaseInScope(lease);
        EnsureNotGrouped(lease);
        await rules.EnsureExtensionAllowedAsync(
            lease,
            input.NewEndDate,
            input.IsVatApplied,
            input.VatRate);

        var oldAmount = await statisticsService.GetMonthlyAmountAsync(
            new GetLeaseMonthlyAmountAtMonthInput(LeaseAmountContextMapper.FromLease(lease), lease.EndDate.Date));
        var written = await rules.ApplyExtensionRatesAsync(
            lease,
            input.NewEndDate,
            await currentUserPermissions.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate),
            BuildExtensionDecisions(lease, input.RateDecisions, input.RateOverrides));
        if (written.Count > 0) await uow.SaveChangesAsync();

        var newAmount = await statisticsService.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(
            LeaseAmountContextMapper.FromLease(lease),
            LeaseRateSelectionPolicy.EffectiveMonthForExtension(
                lease.EndDate.Date.AddDays(1), (int)lease.BillingPeriod, lease.StartDate)));

        var oldEndDate = lease.EndDate;
        lease.EndDate = input.NewEndDate;
        lease.Status = LeaseStatus.Active;
        lease.IsKdvApplied = input.IsVatApplied;

        decimal? vatAmount = input.IsVatApplied ? RentIncreasePolicy.CalculateVatAmount(newAmount, input.VatRate) : null;
        decimal? vatIncludedAmount = input.IsVatApplied ? RentIncreasePolicy.CalculateVatIncludedAmount(newAmount, input.VatRate) : null;

        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = input.LeaseId,
            ActivityType = LeaseActivityType.Extension,
            TransactionDate = clock.Now,
            Description = input.Description ?? "Sözleşme süresi uzatıldı.",
            OldEndDate = oldEndDate,
            NewEndDate = input.NewEndDate,
            OldRentAmount = oldAmount,
            NewRentAmount = newAmount,
            InflationRate = input.InflationRate,
            IsKdvApplied = input.IsVatApplied,
            KdvRate = input.IsVatApplied ? input.VatRate : null,
            KdvAmount = vatAmount,
            KdvIncludedAmount = vatIncludedAmount
        });

        await uow.SaveChangesAsync();
        await chargeGenerationService.GenerateForLeaseAsync(new GenerateLeaseChargesInput(input.LeaseId));
    }

    public async Task<LeaseExtensionPreviewDto> GetExtensionPreviewAsync(GetLeaseExtensionPreviewInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        EnsureLeaseInScope(lease);
        EnsureNotGrouped(lease);
        await rules.EnsureExtensionAllowedAsync(lease, input.NewEndDate, false, 0);
        return await rules.GetExtensionPreviewAsync(lease, input.NewEndDate);
    }

    public async Task<IReadOnlyList<RetainedChargeDto>> TerminateAsync(TerminateLeaseInput input)
    {
        LeaseInputGuards.EnsureTerminationReason(input.TerminationReason);
        LeaseInputGuards.EnsureActivityDescription(input.Description);
        await LockLeaseRootsAsync(input.LeaseId);
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");

        EnsureLeaseInScope(lease);
        EnsureNotGrouped(lease);
        Guard.Conflict(
            !LeaseLifecycle.CanTerminate(lease.Status),
            "Yalnız aktif sözleşme feshedilebilir.",
            "Lease.NotActive");
        Guard.InvalidField(
            input.TerminationDate.Date < lease.StartDate.Date || input.TerminationDate.Date > lease.EndDate.Date,
            nameof(input.TerminationDate),
            "Fesih tarihi sözleşme başlangıç ve bitiş tarihleri arasında olmalıdır.",
            LeaseErrorCodes.TerminationDateOutOfRange);

        lease.Status = LeaseStatus.Terminated;
        lease.TerminationDate = input.TerminationDate;
        lease.TerminationReason = input.TerminationReason;
        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = input.LeaseId,
            ActivityType = LeaseActivityType.Termination,
            TransactionDate = clock.Now,
            Description = input.Description ?? input.TerminationReason
        });

        await uow.SaveChangesAsync();
        return await chargeGenerationService.CancelFutureChargesAsync(
            new CancelFutureLeaseChargesInput(input.LeaseId, input.TerminationDate));
    }

    public async Task UpdateDueDateAsync(UpdateLeaseDueDateInput input)
    {
        LeaseInputGuards.EnsureDueDateRuleType(input.RuleType, nameof(input.RuleType));
        LeaseInputGuards.EnsureActivityDescription(input.Description);
        Guard.Against(
            !LeaseSchedulePolicy.IsValidDueDay(input.DueDay),
            "Vade günü 1-31 arasında olmalıdır.",
            "Lease.InvalidDueDay");

        await LockLeaseRootsAsync(input.LeaseId);
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");

        EnsureLeaseInScope(lease);
        Guard.Conflict(
            !LeaseLifecycle.CanUpdateDueDate(lease.Status),
            "Yalnız aktif sözleşmenin vadesi güncellenebilir.",
            "Lease.NotActive");
        Guard.Conflict(
            lease.BillingPeriod != BillingPeriod.Monthly,
            "3 veya 12 aylık faturalamada vade kuralı değiştirilemez.",
            LeaseErrorCodes.DueDateLockedForPeriod);

        var oldRuleType = lease.DueDateRuleType;
        var oldDueDay = lease.DueDay;
        if (oldRuleType == input.RuleType && oldDueDay == input.DueDay) return;

        await TouchGroupAsync(lease);
        lease.DueDateRuleType = input.RuleType;
        lease.DueDay = input.DueDay;
        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = input.LeaseId,
            ActivityType = LeaseActivityType.ChargeRegeneration,
            TransactionDate = clock.Now,
            Description = input.Description
                ?? $"Vade kuralı güncellendi: {oldRuleType}({oldDueDay}) → {input.RuleType}({input.DueDay})"
        });

        await uow.SaveChangesAsync();
        await chargeGenerationService.RecalculatePendingDueDatesAsync(
            new RecalculateLeaseDueDatesInput(input.LeaseId));
    }

    public async Task UpdatePerformanceBondAsync(UpdateLeasePerformanceBondInput input)
    {
        LeaseInputGuards.EnsurePerformanceBond(input.PerformanceBondAmount);

        await LockLeaseRootsAsync(input.LeaseId);
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");

        EnsureLeaseInScope(lease);
        if (lease.PerformanceBondAmount == input.PerformanceBondAmount) return;

        await TouchGroupAsync(lease);
        lease.PerformanceBondAmount = input.PerformanceBondAmount;
        lease.UpdatedAt = clock.Now;
        await uow.SaveChangesAsync();
    }

    public async Task RegenerateAsync(RegenerateLeaseInput input)
    {
        Guard.InvalidField(
            !LeaseInputRules.IsStartDateProvided(input.StartDate),
            nameof(input.StartDate),
            "Başlangıç tarihi zorunludur.",
            LeaseErrorCodes.RegenerationStartDateRequired);
        await LockLeaseRootsAsync(input.LeaseId);
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");

        EnsureLeaseInScope(lease);
        Guard.Conflict(
            !LeaseLifecycle.CanRegenerateCharges(lease.Status),
            "Yalnız aktif sözleşmenin tahakkukları yeniden üretilebilir.",
            "Lease.NotActive");
        Guard.Conflict(
            input.ProtectedSignature == null,
            "Önizleme bilgisi eksik. Önizlemeyi yenileyip tekrar deneyin.",
            LeaseErrorCodes.RegenerationPreviewChanged);
        await rules.EnsureRateOverridesAsync(
            input.RateOverrides,
            lease.Areas.Sum(area => area.RentedArea),
            lease.IsRentFree);
        await TouchGroupAsync(lease);

        await rules.ApplyRegenerationRatesAsync(
            lease,
            new DateTime(input.StartDate.Year, input.StartDate.Month, 1),
            await currentUserPermissions.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate),
            BuildRegenerationDecisions(lease, input).ToList());

        await chargeGenerationService.RegenerateAsync(
            new RegenerateLeaseChargesInput(
                input.LeaseId,
                input.StartDate,
                input.ProtectedSignature));

        lease.ActivityLog.Add(new LeaseActivityLog
        {
            LeaseId = input.LeaseId,
            ActivityType = LeaseActivityType.ChargeRegeneration,
            TransactionDate = clock.Now,
            Description = $"{input.StartDate:MMMM yyyy} tarihinden itibaren ödenmemiş tahakkuklar yeniden üretildi."
        });
        await uow.SaveChangesAsync();
    }

    public async Task<RegenerationPreviewDto> GetRegenerationPreviewAsync(GetRegenerationPreviewInput input)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetWithActivityLogAsync(input.LeaseId),
            $"Sözleşme {input.LeaseId} bulunamadı.",
            "Lease.NotFound");
        EnsureLeaseInScope(lease);
        var preview = await chargeGenerationService.GetRegenerationPreviewAsync(input);
        var current = await rules.GetRegenerationRatesAsync(lease, preview.StartMonth);
        preview = preview with { StoreMessages = await rules.GetStoreMismatchesAsync(lease, preview.StartMonth, lease.EndDate, current) };
        var lines = preview.Rates
            .Select(rate =>
            {
                var item = current.FirstOrDefault(line =>
                    line.Current.LeaseAreaId == rate.LeaseAreaId && line.Current.ChargeTypeId == rate.ChargeTypeId);
                return item == null
                    ? rate
                    : rate with
                    {
                        CurrentSource = item.Current.Source,
                        CurrentMethod = item.Current.CalculationMethod,
                        CurrentUnitValue = item.Current.UnitValue,
                        CurrentKdvRate = item.Current.KdvRate,
                        NeedsDecision = item.NeedsDecision,
                        BlocksNotCharged = item.BlocksExtension
                    };
            })
            .ToList();
        var listed = lines.Select(rate => (rate.LeaseAreaId, rate.ChargeTypeId)).ToHashSet();
        lines.AddRange(current
            .Where(item => !listed.Contains((item.Current.LeaseAreaId, item.Current.ChargeTypeId)))
            .Select(item => new RegenerationRateLineDto(
                item.Current.LeaseAreaId,
                item.Current.SpaceId,
                item.Current.ChargeTypeId,
                item.Current.ChargeTypeName,
                item.OldSource,
                item.OldMethod,
                item.OldUnitValue,
                item.OldKdvRate,
                preview.StartMonth,
                null,
                item.UpdatesExistingRowAtEffectiveFrom,
                item.Current.Source,
                item.Current.CalculationMethod,
                item.Current.UnitValue,
                item.Current.KdvRate,
                item.NeedsDecision,
                item.BlocksExtension)));
        return preview with { Rates = lines };
    }

    private static IReadOnlyCollection<LeaseRateFreezeDecision> BuildRegenerationDecisions(
        Lease lease, RegenerateLeaseInput input)
    {
        var explicitDecisions = input.RateDecisions ?? [];
        var given = explicitDecisions.Select(d => (d.LeaseAreaId, d.ChargeTypeId)).ToHashSet();
        var fromOverrides = input.RateOverrides.SelectMany(rate => lease.Areas
            .OrderBy(area => area.Id)
            .Where(area => !given.Contains((area.Id, rate.ChargeTypeId)))
            .Select(area => new LeaseRateFreezeDecision(
                area.Id, rate.ChargeTypeId, false, rate.CalculationMethod, rate.UnitValue, rate.VatRate)));
        return explicitDecisions.Concat(fromOverrides).ToList();
    }

    public Task<IList<ChargeLineItemPreview>> GetDefaultLineItemsAsync(ComposeLeaseLineItemsInput input)
        => chargeGenerationService.ComposeLineItemsAsync(input);

    public async Task<List<LeaseListItemDto>> GetByTenantAsync(GetLeasesByTenantInput input)
    {
        var list = await leaseRepository.GetByTenantIdAsync(input.TenantId, scopeReader.SpaceScope);
        await PopulateMonthlyAmountsAsync(list);

        return list;
    }

    public async Task<PagedResult<LeaseListItemDto>> GetPagedAsync(GetPagedLeasesInput input)
    {
        var result = await leaseRepository.GetPagedListAsync(
            input.Query,
            input.Filter,
            scopeReader.SpaceScope);
        await PopulateMonthlyAmountsAsync(result.Items);
        return result;
    }

    public Task<int> GetTerminatedCountAsync(GetTerminatedLeaseCountInput input)
        => leaseRepository.GetTerminatedCountAsync(scopeReader.SpaceScope);

    public async Task<PagedResult<LeaseListItemDto>> GetTenantPortalLeasesPageAsync(
        GetTenantPortalLeasesPageInput input)
    {
        var result = await leaseRepository.GetTenantPortalPagedListAsync(
            input.TenantId,
            input.Query,
            scopeReader.SpaceScope);
        await PopulateMonthlyAmountsAsync(result.Items);
        return result;
    }

    public async Task<List<LeaseListItemDto>> GetSameAreaLeasesAsync(GetSameAreaLeasesInput input)
    {
        var lease = await GetDetailsAsync(new GetLeaseDetailsInput(input.LeaseId));
        var spaceIds = lease.Areas.Select(area => area.SpaceId).Distinct().ToList();
        var list = await leaseRepository.GetBySpaceIdsAsync(spaceIds, input.LeaseId, scopeReader.SpaceScope);
        await PopulateMonthlyAmountsAsync(list);

        return list;
    }

    public async Task<PagedResult<LeaseListItemDto>> GetSpaceLeasesPageAsync(GetSpaceLeasesPageInput input)
    {
        var path = await GetScopedSpacePathAsync(input.SpaceId);
        var result = await leaseRepository.GetSubtreePagedListAsync(path, input.Query, scopeReader.SpaceScope);
        await PopulateMonthlyAmountsAsync(result.Items);
        var threshold = operationalPolicyProvider.Current.LeaseExpiringSoonStatusDays;
        foreach (var item in result.Items)
            item.IsExpiringSoon = LeaseOccupancyPolicy.IsExpiringSoon(
                item.Status, item.StartDate, item.EndDate, item.TerminationDate, clock.Today, threshold);
        return result;
    }

    public async Task<int> GetSpaceLeaseCountAsync(GetSpaceLeaseCountInput input)
        => await leaseRepository.CountSubtreeAsync(await GetScopedSpacePathAsync(input.SpaceId), scopeReader.SpaceScope);

    public async Task<Dictionary<int, SpaceLeaseSummaryDto>> GetSpaceLeaseSummariesAsync(GetSpaceLeaseSummariesInput input)
    {
        var rows = await leaseRepository.GetActiveTenantRowsAsync(input.SpaceIds, scopeReader.SpaceScope);
        var threshold = operationalPolicyProvider.Current.LeaseExpiringSoonStatusDays;
        var today = clock.Today;
        var summaries = new Dictionary<int, SpaceLeaseSummaryDto>();
        foreach (var group in rows.GroupBy(row => row.SpaceId))
        {
            if (group.Any(row => !row.IsVisible)) continue;
            var tenants = group.GroupBy(row => row.TenantId).ToList();
            var label = tenants.Count == 1
                ? tenants[0].First().TenantName
                : $"Grup ({tenants.Count} kiracı)";

            var leaseIds = group.Select(row => row.LeaseId).Distinct().ToList();
            var groupIds = group.Select(row => row.LeaseGroupId).Distinct().ToList();
            int? leaseId = leaseIds.Count == 1 ? leaseIds[0] : null;
            int? leaseGroupId = leaseId == null && groupIds.Count == 1 ? groupIds[0] : null;

            var isExpiringSoon = group.All(row => LeaseOccupancyPolicy.IsExpiringSoon(
                row.Status, row.StartDate, row.EndDate, row.TerminationDate, today, threshold));
            summaries[group.Key] = new SpaceLeaseSummaryDto(label, leaseId, leaseGroupId, isExpiringSoon);
        }
        return summaries;
    }

    private async Task<string> GetScopedSpacePathAsync(int spaceId)
    {
        var space = Guard.NotFound(
            await leaseRepository.GetSpaceContextAsync(spaceId),
            "Alan bulunamadı.",
            "Lease.SpaceNotFound");
        Guard.Forbidden(
            !scopeReader.IsSpaceInScope(space.Path),
            "Bu alan için yetkiniz yok.",
            "Lease.OutOfScope");
        return space.Path;
    }

    public Task<Dictionary<int, decimal?>> GetDepositsAsync(GetLeaseDepositsInput input)
        => chargeLineItemRepository.GetDepositAmountsByLeaseIdsAsync(
            input.LeaseIds,
            input.TenantId);

    private async Task LockLeaseRootsAsync(int leaseId)
        => await rules.AcquireRootLocksAsync(
            await leaseRepository.GetSpacePathsByLeaseAsync(leaseId, scopeReader.SpaceScope));

    private sealed record ApplyApplicationChangesInput(
        Lease Lease,
        IReadOnlyList<int> SpaceIds,
        int TenantId,
        DateTime StartDate,
        DateTime EndDate,
        DueDateRuleType DueDateRuleType,
        int DueDay,
        string? Description,
        IReadOnlyCollection<LeaseRateOverrideInput> RateOverrides,
        bool IsRentFree,
        BillingPeriod BillingPeriod,
        bool IsTufeIncreaseEnabled,
        decimal? PerformanceBondAmount,
        IReadOnlyList<int>? ShownPreAllocationIds,
        bool ConfirmPreAllocationRemoval,
        Func<LeaseStatus, bool> CanProceed,
        IReadOnlyList<LeaseSpaceAreaInput>? BilledAreas,
        bool CanEditBilledArea,
        string ActorUserId);

    private async Task<LeasePlacementPlan> ApplyApplicationChangesAsync(ApplyApplicationChangesInput input)
    {
        var lease = input.Lease;
        var spaceIds = input.SpaceIds;
        var tenantId = input.TenantId;
        var startDate = input.StartDate;
        var endDate = input.EndDate;
        var dueDateRuleType = input.DueDateRuleType;
        var dueDay = input.DueDay;
        var description = input.Description;
        var rateOverrides = input.RateOverrides;
        var isRentFree = input.IsRentFree;
        var shownPreAllocationIds = input.ShownPreAllocationIds;
        var confirmPreAllocationRemoval = input.ConfirmPreAllocationRemoval;
        var canProceed = input.CanProceed;
        var billedAreas = input.BilledAreas;
        var canEditBilledArea = input.CanEditBilledArea;
        var actorUserId = input.ActorUserId;
        LeaseInputGuards.EnsureDueDateRuleType(dueDateRuleType);
        LeaseInputGuards.EnsurePerformanceBond(input.PerformanceBondAmount);
        Guard.Conflict(
            !LeaseApplicationLifecycle.CanChangeBillingTerms(lease.Status)
                && (input.BillingPeriod != lease.BillingPeriod
                    || input.IsTufeIncreaseEnabled != lease.IsTufeIncreaseEnabled),
            "Faturalama dönemi ve TÜFE işareti yalnız taslak veya revizyon durumunda değiştirilebilir.",
            LeaseErrorCodes.BillingTermsLocked);
        var currentPaths = await leaseRepository.GetSpacePathsByLeaseAsync(lease.Id, scopeReader.SpaceScope);
        var storedAreas = lease.Areas.ToDictionary(area => area.SpaceId, area => area.RentedArea);
        var validated = await rules.ValidateApplicationDataAsync(
            spaceIds,
            tenantId,
            startDate,
            endDate,
            dueDay,
            rateOverrides,
            isRentFree,
            billedAreas: new LeaseBilledAreaRequest(billedAreas, canEditBilledArea, storedAreas),
            billingTerms: new LeaseBillingTerms(input.BillingPeriod, dueDateRuleType, input.IsTufeIncreaseEnabled));
        var plan = await rules.PlaceAsync(new LeasePlacementRequest(
            validated.Select(item => item.Space).ToList(),
            [tenantId],
            startDate,
            endDate,
            shownPreAllocationIds,
            confirmPreAllocationRemoval,
            ExcludeLeaseId: lease.Id,
            AdditionalLockPaths: currentPaths));
        await EnsureUnchangedSinceLoadAsync(lease, canProceed);

        // Yalnız alan/tarife değişse de sözleşme satırı güncellensin; RowVersion eşzamanlı onayı yakalar.
        lease.UpdatedAt = clock.Now;
        lease.TenantId = tenantId;
        lease.StartDate = startDate;
        lease.EndDate = endDate;
        lease.DueDateRuleType = dueDateRuleType;
        lease.DueDay = dueDay;
        lease.Description = description;
        lease.IsRentFree = isRentFree;
        lease.BillingPeriod = input.BillingPeriod;
        lease.IsTufeIncreaseEnabled = input.IsTufeIncreaseEnabled;
        lease.PerformanceBondAmount = input.PerformanceBondAmount;
        await leaseRepository.ReplaceLeaseAreasAsync(lease.Id, ToAreaRows(plan, validated));
        await leaseRateRepository.ReplaceAsync(
            lease.Id,
            lease.TenantId,
            lease.StartDate,
            BuildRateOverrides(lease.Id, rateOverrides));
        await AddBilledAreaChangesAsync(lease, validated, storedAreas, actorUserId);
        return plan;
    }

    private static List<(LeaseSpaceContextDto Space, decimal RentedArea)> ToAreaRows(
        LeasePlacementPlan plan,
        IReadOnlyList<ValidatedLeaseApplication> validated)
    {
        var bySpace = validated.ToDictionary(item => item.Space.SpaceId);
        return plan.Spaces
            .Select(space =>
            {
                var item = bySpace[space.SpaceId];
                return (space, item.RentedArea == item.Space.Area ? space.Area : item.RentedArea);
            })
            .ToList();
    }

    private async Task AddBilledAreaChangesAsync(
        Lease lease,
        IReadOnlyList<ValidatedLeaseApplication> validated,
        IReadOnlyDictionary<int, decimal> storedAreas,
        string actorUserId)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        foreach (var item in validated)
        {
            var stored = storedAreas.GetValueOrDefault(item.Space.SpaceId, item.Space.Area);
            if (item.RentedArea == stored) continue;

            await AddReviewAsync(
                lease,
                LeaseReviewActionType.BilledAreaChanged,
                lease.Status,
                lease.Status,
                actorUserId,
                $"{item.Space.Name}: {stored.ToString("N2", culture)} → {item.RentedArea.ToString("N2", culture)} m²");
        }
    }

    /// <summary>Sözleşme yalnız tüm alanları kapsamdaysa görünür (K32). Lease.Areas (Space yüklü) dolu olmalıdır.</summary>
    private void EnsureLeaseInScope(Lease lease)
        => Guard.Forbidden(
            !scopeReader.AreAllSpacesInScope(lease.Areas.Select(area => area.Space.Path).ToList()),
            "Bu sözleşme yetki kapsamınızın dışındadır.",
            "Lease.OutOfScope");

    /// <summary>Grup üyesi tek başına değişince grubun sürümü de değişir; eski grup formları reddedilir.</summary>
    private async Task TouchGroupAsync(Lease lease)
    {
        if (lease.LeaseGroupId is int groupId)
            await leaseRepository.TouchGroupAsync(groupId);
    }

    private static void EnsureNotGrouped(Lease lease)
        => Guard.Conflict(
            lease.LeaseGroupId != null,
            "Paylaşımlı grup sözleşmesi için grup işlemleri kullanılmalıdır.",
            "Lease.GroupOperationRequired");

    private async Task EnsureUnchangedSinceLoadAsync(Lease lease, Func<LeaseStatus, bool> canProceed)
    {
        var state = await leaseRepository.GetDecisionStateAsync(lease.Id);
        Guard.Conflict(
            state is not { } current
                || !canProceed(current.Status)
                || !current.RowVersion.SequenceEqual(lease.RowVersion),
            "Başvuru başka bir kullanıcı tarafından güncellenmiş. Sayfayı yenileyin.",
            "Lease.ConcurrencyConflict");
    }

    private async Task<Lease> GetApplicationForMutationAsync(
        int leaseId,
        string actorUserId,
        byte[] expectedRowVersion,
        Func<LeaseStatus, bool> canProceed,
        bool requireOwner,
        bool allowApprover = false)
    {
        var lease = Guard.NotFound(
            await leaseRepository.GetForDecisionAsync(leaseId, scopeReader.SpaceScope),
            "Sözleşme başvurusu bulunamadı veya yetki kapsamınızın dışında.",
            "Lease.DraftNotFound");
        Guard.Conflict(
            !canProceed(lease.Status),
            "İşlem başvurunun mevcut durumunda yapılamaz.",
            "Lease.InvalidDraftStatus");
        Guard.Conflict(
            expectedRowVersion.Length == 0
                || !lease.RowVersion.SequenceEqual(expectedRowVersion),
            "Başvuru başka bir kullanıcı tarafından güncellenmiş. Sayfayı yenileyin.",
            "Lease.ConcurrencyConflict");
        Guard.Forbidden(
            requireOwner
                && lease.CreatedBy != actorUserId
                && !(allowApprover
                    && lease.Status == LeaseStatus.Draft
                    && await approverPolicy.CanApproveLeaseAsync()),
            allowApprover
                ? "Bu başvuruyu yalnız başvuru sahibi veya onaylayıcı düzenleyebilir."
                : "Bu başvuruyu yalnız başvuru sahibi düzenleyebilir.",
            "Lease.NotApplicationOwner");
        return lease;
    }

    private async Task<string> ResolveActorAsync()
    {
        var actorUserId = currentUserContext.UserId;
        Guard.Forbidden(
            string.IsNullOrWhiteSpace(actorUserId),
            "Geçersiz işlem kullanıcısı.",
            "Lease.InvalidActor");
        Guard.NotFound(
            (await applicationUserRepository.GetByIdsAsync([actorUserId!])).FirstOrDefault(),
            "İşlem kullanıcısı bulunamadı.",
            "Lease.ActorNotFound");
        return actorUserId!;
    }

    private async Task<string> GenerateLeaseNoAsync()
    {
        var existingLeaseNos = await leaseRepository.GetExistingLeaseNosAsync();
        var usedLeaseNos = existingLeaseNos.ToHashSet();

        if (LeaseNumberPolicy.TryGenerateNextLeaseNo(usedLeaseNos, out var leaseNo))
            return leaseNo;

        throw new BusinessException(
            "Sözleşme No üretilemedi.",
            ErrorType.Failure,
            "Lease.NumberGenerationFailed");
    }

    private Task AddReviewAsync(
        Lease lease,
        LeaseReviewActionType actionType,
        LeaseStatus? fromStatus,
        LeaseStatus? toStatus,
        string actorUserId,
        string? explanation = null)
        => rules.AddReviewAsync(lease, actionType, fromStatus, toStatus, actorUserId, explanation);

    private async Task PopulateMonthlyAmountsAsync(IEnumerable<LeaseListItemDto> items)
    {
        var itemList = items.ToList();
        var asOf = clock.Now;
        foreach (var item in itemList) item.AsOf = asOf;
        var leases = itemList.Select(item => new LeaseAmountContextDto(
            item.Id,
            item.TenantId,
            item.IsRentFree,
            item.StartDate,
            IsInLeaseGroup: false,
            new LeaseAmountPrimaryAreaDto(0, item.SpaceId, item.SpaceArea, item.RentedArea))).ToList();

        var amounts = await statisticsService.GetMonthlyAmountsAsync(new GetLeaseMonthlyAmountsInput(leases));
        foreach (var item in itemList)
        {
            if (amounts.TryGetValue(item.Id, out var amount)) item.MonthlyAmount = amount;
        }
    }
}
