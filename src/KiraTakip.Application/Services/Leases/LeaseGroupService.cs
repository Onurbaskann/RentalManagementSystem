using KiraTakip.Authorization;
using KiraTakip.Data;
using KiraTakip.Models;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Services.Interfaces;
using KiraTakip.Domain.Leases;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Documents;
using KiraTakip.Repositories.Interfaces.Identity;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Reporting;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Domain.Pricing;
using static KiraTakip.Services.Leases.LeaseApplicationRules;

namespace KiraTakip.Services.Leases;

public class LeaseGroupService(
    ILeaseGroupRepository groupRepository,
    ILeaseRepository leaseRepository,
    ILeaseRateRepository leaseRateRepository,
    IDocumentRepository documentRepository,
    IApplicationUserRepository applicationUserRepository,
    IChargeGenerationService chargeGenerationService,
    ILeaseApplicationRules rules,
    IStatisticsService statisticsService,
    IDepositRefundStatusService depositRefundStatusService,
    ICurrentUserContext currentUserContext,
    IPermissionScopeReader scopeReader,
    IUnitOfWork uow,
    IBusinessClock clock,
    ILeaseApproverPolicy approverPolicy,
    ICurrentUserPermissions currentUserPermissions) : ILeaseGroupService, ITransactionalService
{
    public async Task<LeaseGroup> CreateGroupAsync(CreateLeaseGroupInput input)
    {
        var actorUserId = await ResolveActorAsync();
        var space = await ValidateGroupAsync(
            input.SpaceId,
            input.StartDate,
            input.EndDate,
            input.DueDateRuleType,
            input.DueDay,
            input.IsRentFree,
            input.Members,
            existingLeaseIds: new HashSet<int>());
        var plan = await rules.PlaceAsync(new LeasePlacementRequest(
            [space],
            input.Members.Select(member => member.TenantId).ToList(),
            input.StartDate,
            input.EndDate,
            input.ShownPreAllocationIds,
            input.ConfirmPreAllocationRemoval,
            IsGroupFlow: true));

        return await CreateValidatedGroupAsync(plan.Spaces[0], input, actorUserId, previousGroupId: null, plan);
    }

    private async Task<LeaseGroup> CreateValidatedGroupAsync(
        LeaseSpaceContextDto space,
        CreateLeaseGroupInput input,
        string actorUserId,
        int? previousGroupId,
        LeasePlacementPlan plan)
    {
        var group = new LeaseGroup { SpaceId = input.SpaceId, PreviousGroupId = previousGroupId };
        await groupRepository.AddAsync(group);
        await uow.SaveChangesAsync();

        var usedLeaseNos = (await leaseRepository.GetExistingLeaseNosAsync()).ToHashSet();
        var targets = new List<LeasePlanTarget>();
        foreach (var member in input.Members)
        {
            var created = await AddMemberAsync(
                group,
                space,
                member,
                input.StartDate,
                input.EndDate,
                input.DueDateRuleType,
                input.DueDay,
                input.Description,
                input.IsRentFree,
                actorUserId,
                usedLeaseNos);
            targets.Add(new LeasePlanTarget(created.TenantId, created.Id, created.LeaseNo));
        }
        await uow.SaveChangesAsync();
        await rules.ApplyPreAllocationPlanAsync(plan, targets, actorUserId);
        return group;
    }

    public async Task UpdateGroupAsync(UpdateLeaseGroupInput input)
    {
        var actorUserId = await ResolveActorAsync();
        var group = await GetGroupForMutationAsync(
            input.GroupId,
            actorUserId,
            input.ExpectedRowVersion,
            status => status is LeaseStatus.Draft or LeaseStatus.RevisionRequested,
            requireOwner: true,
            allowApprover: true);
        var existingIds = group.Leases.Select(lease => lease.Id).ToHashSet();
        var space = await ValidateGroupAsync(
            group.SpaceId,
            input.StartDate,
            input.EndDate,
            input.DueDateRuleType,
            input.DueDay,
            input.IsRentFree,
            input.Members,
            existingIds);
        var plan = await rules.PlaceAsync(new LeasePlacementRequest(
            [space],
            input.Members.Select(member => member.TenantId).ToList(),
            input.StartDate,
            input.EndDate,
            input.ShownPreAllocationIds,
            input.ConfirmPreAllocationRemoval,
            ExcludeLeaseGroupId: group.Id,
            IsGroupFlow: true));
        await EnsureMembersUnchangedAsync(group);
        space = plan.Spaces[0];
        var targets = new List<LeasePlanTarget>();

        var keptIds = input.Members
            .Where(member => member.LeaseId.HasValue)
            .Select(member => member.LeaseId!.Value)
            .ToHashSet();
        foreach (var removed in group.Leases.Where(lease => !keptIds.Contains(lease.Id)).ToList())
        {
            await rules.AddReviewAsync(
                removed,
                LeaseReviewActionType.Deleted,
                removed.Status,
                null,
                actorUserId,
                "Grup düzenlemesiyle gruptan çıkarıldı.");
            await SoftDeleteLeaseAsync(removed);
        }

        var usedLeaseNos = (await leaseRepository.GetExistingLeaseNosAsync()).ToHashSet();
        foreach (var member in input.Members)
        {
            if (member.LeaseId is not { } leaseId)
            {
                var created = await AddMemberAsync(
                    group,
                    space,
                    member,
                    input.StartDate,
                    input.EndDate,
                    input.DueDateRuleType,
                    input.DueDay,
                    input.Description,
                    input.IsRentFree,
                    actorUserId,
                    usedLeaseNos);
                targets.Add(new LeasePlanTarget(created.TenantId, created.Id, created.LeaseNo));
                continue;
            }

            var lease = group.Leases.Single(item => item.Id == leaseId);
            lease.TenantId = member.TenantId;
            lease.StartDate = input.StartDate;
            lease.EndDate = input.EndDate;
            lease.DueDateRuleType = input.DueDateRuleType;
            lease.DueDay = input.DueDay;
            lease.Description = input.Description;
            lease.IsRentFree = input.IsRentFree;
            await leaseRepository.ReplaceLeaseAreasAsync(lease.Id, [(space, member.Area)]);
            await leaseRateRepository.ReplaceAsync(
                lease.Id,
                lease.TenantId,
                lease.StartDate,
                BuildRateOverrides(lease.Id, member.RateOverrides));
            await rules.AddReviewAsync(
                lease,
                LeaseReviewActionType.DraftUpdated,
                lease.Status,
                lease.Status,
                actorUserId);
            targets.Add(new LeasePlanTarget(lease.TenantId, lease.Id, lease.LeaseNo));
        }
        await uow.SaveChangesAsync();
        await rules.ApplyPreAllocationPlanAsync(plan, targets, actorUserId);
    }

    public async Task ResubmitGroupAsync(ResubmitLeaseGroupInput input)
    {
        var actorUserId = await ResolveActorAsync();
        var group = await GetGroupForMutationAsync(
            input.GroupId,
            actorUserId,
            input.ExpectedRowVersion,
            status => status is LeaseStatus.Draft or LeaseStatus.RevisionRequested,
            requireOwner: true);
        var revisions = group.Leases
            .Where(lease => lease.Status == LeaseStatus.RevisionRequested)
            .ToList();
        Guard.Conflict(
            revisions.Count == 0,
            "İşlem başvurunun mevcut durumunda yapılamaz.",
            "Lease.InvalidDraftStatus");
        var groupSpace = Guard.NotFound(
            await leaseRepository.GetSpaceContextAsync(group.SpaceId),
            "Seçilen alan bulunamadı.",
            "Lease.SpaceNotFound");
        var reference = group.Leases.OrderBy(lease => lease.Id).First();
        var plan = await rules.PlaceAsync(new LeasePlacementRequest(
            [groupSpace],
            group.Leases.Select(lease => lease.TenantId).ToList(),
            reference.StartDate,
            reference.EndDate,
            input.ShownPreAllocationIds,
            input.ConfirmPreAllocationRemoval,
            ExcludeLeaseGroupId: group.Id,
            IsGroupFlow: true));
        await EnsureMembersUnchangedAsync(group);
        var explanation = NormalizeOptionalExplanation(input.Explanation);
        foreach (var lease in revisions)
        {
            lease.Status = LeaseStatus.Draft;
            await rules.AddReviewAsync(
                lease,
                LeaseReviewActionType.Resubmitted,
                LeaseStatus.RevisionRequested,
                LeaseStatus.Draft,
                actorUserId,
                explanation);
        }
        await uow.SaveChangesAsync();
        await rules.ApplyPreAllocationPlanAsync(
            plan,
            group.Leases.Select(lease => new LeasePlanTarget(lease.TenantId, lease.Id, lease.LeaseNo)).ToList(),
            actorUserId);
    }

    public async Task DeleteGroupDraftAsync(DeleteLeaseGroupDraftInput input)
    {
        var actorUserId = await ResolveActorAsync();
        await LockGroupRootsAsync(input.GroupId);
        var group = await GetGroupForMutationAsync(
            input.GroupId,
            actorUserId,
            input.ExpectedRowVersion,
            LeaseApplicationLifecycle.CanDeleteApplication,
            requireOwner: false);
        await EnsureGroupUnchangedAsync(group);
        foreach (var lease in group.Leases)
            Guard.Conflict(
                await leaseRepository.HasChargesAsync(lease.Id),
                "Tahakkuk bulunan başvuru silinemez.",
                "Lease.DraftHasCharges");
        var explanation = NormalizeRequiredExplanation(input.Explanation);
        foreach (var lease in group.Leases.ToList())
        {
            await rules.AddReviewAsync(
                lease,
                LeaseReviewActionType.Deleted,
                lease.Status,
                null,
                actorUserId,
                explanation);
            await SoftDeleteLeaseAsync(lease);
        }
        group.IsDeleted = true;
        group.IsActive = false;
        await uow.SaveChangesAsync();
    }

    public async Task ApproveGroupAsync(ApproveLeaseGroupInput input)
    {
        var actorUserId = await ResolveActorAsync();
        await LockGroupRootsAsync(input.GroupId);
        var group = await GetGroupForMutationAsync(
            input.GroupId,
            actorUserId,
            input.ExpectedRowVersion,
            status => status is LeaseStatus.Draft or LeaseStatus.RevisionRequested,
            requireOwner: false);
        await EnsureGroupUnchangedAsync(group);
        Guard.Conflict(
            group.Leases.Any(lease => lease.Status == LeaseStatus.RevisionRequested),
            "Revizyon istenen sözleşme bulunan grup onaylanamaz.",
            "Lease.GroupRevisionRequested");
        await EnsurePreviousGroupSettledAsync(group);

        foreach (var lease in group.Leases)
        {
            await rules.ActivateAsync(
                lease,
                actorUserId,
                input.Explanation,
                input.RateDecisions?.GetValueOrDefault(lease.Id));
        }
        await uow.SaveChangesAsync();
        foreach (var lease in group.Leases)
            await chargeGenerationService.GenerateForLeaseAsync(
                new GenerateLeaseChargesInput(lease.Id));
    }

    public async Task<LeaseGroupExtensionPreviewDto> GetGroupExtensionPreviewAsync(GetLeaseGroupExtensionPreviewInput input)
    {
        var group = Guard.NotFound(
            await groupRepository.GetForMutationAsync(input.GroupId, scopeReader.SpaceScope),
            "Sözleşme grubu bulunamadı veya yetki kapsamınızın dışında.",
            "LeaseGroup.NotFound");
        EnsureGroupLeasesCan(
            group,
            LeaseLifecycle.CanExtend,
            "Yalnız aktif veya süresi dolmuş sözleşmelerden oluşan grup uzatılabilir.");
        var previews = new List<LeaseExtensionPreviewDto>();
        foreach (var lease in await LoadLeasesWithActivityLogAsync(group))
        {
            await rules.EnsureExtensionAllowedAsync(
                lease, input.NewEndDate, false, 0, excludeLeaseGroupId: group.Id);
            previews.Add(await rules.GetExtensionPreviewAsync(lease, input.NewEndDate));
        }

        return new LeaseGroupExtensionPreviewDto(group.Id, previews);
    }

    public async Task<LeaseGroupApprovalPreviewDto> GetApprovalPreviewAsync(GetLeaseGroupApprovalPreviewInput input)
    {
        var group = Guard.NotFound(
            await groupRepository.GetForMutationAsync(input.GroupId, scopeReader.SpaceScope),
            "Sözleşme grubu bulunamadı veya yetki kapsamınızın dışında.",
            "LeaseGroup.NotFound");
        Guard.Conflict(
            group.Leases.Count == 0
                || group.Leases.Any(lease => lease.Status is not (LeaseStatus.Draft or LeaseStatus.RevisionRequested)),
            "İşlem grubun mevcut durumunda yapılamaz.",
            "Lease.InvalidDraftStatus");
        var previews = new List<LeaseApprovalPreviewDto>();
        foreach (var lease in group.Leases.OrderBy(item => item.Id))
            previews.Add(await rules.GetApprovalPreviewAsync(lease));
        return new LeaseGroupApprovalPreviewDto(group.Id, previews);
    }

    public async Task ExtendGroupAsync(ExtendLeaseGroupInput input)
    {
        LeaseInputGuards.EnsureInflationRate(input.InflationRate);
        LeaseInputGuards.EnsureActivityDescription(input.Description);
        var actorUserId = await ResolveActorAsync();
        await LockGroupRootsAsync(input.GroupId);
        var group = await GetGroupForMutationAsync(
            input.GroupId, actorUserId, input.ExpectedRowVersion, _ => true, requireOwner: false);
        await EnsureGroupUnchangedAsync(group);
        EnsureGroupLeasesCan(
            group,
            LeaseLifecycle.CanExtend,
            "Yalnız aktif veya süresi dolmuş sözleşmelerden oluşan grup uzatılabilir.");
        Guard.InvalidField(
            input.Members.GroupBy(member => member.LeaseId).Any(g => g.Count() > 1),
            "Members",
            "Aynı sözleşme birden fazla kez gönderildi.",
            "LeaseGroup.MemberNotFound");
        var rateInputs = input.Members.ToDictionary(member => member.LeaseId, member => member.RateOverrides);
        Guard.InvalidField(
            rateInputs.Keys.Any(id => group.Leases.All(lease => lease.Id != id)),
            "Members",
            "Grup satırlarından biri bu gruba ait değil.",
            "LeaseGroup.MemberNotFound");
        var decisionInputs = input.RateDecisions
            ?? new Dictionary<int, IReadOnlyList<LeaseRateFreezeDecision>>();
        Guard.InvalidField(
            decisionInputs.Keys.Any(id => group.Leases.All(lease => lease.Id != id)),
            "RateDecisions",
            "Tarife kararlarından biri bu gruba ait değil.",
            "LeaseGroup.MemberNotFound");
        IReadOnlyCollection<LeaseRateOverrideInput> RatesOf(Lease lease)
            => rateInputs.TryGetValue(lease.Id, out var rates) ? rates : [];
        IReadOnlyList<LeaseRateFreezeDecision> DecisionsOf(Lease lease)
            => BuildExtensionDecisions(
                lease,
                decisionInputs.TryGetValue(lease.Id, out var decisions) ? decisions : null,
                RatesOf(lease));

        var canOverrideRate = await currentUserPermissions.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate);
        var leases = await LoadLeasesWithActivityLogAsync(group);
        foreach (var lease in leases)
            await rules.EnsureExtensionAllowedAsync(
                lease,
                input.NewEndDate,
                input.IsVatApplied,
                input.VatRate,
                excludeLeaseGroupId: group.Id);

        foreach (var lease in leases)
        {
            var oldAmount = await statisticsService.GetMonthlyAmountAsync(
                new GetLeaseMonthlyAmountAtMonthInput(LeaseAmountContextMapper.FromLease(lease), lease.EndDate.Date));
            var written = await rules.ApplyExtensionRatesAsync(
                lease, input.NewEndDate, canOverrideRate, DecisionsOf(lease));
            if (written.Count > 0) await uow.SaveChangesAsync();
            var newAmount = await statisticsService.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountAtMonthInput(
                LeaseAmountContextMapper.FromLease(lease),
                LeaseRateSelectionPolicy.EffectiveMonthForExtension(
                    lease.EndDate.Date.AddDays(1), (int)lease.BillingPeriod, lease.StartDate)));

            var oldEndDate = lease.EndDate;
            lease.EndDate = input.NewEndDate;
            lease.Status = LeaseStatus.Active;
            lease.IsKdvApplied = input.IsVatApplied;
            lease.ActivityLog.Add(new LeaseActivityLog
            {
                LeaseId = lease.Id,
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
                KdvAmount = input.IsVatApplied
                    ? RentIncreasePolicy.CalculateVatAmount(newAmount, input.VatRate) : null,
                KdvIncludedAmount = input.IsVatApplied
                    ? RentIncreasePolicy.CalculateVatIncludedAmount(newAmount, input.VatRate) : null
            });
        }
        await uow.SaveChangesAsync();
        foreach (var lease in leases)
            await chargeGenerationService.GenerateForLeaseAsync(
                new GenerateLeaseChargesInput(lease.Id));
    }

    public async Task<IReadOnlyList<RetainedChargeDto>> TerminateGroupAsync(TerminateLeaseGroupInput input)
    {
        LeaseInputGuards.EnsureTerminationReason(
            input.TerminationReason, LeaseErrorCodes.GroupTerminationReasonRequired);
        LeaseInputGuards.EnsureActivityDescription(input.Description);
        var actorUserId = await ResolveActorAsync();
        await LockGroupRootsAsync(input.GroupId);
        var group = await GetGroupForMutationAsync(
            input.GroupId, actorUserId, input.ExpectedRowVersion, _ => true, requireOwner: false);
        await EnsureGroupUnchangedAsync(group);
        EnsureGroupLeasesCan(
            group,
            LeaseLifecycle.CanTerminate,
            "Yalnız aktif sözleşmelerden oluşan grup feshedilebilir.");
        var leases = await LoadLeasesWithActivityLogAsync(group);
        EnsureTerminationDateInRange(leases, input.TerminationDate);
        TerminateLeases(leases, input.TerminationDate, input.TerminationReason, input.Description);
        await uow.SaveChangesAsync();
        var retained = new List<RetainedChargeDto>();
        foreach (var lease in leases)
            retained.AddRange(await chargeGenerationService.CancelFutureChargesAsync(
                new CancelFutureLeaseChargesInput(lease.Id, input.TerminationDate)));
        return retained;
    }

    public async Task<RestructureLeaseGroupResult> RestructureGroupAsync(RestructureLeaseGroupInput input)
    {
        LeaseInputGuards.EnsureTerminationReason(
            input.TerminationReason, LeaseErrorCodes.GroupTerminationReasonRequired);
        LeaseInputGuards.EnsureActivityDescription(
            input.TerminationDescription, nameof(input.TerminationDescription));
        var actorUserId = await ResolveActorAsync();
        var oldGroup = await GetGroupForMutationAsync(
            input.GroupId, actorUserId, input.ExpectedRowVersion, _ => true, requireOwner: false);
        EnsureGroupLeasesCan(
            oldGroup,
            LeaseLifecycle.CanTerminate,
            "Yalnız aktif sözleşmelerden oluşan grup yeniden yapılandırılabilir.");
        Guard.InvalidField(
            input.StartDate.Date <= input.TerminationDate.Date,
            "StartDate",
            "Yeni başlangıç tarihi fesih tarihinden sonra olmalıdır.",
            "LeaseGroup.RestructureStartNotAfterTermination");

        var createInput = new CreateLeaseGroupInput(
            oldGroup.SpaceId,
            input.StartDate,
            input.EndDate,
            input.DueDateRuleType,
            input.DueDay,
            input.Description,
            input.IsRentFree,
            input.Members,
            input.ShownPreAllocationIds,
            input.ConfirmPreAllocationRemoval);
        var space = await ValidateGroupAsync(
            createInput.SpaceId,
            createInput.StartDate,
            createInput.EndDate,
            createInput.DueDateRuleType,
            createInput.DueDay,
            createInput.IsRentFree,
            createInput.Members,
            existingLeaseIds: new HashSet<int>());
        var plan = await rules.PlaceAsync(new LeasePlacementRequest(
            [space],
            createInput.Members.Select(member => member.TenantId).ToList(),
            createInput.StartDate,
            createInput.EndDate,
            createInput.ShownPreAllocationIds,
            createInput.ConfirmPreAllocationRemoval,
            ExcludeLeaseGroupId: oldGroup.Id,
            IsGroupFlow: true));
        await EnsureMembersUnchangedAsync(oldGroup);
        space = plan.Spaces[0];

        var leases = await LoadLeasesWithActivityLogAsync(oldGroup);
        EnsureTerminationDateInRange(leases, input.TerminationDate);
        TerminateLeases(
            leases, input.TerminationDate, input.TerminationReason, input.TerminationDescription);
        await uow.SaveChangesAsync();
        var newGroup = await CreateValidatedGroupAsync(space, createInput, actorUserId, oldGroup.Id, plan);
        var retained = new List<RetainedChargeDto>();
        foreach (var lease in leases)
            retained.AddRange(await chargeGenerationService.CancelFutureChargesAsync(
                new CancelFutureLeaseChargesInput(lease.Id, input.TerminationDate)));
        return new RestructureLeaseGroupResult(newGroup, retained);
    }

    private static void EnsureGroupLeasesCan(
        LeaseGroup group, Func<LeaseStatus, bool> canProceed, string message)
        => Guard.Conflict(
            group.Leases.Any(lease => !canProceed(lease.Status)),
            message,
            "Lease.NotActive");

    private async Task<List<Lease>> LoadLeasesWithActivityLogAsync(LeaseGroup group)
    {
        var leases = new List<Lease>();
        foreach (var lease in group.Leases.OrderBy(item => item.Id))
            leases.Add(Guard.NotFound(
                await leaseRepository.GetWithActivityLogAsync(lease.Id),
                $"Sözleşme {lease.Id} bulunamadı.",
                "Lease.NotFound"));
        return leases;
    }

    private const string GroupConflictMessage = "Grup başka bir kullanıcı tarafından güncellenmiş. Sayfayı yenileyin.";

    private async Task EnsureGroupUnchangedAsync(LeaseGroup group)
    {
        var current = await leaseRepository.GetGroupRowVersionAsync(group.Id);
        Guard.Conflict(
            current == null || !current.SequenceEqual(group.RowVersion),
            GroupConflictMessage,
            LeaseErrorCodes.GroupConcurrencyConflict);
        // Yalnız tarife/alan değişse de grup satırı güncellensin; RowVersion eşzamanlı işlemi yakalar.
        group.UpdatedAt = clock.Now;
    }

    private async Task EnsureMembersUnchangedAsync(LeaseGroup group)
    {
        await EnsureGroupUnchangedAsync(group);
        var locked = group.Leases
            .Where(lease => !lease.IsDeleted)
            .Select(lease => (lease.Id, lease.TenantId, lease.Status))
            .ToHashSet();
        var current = await leaseRepository.GetGroupMembersAsync(group.Id);
        Guard.Conflict(
            !locked.SetEquals(current),
            "Grup üyeleri başka bir işlemle değişti. Sayfayı yenileyin.",
            "Lease.ConcurrencyConflict");
    }

    private async Task LockGroupRootsAsync(int groupId)
        => await rules.AcquireRootLocksAsync(
            await leaseRepository.GetSpacePathsByGroupAsync(groupId, scopeReader.SpaceScope));

    private static void EnsureTerminationDateInRange(IEnumerable<Lease> leases, DateTime terminationDate)
        => Guard.InvalidField(
            leases.Any(lease => terminationDate.Date < lease.StartDate.Date
                || terminationDate.Date > lease.EndDate.Date),
            nameof(terminationDate),
            "Fesih tarihi sözleşme başlangıç ve bitiş tarihleri arasında olmalıdır.",
            LeaseErrorCodes.TerminationDateOutOfRange);

    private void TerminateLeases(
        IEnumerable<Lease> leases, DateTime terminationDate, string reason, string? description)
    {
        foreach (var lease in leases)
        {
            lease.Status = LeaseStatus.Terminated;
            lease.TerminationDate = terminationDate;
            lease.TerminationReason = reason;
            lease.ActivityLog.Add(new LeaseActivityLog
            {
                LeaseId = lease.Id,
                ActivityType = LeaseActivityType.Termination,
                TransactionDate = clock.Now,
                Description = description ?? reason
            });
        }
    }

    private async Task EnsurePreviousGroupSettledAsync(LeaseGroup group)
    {
        if (group.PreviousGroupId is not { } previousGroupId) return;
        var previousLeaseIds = await groupRepository.GetLeaseIdsAsync(previousGroupId);
        foreach (var leaseId in previousLeaseIds)
            Guard.Conflict(
                await leaseRepository.HasUnsettledChargesAsync(leaseId),
                "Önceki gruptaki sözleşmelerin tüm tahakkukları ödenmeden yeni grup onaylanamaz.",
                "LeaseGroup.PreviousGroupUnsettled");
        foreach (var leaseId in previousLeaseIds)
            Guard.Conflict(
                !await depositRefundStatusService.IsRefundedAsync(new GetLeaseDepositRefundStatusInput(leaseId)),
                "Önceki gruptaki sözleşmelerin depozitosu iade edilmeden yeni grup onaylanamaz.",
                "LeaseGroup.PreviousDepositNotRefunded");
    }

    public Task<LeaseGroupDetailDto?> GetDetailAsync(GetLeaseGroupInput input)
        => groupRepository.GetDetailAsync(input.GroupId, scopeReader.SpaceScope);

    public Task<LeaseGroupLinkDto?> GetLinkByLeaseIdAsync(GetLeaseGroupLinkByLeaseIdInput input)
        => groupRepository.GetLinkByLeaseIdAsync(input.LeaseId);

    private async Task<LeaseSpaceContextDto> ValidateGroupAsync(
        int spaceId,
        DateTime startDate,
        DateTime endDate,
        DueDateRuleType dueDateRuleType,
        int dueDay,
        bool isRentFree,
        IReadOnlyCollection<LeaseGroupMemberInput> members,
        IReadOnlySet<int> existingLeaseIds)
    {
        LeaseInputGuards.EnsureDueDateRuleType(dueDateRuleType);
        var space = Guard.NotFound(
            await leaseRepository.GetSpaceContextAsync(spaceId),
            "Seçilen alan bulunamadı.",
            "Lease.SpaceNotFound");
        Guard.Forbidden(
            !scopeReader.IsSpaceInScope(space.Path),
            "Bu sözleşme yetki kapsamınızın dışındadır.",
            "Lease.OutOfScope");
        Guard.InvalidField(!LeaseInputRules.IsStartDateProvided(startDate), nameof(CreateLeaseGroupInput.StartDate),
            "Başlangıç tarihi zorunludur.", "Lease.StartDateRequired");
        Guard.InvalidField(
            !space.IsActive || space.Usage != SpaceUsage.Rentable,
            nameof(spaceId),
            "Seçilen alan aktif ve kiralanabilir değildir.",
            "Lease.SpaceNotRentable");

        Guard.InvalidField(
            members.Any(member => member.Area <= 0),
            "Members",
            "Her kiracının m² değeri sıfırdan büyük olmalıdır.",
            "LeaseGroup.InvalidArea");
        var memberLeaseIds = members
            .Where(member => member.LeaseId.HasValue)
            .Select(member => member.LeaseId!.Value)
            .ToList();
        Guard.InvalidField(
            memberLeaseIds.Distinct().Count() != memberLeaseIds.Count
                || memberLeaseIds.Any(id => !existingLeaseIds.Contains(id)),
            "Members",
            "Grup satırlarından biri bu gruba ait değil.",
            "LeaseGroup.MemberNotFound");
        var violations = LeaseGroupPolicy.GetViolations(
            space.Area,
            members.Select(member => new LeaseGroupShare(
                member.TenantId, member.Area, startDate, endDate)).ToList());
        Guard.InvalidField(
            violations.Contains(LeaseGroupViolation.TooFewLeases),
            "Members",
            "Paylaşımlı grupta en az 2 sözleşme olmalıdır.",
            "LeaseGroup.TooFewLeases");
        Guard.InvalidField(
            violations.Contains(LeaseGroupViolation.DuplicateTenant),
            "Members",
            "Bir kiracı grupta yalnız bir pay alabilir.",
            "LeaseGroup.DuplicateTenant");
        Guard.InvalidField(
            violations.Contains(LeaseGroupViolation.AreaSumMismatch),
            "Members",
            "Payların m² toplamı alan yüzölçümüne eşit olmalıdır.",
            "LeaseGroup.AreaSumMismatch");

        foreach (var member in members)
        {
            await rules.ValidateApplicationDataAsync(
                [spaceId],
                member.TenantId,
                startDate,
                endDate,
                dueDay,
                member.RateOverrides,
                isRentFree,
                member.Area,
                isGroupFlow: true);
        }
        return space;
    }

    private async Task<Lease> AddMemberAsync(
        LeaseGroup group,
        LeaseSpaceContextDto space,
        LeaseGroupMemberInput member,
        DateTime startDate,
        DateTime endDate,
        DueDateRuleType dueDateRuleType,
        int dueDay,
        string? description,
        bool isRentFree,
        string actorUserId,
        HashSet<string> usedLeaseNos)
    {
        if (!LeaseNumberPolicy.TryGenerateNextLeaseNo(usedLeaseNos, out var leaseNo))
            throw new BusinessException(
                "Sözleşme No üretilemedi.",
                ErrorType.Failure,
                "Lease.NumberGenerationFailed");
        usedLeaseNos.Add(leaseNo);

        var lease = new Lease
        {
            LeaseNo = leaseNo,
            LeaseGroupId = group.Id,
            TenantId = member.TenantId,
            StartDate = startDate,
            EndDate = endDate,
            Description = description,
            Status = LeaseStatus.Draft,
            DueDateRuleType = dueDateRuleType,
            DueDay = dueDay,
            IsRentFree = isRentFree,
            BillingPeriod = BillingPeriod.Monthly,
            CreatedBy = actorUserId
        };
        await leaseRepository.AddAsync(lease);
        await uow.SaveChangesAsync();

        await leaseRepository.ReplaceLeaseAreasAsync(lease.Id, [(space, member.Area)]);
        await leaseRateRepository.ReplaceAsync(
            lease.Id,
            lease.TenantId,
            lease.StartDate,
            BuildRateOverrides(lease.Id, member.RateOverrides));
        await rules.AddReviewAsync(
            lease,
            LeaseReviewActionType.DraftCreated,
            null,
            LeaseStatus.Draft,
            actorUserId);
        await uow.SaveChangesAsync();
        return lease;
    }

    private async Task SoftDeleteLeaseAsync(Lease lease)
    {
        await leaseRateRepository.SoftDeleteByLeaseIdAsync(lease.Id);
        await documentRepository.SoftDeleteByOwnerAsync(DocumentOwnerType.Lease, lease.Id);
        lease.IsDeleted = true;
        lease.IsActive = false;
    }

    private async Task<LeaseGroup> GetGroupForMutationAsync(
        int groupId,
        string actorUserId,
        byte[] expectedRowVersion,
        Func<LeaseStatus, bool> canProceed,
        bool requireOwner,
        bool allowApprover = false)
    {
        var group = Guard.NotFound(
            await groupRepository.GetForMutationAsync(groupId, scopeReader.SpaceScope),
            "Sözleşme grubu bulunamadı veya yetki kapsamınızın dışında.",
            "LeaseGroup.NotFound");
        Guard.Conflict(
            expectedRowVersion.Length == 0
                || !group.RowVersion.SequenceEqual(expectedRowVersion),
            GroupConflictMessage,
            LeaseErrorCodes.GroupConcurrencyConflict);
        Guard.Conflict(
            group.Leases.Count == 0 || group.Leases.Any(lease => !canProceed(lease.Status)),
            "İşlem grubun mevcut durumunda yapılamaz.",
            "Lease.InvalidDraftStatus");
        Guard.Forbidden(
            requireOwner
                && group.CreatedBy != actorUserId
                && !(allowApprover
                    && group.Leases.All(lease => lease.Status == LeaseStatus.Draft)
                    && await approverPolicy.CanApproveGroupAsync()),
            allowApprover
                ? "Bu grubu yalnız oluşturan kişi veya onaylayıcı düzenleyebilir."
                : "Bu grubu yalnız oluşturan kişi düzenleyebilir.",
            "Lease.NotApplicationOwner");
        return group;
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
}
