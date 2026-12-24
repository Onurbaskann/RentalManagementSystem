using KiraTakip.Web.Helpers;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Authorization;
using KiraTakip.Domain.Pricing;
using KiraTakip.Domain.Leases;
using KiraTakip.Web.Extensions;
using KiraTakip.Web.Feedback;
using KiraTakip.Web.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Charge;
using KiraTakip.Models.Dtos.ChargeReminder;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.RateHierarchy;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Web.Validators;
using KiraTakip.Services.Leases;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Reporting;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Web.Controllers;

[Authorize]
public partial class LeaseController(
    ILeaseService leaseService,
    ILeaseTufeIncreaseService tufeIncreaseService,
    ILeaseGroupService leaseGroupService,
    ITenantService tenantService,
    IStatisticsService statisticsService,
    IChargeService chargeService,
    IRateHierarchyService rateHierarchyService,
    IChargeReminderService chargeReminderService,
    IDocumentService documentService,
    ICurrentUserContext currentUserContext,
    ICurrentUserPermissionService permissionService,
    IOperationalPolicyProvider operationalPolicyProvider,
    IBusinessClock clock) : Controller
{
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> Index(string? filter, [FromQuery] TableQuery query)
    {
        var leases = await leaseService.GetPagedAsync(
            new GetPagedLeasesInput(query, filter));

        ViewBag.DebtorCount = await chargeReminderService.GetDebtorCountAsync();
        ViewBag.TerminatedCount = await leaseService.GetTerminatedCountAsync(
            new GetTerminatedLeaseCountInput());
        ViewBag.Filter = filter ?? "tum";
        ViewBag.Query = query;

        return View(leases);
    }

    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> Details(int id)
    {
        var leaseDetails = await leaseService.GetDetailsAsync(new GetLeaseDetailsInput(id));
        if (leaseDetails.Status is LeaseStatus.Draft or LeaseStatus.RevisionRequested)
            return RedirectToAction(nameof(Draft), new { id });

        var previousLeases = await leaseService.GetSameAreaLeasesAsync(new GetSameAreaLeasesInput(id));
        var tenantLeases = await leaseService.GetByTenantAsync(new GetLeasesByTenantInput(leaseDetails.TenantId));
        var activeState = new GetLeaseActiveStateInput(leaseDetails.Status, leaseDetails.StartDate, leaseDetails.EndDate);
        var remainingDays = new GetLeaseRemainingDaysInput(leaseDetails.EndDate);
        var amountContext = new LeaseAmountContextDto(
            leaseDetails.Id,
            leaseDetails.TenantId,
            leaseDetails.IsRentFree,
            leaseDetails.StartDate,
            IsInLeaseGroup: false,
            new LeaseAmountPrimaryAreaDto(
                0, leaseDetails.SpaceId, leaseDetails.SpaceArea, leaseDetails.RentedArea ?? leaseDetails.SpaceArea));

        var viewModel = new LeaseDetailsViewModel
        {
            Lease = leaseDetails,
            GroupId = (await leaseGroupService.GetLinkByLeaseIdAsync(new GetLeaseGroupLinkByLeaseIdInput(id)))?.GroupId,
            RemainingDays = statisticsService.GetRemainingDays(remainingDays),
            MonthlyAmount = await statisticsService.GetMonthlyAmountAsync(new GetLeaseMonthlyAmountInput(amountContext)),
            AnnualAmount = await statisticsService.GetAnnualAmountAsync(new GetLeaseAnnualAmountInput(amountContext)),
            IsActive = statisticsService.IsActive(activeState),
            DurationPercentage = statisticsService.GetDurationPercentage(
                new GetLeaseDurationPercentageInput(leaseDetails.StartDate, leaseDetails.EndDate)),
            SpaceStatus = LeaseOccupancyPolicy.DetermineStatus(
                statisticsService.IsActive(activeState),
                statisticsService.GetRemainingDays(remainingDays),
                operationalPolicyProvider.Current.LeaseExpiringSoonStatusDays),
            PreviousLeases = previousLeases,
            TenantOtherLeases = tenantLeases
                .Where(item => item.Id != id
                    && item.SpaceId != leaseDetails.SpaceId)
                .ToList(),
            EffectiveVatRate = leaseDetails.LeaseRateOverrides
                .FirstOrDefault(rate => rate.ChargeTypeBehavior == ChargeTypeBehavior.MonthlyFixed)?.VatRate ?? 20m
        };

        var hasRegeneratePermission = await permissionService.HasPermissionAsync(PermissionCatalog.Charge.Regenerate);
        var hasPaymentModule = await permissionService.HasPermissionAsync(PermissionCatalog.Payment.Module);
        if (hasPaymentModule || hasRegeneratePermission)
        {
            viewModel.HasPaymentAccess = hasPaymentModule;
            await chargeService.UpdateDelaysAsync();

            viewModel.Charges = await chargeService.GetListAsync(new GetChargesInput(LeaseId: id));
        }

        PopulateRegenerationDefaults(viewModel);

        var currentCharge = await chargeService.GetCurrentLeaseChargeAsync(
            new GetCurrentLeaseChargeInput(id, clock.Today));
        viewModel.CurrentLineItems = currentCharge.LineItems;
        viewModel.CurrentLineItemPeriod = currentCharge.Period;

        viewModel.ParentRate = (await rateHierarchyService.GetParentForAsync(new GetParentRateInput(
            RateHierarchyLayer.Lease,
            leaseDetails.SpaceId,
            leaseDetails.TenantCategoryId,
            leaseDetails.StartDate.Year))).ToViewModel();

        var deposits = await leaseService.GetDepositsAsync(new GetLeaseDepositsInput([id]));
        viewModel.DepositAmount = deposits.TryGetValue(id, out var deposit) ? deposit : null;
        viewModel.Documents = await documentService.GetListAsync(
            new GetDocumentsInput(DocumentOwnerType.Lease, id));
        viewModel.DocumentTypes = await documentService.GetTypesAsync(
            new GetDocumentTypesInput(DocumentOwnerType.Lease));

        viewModel.TufeIncrease = await tufeIncreaseService.GetPreviewAsync(new GetLeaseTufeIncreaseInput(id));

        var manualChargeSummary = await chargeService.GetManualLeaseChargeSummaryAsync(
            new GetManualLeaseChargeSummaryInput(id));
        if (manualChargeSummary.Count > 0)
        {
            ViewBag.ManualChargeCount = manualChargeSummary.Count;
            ViewBag.ManualChargeRemaining = manualChargeSummary.RemainingAmount;
        }

        return View(viewModel);
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> Create(int? spaceId, int? tenantId, string? tur)
    {
        var canCreate = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Create);
        var canCreateGroup = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.CreateGroup);
        if (!canCreate && !canCreateGroup) return Forbid();

        if (canCreateGroup && (!canCreate || tur == LeaseCreateRoutes.SharedType))
            return await CreateGroupFormAsync(spaceId, tenantId);

        var viewModel = new CreateLeaseViewModel
        {
            SpaceIds = spaceId.HasValue ? [spaceId.Value] : [],
            TenantId = tenantId ?? 0,
            SourceTenantId = tenantId,
            StartDate = clock.Today,
            EndDate = clock.Today.AddYears(1).AddDays(-1)
        };
        await PopulateCreateOptionsAsync(viewModel);

        if (tenantId.HasValue && viewModel.Tenants.All(tenant => tenant.Id != tenantId.Value))
            return NotFound();

        return View(viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.Create)]
    public async Task<IActionResult> Create(CreateLeaseViewModel viewModel)
    {
        await PopulateCreateOptionsAsync(viewModel);

        if (viewModel.SourceTenantId.HasValue)
        {
            if (viewModel.Tenants.All(tenant => tenant.Id != viewModel.SourceTenantId.Value))
                return NotFound();

            viewModel.TenantId = viewModel.SourceTenantId.Value;
            ModelState.Remove(nameof(viewModel.TenantId));
        }

        if (!ModelState.IsValid) return View(viewModel);

        int leaseId;
        try
        {
            leaseId = await leaseService.CreateDraftAsync(new CreateLeaseDraftInput(
                viewModel.SpaceIds,
                viewModel.TenantId,
                viewModel.StartDate,
                viewModel.EndDate,
                viewModel.PaymentGraceDays,
                viewModel.Description,
                BuildRateOverrideInputs(viewModel.LeaseLineItems, viewModel.IsRentFree),
                viewModel.IsRentFree,
                viewModel.ShownPreAllocationIds,
                viewModel.ConfirmPreAllocationRemoval,
                await ReadDraftDocumentsAsync(),
                ToBilledAreaInputs(viewModel.BilledAreas),
                viewModel.BillingPeriod,
                viewModel.IsTufeIncreaseEnabled,
                viewModel.PerformanceBondAmount));
        }
        catch (BusinessException exception) when (TryGetFormError(exception, out var field))
        {
            ModelState.AddModelError(field, exception.Message);
            await PopulateCreateOptionsAsync(viewModel);
            return View(viewModel);
        }

        return RedirectToAction(nameof(Draft), new { id = leaseId });
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public Task<IActionResult> Draft(int id) => BuildDraftViewAsync(id, null);

    /// <summary>posted doluysa (form hatası sonrası) kullanıcının girdiği düzenlenebilir alanlar yeniden gösterilir.</summary>
    private async Task<IActionResult> BuildDraftViewAsync(int id, LeaseDraftViewModel? posted)
    {
        var draft = await leaseService.GetDraftForEditAsync(new GetLeaseDraftInput(id));
        if (draft == null) return NotFound();

        var actorUserId = CurrentActorUserId();
        var isOwner = string.Equals(draft.OwnerUserId, actorUserId, StringComparison.Ordinal);
        var isDraftApprover = draft.Status == LeaseStatus.Draft
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Approve);
        var groupLink = await leaseGroupService.GetLinkByLeaseIdAsync(new GetLeaseGroupLinkByLeaseIdInput(id));
        var model = new LeaseDraftViewModel
        {
            GroupId = groupLink?.GroupId,
            GroupMemberCount = groupLink?.MemberCount ?? 0,
            LeaseId = draft.LeaseId,
            LeaseNo = draft.LeaseNo,
            SpaceIds = draft.Areas.Select(area => area.SpaceId).ToList(),
            BilledAreas = draft.Areas.Select(area => new LeaseBilledAreaFormItem { SpaceId = area.SpaceId, BilledArea = area.RentedArea }).ToList(),
            SavedBilledAreas = draft.Areas.Select(area => new LeaseBilledAreaFormItem { SpaceId = area.SpaceId, BilledArea = area.RentedArea }).ToList(),
            CanEditBilledArea = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.EditBilledArea),
            Areas = draft.Areas,
            TenantId = draft.TenantId,
            StartDate = draft.StartDate,
            EndDate = draft.EndDate,
            PaymentGraceDays = draft.PaymentGraceDays,
            Description = draft.Description,
            IsRentFree = draft.IsRentFree,
            BillingPeriod = draft.BillingPeriod,
            IsTufeIncreaseEnabled = draft.IsTufeIncreaseEnabled,
            PerformanceBondAmount = draft.PerformanceBondAmount,
            Status = draft.Status,
            RowVersion = draft.RowVersion,
            OwnerDisplayName = draft.OwnerDisplayName,
            CreatedAt = draft.CreatedAt,
            UpdatedAt = draft.UpdatedAt,
            LatestRevision = draft.LatestRevision,
            ReviewHistory = await leaseService.GetReviewHistoryAsync(new GetLeaseReviewHistoryInput(id)),
            CanEdit = draft.Status == LeaseStatus.RevisionRequested
                ? isOwner && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.ResubmitRevision)
                : (isOwner || isDraftApprover) && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.UpdateDraft),
            CanUploadDocument = (isOwner || isDraftApprover)
                && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.UploadDraftDocument),
            CanApprove = draft.Status == LeaseStatus.Draft && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Approve),
            CanRequestRevision = draft.Status == LeaseStatus.Draft && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.RequestRevision),
            CanDelete = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.DeleteDraft),
            LeaseLineItems = draft.RateOverrides.Select(ToLeaseLineItemInput).ToList()
        };
        if (posted != null) model.ApplyPostedFields(posted);
        await PopulateDraftOptionsAsync(model, posted != null);
        if (model.CanApprove && !model.IsGrouped)
            model.ApprovalPreview = await ToApprovalPreviewViewModelAsync(
                await leaseService.GetApprovalPreviewAsync(new GetLeaseApprovalPreviewInput(id)));
        var documents = await documentService.GetListAsync(
            new GetDocumentsInput(DocumentOwnerType.Lease, id));
        model.Documents = documents.Select(document => new LeaseDraftDocumentViewModel(
            document.Id,
            document.DocumentTypeId,
            document.DocumentTypeName,
            document.FileName,
            document.FileSize,
            document.Description)).ToList();
        var documentTypes = await documentService.GetTypesAsync(
            new GetDocumentTypesInput(DocumentOwnerType.Lease));
        model.DocumentTypes = documentTypes.Select(documentType => new LeaseDraftDocumentTypeViewModel(
            documentType.Id,
            documentType.Name,
            documentType.Description,
            documentType.Required,
            documentType.AllowedExtensions,
            documentType.MaxSizeMb)).ToList();
        return View("Draft", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.UpdateDraft)]
    public async Task<IActionResult> UpdateDraft(LeaseDraftViewModel viewModel)
    {
        if (!ModelState.IsValid) return await BuildDraftViewAsync(viewModel.LeaseId, viewModel);
        try
        {
            await leaseService.UpdateDraftAsync(new UpdateLeaseDraftInput(
                viewModel.LeaseId, viewModel.SpaceIds, viewModel.TenantId,
                viewModel.StartDate, viewModel.EndDate,
                viewModel.PaymentGraceDays, viewModel.Description,
                BuildRateOverrideInputs(viewModel.LeaseLineItems, viewModel.IsRentFree), viewModel.RowVersion,
                viewModel.IsRentFree,
                viewModel.ShownPreAllocationIds, viewModel.ConfirmPreAllocationRemoval,
                ToBilledAreaInputs(viewModel.BilledAreas),
                viewModel.BillingPeriod, viewModel.IsTufeIncreaseEnabled, viewModel.PerformanceBondAmount));
        }
        catch (BusinessException exception) when (TryGetFormError(exception, out var field))
        {
            ModelState.AddModelError(field, exception.Message);
            return await BuildDraftViewAsync(viewModel.LeaseId, viewModel);
        }
        return RedirectToAction(nameof(Draft), new { id = viewModel.LeaseId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.ResubmitRevision)]
    public async Task<IActionResult> ResubmitRevision(LeaseDraftViewModel viewModel)
    {
        if (!ModelState.IsValid) return await BuildDraftViewAsync(viewModel.LeaseId, viewModel);
        try
        {
            await leaseService.ResubmitRevisionAsync(new ResubmitLeaseRevisionInput(
                viewModel.LeaseId, viewModel.SpaceIds, viewModel.TenantId,
                viewModel.StartDate, viewModel.EndDate,
                viewModel.PaymentGraceDays, viewModel.Description,
                BuildRateOverrideInputs(viewModel.LeaseLineItems, viewModel.IsRentFree), null, viewModel.RowVersion,
                viewModel.IsRentFree,
                viewModel.ShownPreAllocationIds, viewModel.ConfirmPreAllocationRemoval,
                ToBilledAreaInputs(viewModel.BilledAreas),
                viewModel.BillingPeriod, viewModel.IsTufeIncreaseEnabled, viewModel.PerformanceBondAmount));
        }
        catch (BusinessException exception) when (TryGetFormError(exception, out var field))
        {
            ModelState.AddModelError(field, exception.Message);
            return await BuildDraftViewAsync(viewModel.LeaseId, viewModel);
        }
        return RedirectToAction(nameof(Draft), new { id = viewModel.LeaseId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.Approve)]
    public async Task<IActionResult> Approve(ApproveLeaseViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        try
        {
            await leaseService.ApproveAsync(new ApproveLeaseInput(
                viewModel.LeaseId, viewModel.Explanation, viewModel.RowVersion,
                LeaseRateDecisionMapper.ToDecisions(viewModel.RateDecisions)));
        }
        catch (BusinessException exception) when (exception.Code == LeaseErrorCodes.RatePreviewChanged)
        {
            TempData["Error"] = RatePreviewChangedMessage;
            return RedirectToAction(nameof(Draft), new { id = viewModel.LeaseId });
        }
        return RedirectToAction(nameof(Details), new { id = viewModel.LeaseId });
    }

    private const string RatePreviewChangedMessage =
        "Tarife önizlemesi değişti; lütfen tabloyu kontrol edip yeniden onaylayın.";

    private const string LifecyclePreviewChangedMessage =
        "Önizleme değişti; işlemi yeniden açıp önizlemeyi yeniden yükleyin.";

    private async Task<LeaseApprovalPreviewViewModel> ToApprovalPreviewViewModelAsync(LeaseApprovalPreviewDto preview)
        => new()
        {
            Preview = preview,
            SourceSpaceNames = await SourceSpaceNamesAsync(preview.Plan.Lines)
        };

    private async Task<LeaseExtensionMemberPreviewViewModel> ToExtensionMemberAsync(
        string title, LeaseExtensionPreviewDto preview)
        => new(title, preview, await SourceSpaceNamesAsync(preview.Lines.Select(line => line.Current)));

    private async Task<IReadOnlyDictionary<int, string>> SourceSpaceNamesAsync(IEnumerable<LeaseRateFreezeLine> lines)
    {
        var sourceIds = lines
            .Where(line => line.SourceSpaceId != null)
            .Select(line => line.SourceSpaceId!.Value)
            .Distinct()
            .ToList();
        return sourceIds.Count == 0
            ? new Dictionary<int, string>()
            : (await leaseService.GetSpaceOptionsAsync(new GetLeaseSpaceOptionsInput(sourceIds))).ToDictionary(option => option.Id, option => option.Name);
    }

    private void SetRetainedChargesWarning(IEnumerable<RetainedChargeDto> retained)
    {
        var message = RetainedChargeMessage.Build(retained);
        if (message != null)
            TempData[FeedbackTempDataKeys.WarningMessage] = message;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.RequestRevision)]
    public async Task<IActionResult> RequestRevision(RequestLeaseRevisionViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        await leaseService.RequestRevisionAsync(new RequestLeaseRevisionInput(
            viewModel.LeaseId, viewModel.Reason.Trim(), viewModel.RowVersion));
        return RedirectToAction(nameof(Draft), new { id = viewModel.LeaseId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.DeleteDraft)]
    public async Task<IActionResult> DeleteDraft(DeleteLeaseDraftViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        await leaseService.DeleteDraftAsync(new DeleteLeaseDraftInput(
            viewModel.LeaseId, viewModel.Reason.Trim(), viewModel.RowVersion));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.UploadDraftDocument)]
    public async Task<IActionResult> UploadDraftDocument(UploadLeaseDraftDocumentViewModel viewModel)
    {
        if (viewModel.File is null || viewModel.File.Length == 0)
            throw new BusinessValidationException(nameof(viewModel.File), "Yüklenecek belgeyi seçin.");

        using var memoryStream = new MemoryStream();
        await viewModel.File.CopyToAsync(memoryStream);
        await documentService.UploadLeaseDraftDocumentAsync(new UploadDocumentInput(
            DocumentOwnerType.Lease,
            viewModel.LeaseId,
            viewModel.DocumentTypeId,
            viewModel.File.FileName,
            viewModel.File.ContentType,
            memoryStream.ToArray(),
            InvalidateOld: false,
            ReplaceDocumentId: viewModel.ReplaceDocumentId));

        return RedirectToAction(nameof(Draft), new { id = viewModel.LeaseId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.Extend)]
    public async Task<IActionResult> Extend(int id, ExtendLeaseViewModel viewModel)
    {
        ThrowIfModelStateInvalid();

        try
        {
            await leaseService.ExtendAsync(new ExtendLeaseInput(
                id,
                viewModel.NewEndDate,
                viewModel.ApplyVat,
                viewModel.VatRate ?? 20,
                viewModel.ApplyInflation ? viewModel.InflationRate : null,
                viewModel.Description?.Trim(),
                [],
                LeaseRateDecisionMapper.ToDecisions(viewModel.RateDecisions)));
        }
        catch (BusinessException exception) when (exception.Code == LeaseErrorCodes.RatePreviewChanged)
        {
            TempData["Error"] = LifecyclePreviewChangedMessage;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> ExtensionPreview(GetLeaseExtensionPreviewViewModel query)
    {
        if (!await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Extend))
            return Forbid();
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var preview = await leaseService.GetExtensionPreviewAsync(new GetLeaseExtensionPreviewInput(query.LeaseId, query.NewEndDate));
        return PartialView("_LeaseExtensionPreview", new LeaseExtensionPreviewViewModel
        {
            Members = [await ToExtensionMemberAsync(string.Empty, preview)],
            CanOverrideRate = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate)
        });
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> RegenerationPreview(GetRegenerationPreviewViewModel query)
    {
        if (!await permissionService.HasPermissionAsync(PermissionCatalog.Charge.Regenerate))
            return Forbid();
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var preview = await leaseService.GetRegenerationPreviewAsync(
            new GetRegenerationPreviewInput(query.LeaseId, query.StartDate));
        var spaceIds = preview.Rates.Select(rate => rate.SpaceId).Distinct().ToList();
        var spaceNames = spaceIds.Count == 0
            ? new Dictionary<int, string>()
            : (await leaseService.GetSpaceOptionsAsync(new GetLeaseSpaceOptionsInput(spaceIds))).ToDictionary(option => option.Id, option => option.NamePath);
        return PartialView("_LeaseRegenerationPreview", new LeaseRegenerationPreviewViewModel
        {
            Preview = preview,
            SpaceNames = spaceNames,
            CanOverrideRate = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate)
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.UpdateDueDate)]
    public async Task<IActionResult> UpdateDueDate(int id, UpdateLeaseDueDateViewModel viewModel)
    {
        ThrowIfModelStateInvalid();

        await leaseService.UpdateDueDateAsync(new UpdateLeaseDueDateInput(
            id,
            viewModel.PaymentGraceDays,
            viewModel.Description?.Trim()));

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.UpdatePerformanceBond)]
    public async Task<IActionResult> UpdatePerformanceBond(int id, UpdateLeasePerformanceBondViewModel viewModel)
    {
        ThrowIfModelStateInvalid();

        await leaseService.UpdatePerformanceBondAsync(new UpdateLeasePerformanceBondInput(
            id,
            viewModel.PerformanceBondAmount));

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.ApplyTufeIncrease)]
    public async Task<IActionResult> ApplyTufeIncrease(int id, ApplyTufeIncreaseViewModel viewModel)
    {
        ThrowIfModelStateInvalid();

        try
        {
            await tufeIncreaseService.ApplyAsync(new ApplyLeaseTufeIncreaseInput(
                id,
                viewModel.AnniversaryDate,
                viewModel.ProtectedSignature));
        }
        catch (BusinessException exception)
            when (exception.Code is LeaseErrorCodes.RegenerationPreviewChanged)
        {
            TempData["Error"] = LifecyclePreviewChangedMessage;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.SkipTufeIncrease)]
    public async Task<IActionResult> SkipTufeIncrease(int id, SkipTufeIncreaseViewModel viewModel)
    {
        ThrowIfModelStateInvalid();

        await tufeIncreaseService.SkipAsync(new SkipLeaseTufeIncreaseInput(id, viewModel.AnniversaryDate));

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.Terminate)]
    public async Task<IActionResult> Terminate(int id, TerminateLeaseViewModel viewModel)
    {
        ThrowIfModelStateInvalid();

        var retained = await leaseService.TerminateAsync(new TerminateLeaseInput(
            id,
            viewModel.TerminationDate,
            viewModel.TerminationReason,
            viewModel.Description?.Trim()));
        SetRetainedChargesWarning(retained);

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Charge.Regenerate)]
    public async Task<IActionResult> Regenerate(int id, RegenerateLeaseViewModel viewModel)
    {
        ThrowIfModelStateInvalid();

        try
        {
            await leaseService.RegenerateAsync(new RegenerateLeaseInput(
                id,
                viewModel.StartDate,
                [],
                LeaseRateDecisionMapper.ToDecisions(viewModel.RateDecisions),
                viewModel.ProtectedSignature));
        }
        catch (BusinessException exception)
            when (exception.Code is LeaseErrorCodes.RegenerationPreviewChanged or LeaseErrorCodes.RatePreviewChanged)
        {
            TempData["Error"] = LifecyclePreviewChangedMessage;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.Edit)]
    public IActionResult CalculateInflationAndVat(CalculateRentIncreaseViewModel viewModel)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = statisticsService.CalculateRentIncrease(new CalculateRentIncreaseInput(
            viewModel.CurrentAmount,
            viewModel.InflationRate,
            viewModel.ApplyVat,
            viewModel.VatRate));

        return Json(result);
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> GetDefaultLineItems(GetDefaultLeaseLineItemsViewModel query)
    {
        string[] callerPermissions =
        [
            PermissionCatalog.Lease.Create,
            PermissionCatalog.Lease.UpdateDraft,
            PermissionCatalog.Lease.ResubmitRevision,
            PermissionCatalog.Lease.CreateGroup,
            PermissionCatalog.Lease.UpdateGroup,
            PermissionCatalog.Lease.ResubmitGroup,
            PermissionCatalog.Lease.RestructureGroup
        ];
        var allowed = false;
        foreach (var permission in callerPermissions)
        {
            if (!await permissionService.HasPermissionAsync(permission)) continue;
            allowed = true;
            break;
        }
        if (!allowed) return Forbid();

        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var previews = await leaseService.GetDefaultLineItemsAsync(
            new ComposeLeaseLineItemsInput(
                query.SpaceId,
                query.TenantId,
                query.StartDate,
                query.LeaseId,
                query.BillingPeriod));

        var result = previews.Select(preview => new LeaseLineItemInputDto
        {
            ChargeTypeId = preview.ChargeTypeId,
            ChargeTypeName = preview.ChargeTypeName,
            ChargeTypeCode = preview.ChargeTypeCode,
            Behavior = preview.Behavior,
            DefaultAmount = preview.Amount,
            UnitValue = RateValueInputRules.RoundForInput(preview.UnitValue),
            DefaultUnitValue = RateValueInputRules.RoundForInput(preview.UnitValue),
            VatRate = preview.KdvRate,
            CalculationMethod = preview.CalculationMethod,
            SourceType = preview.SourceType.ToString(),
            IsRateFound = preview.IsRateFound,
            // Sözleşmeye yazılmış tarife kayıtta kalsın diye düzenlenmiş sayılır (yeniden kayıtta silinmez).
            IsUserModified = preview.SourceType == LineItemSourceType.LeaseRateOverride
        }).ToList();

        return Json(result);
    }

    private void ThrowIfModelStateInvalid()
    {
        if (ModelState.IsValid) return;

        var message = string.Join(" | ", ModelState.Values
            .SelectMany(value => value.Errors)
            .Select(error => error.ErrorMessage)
            .Where(error => !string.IsNullOrWhiteSpace(error)));
        throw new BusinessException(
            string.IsNullOrWhiteSpace(message) ? "Girilen bilgiler geçersiz." : message);
    }

    private static List<LeaseRateOverrideInput> BuildRateOverrideInputs(
        IEnumerable<LeaseLineItemInputDto> lineItems,
        bool isRentFree = false)
        => lineItems
            .Where(lineItem => lineItem.IsUserModified
                && (!isRentFree
                    || !string.Equals(
                        lineItem.ChargeTypeCode,
                        BorcTipiConsts.Kira,
                        StringComparison.OrdinalIgnoreCase)))
            .Select(lineItem => new LeaseRateOverrideInput(
                lineItem.ChargeTypeId,
                lineItem.UnitValue,
                lineItem.CalculationMethod,
                lineItem.VatRate))
            .ToList();

    private static LeaseLineItemInputDto ToLeaseLineItemInput(LeaseRateDto rate)
        => new()
        {
            ChargeTypeId = rate.ChargeTypeId,
            ChargeTypeCode = rate.ChargeTypeCode,
            ChargeTypeName = rate.ChargeTypeName,
            Behavior = rate.ChargeTypeBehavior,
            UnitValue = RateValueInputRules.RoundForInput(rate.UnitValue),
            DefaultUnitValue = RateValueInputRules.RoundForInput(rate.UnitValue),
            VatRate = rate.VatRate,
            CalculationMethod = rate.CalculationMethod,
            IsUserModified = true,
            IsRateFound = true,
            SourceType = "LeaseRateOverride"
        };

    private static IReadOnlyList<LeaseSpaceAreaInput>? ToBilledAreaInputs(IReadOnlyCollection<LeaseBilledAreaFormItem> items)
        => items.Count == 0
            ? null
            : items.Select(item => new LeaseSpaceAreaInput(item.SpaceId, item.BilledArea)).ToList();

    private async Task PopulateCreateOptionsAsync(CreateLeaseViewModel viewModel)
    {
        viewModel.AnchoredMonthlyPeriods = leaseService.GetFormSettings().AnchoredMonthlyPeriods;
        viewModel.CanEditBilledArea = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.EditBilledArea);
        viewModel.SelectedSpaces = await leaseService.GetSpaceOptionsAsync(new GetLeaseSpaceOptionsInput(viewModel.SpaceIds));
        viewModel.SpaceTreeRoots = (await leaseService.GetSpaceTreeRootsAsync()).ToList();
        viewModel.Tenants = await tenantService.GetAllAsync();
        viewModel.DocumentTypes = await documentService.GetTypesAsync(
            new GetDocumentTypesInput(DocumentOwnerType.Lease));

        await SetLeaseKindChoiceAsync(false, viewModel.SourceTenantId);
    }

    /// <summary>
    /// Servisin form alanı olarak gösterilebilecek iş kuralı hataları: doğrulama hataları kendi alanına,
    /// ön tahsis liste/onay çakışmaları onay kutusunun altına, kapsam dışı ön tahsis alan seçicinin altına yazılır.
    /// </summary>
    private static bool TryGetFormError(BusinessException exception, out string field)
    {
        switch (exception)
        {
            case BusinessValidationException validation:
                field = validation.Field;
                return true;
            case { Code: LeaseErrorCodes.PreAllocationListChanged or LeaseErrorCodes.PreAllocationRemovalNotConfirmed }:
                field = nameof(ILeaseFormViewModel.ConfirmPreAllocationRemoval);
                return true;
            case { Code: LeaseErrorCodes.PreAllocationOutOfScope }:
                field = LeaseSpaceSelectionValidation.Field;
                return true;
            default:
                field = string.Empty;
                return false;
        }
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> SpaceTree(GetLeaseSpaceTreeViewModel query)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var nodes = await leaseService.GetSpaceTreeAsync(new GetLeaseSpaceTreeInput(
            query.RootId, query.StartDate, query.EndDate, query.TenantId, query.LeaseId));

        return Json(new
        {
            rootId = query.RootId,
            nodes = nodes.Select(node => new
            {
                id = node.Id,
                parentId = node.ParentId,
                name = node.Name,
                namePath = node.NamePath,
                area = node.Area,
                depth = node.Depth,
                state = node.State.ToString(),
                selectable = node.IsSelectable
            })
        });
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> PreAllocationPreview(GetLeasePreAllocationPreviewViewModel query)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var preview = await leaseService.GetPreAllocationPreviewAsync(new GetLeasePreAllocationPreviewInput(
            query.SpaceIds, query.TenantIds, query.StartDate, query.EndDate));

        return Json(new
        {
            toConvert = preview.ToConvert.Select(ToReminderJson),
            toRemove = preview.ToRemove.Select(ToReminderJson),
            hasOutOfScopeRemoval = preview.HasOutOfScopeRemoval
        });
    }

    private static object ToReminderJson(PreAllocationReminderDto item) => new
    {
        id = item.Id,
        spaceId = item.SpaceId,
        spaceNamePath = item.SpaceNamePath,
        startDate = item.StartDate.ToString("yyyy-MM-dd"),
        endDate = item.EndDate.ToString("yyyy-MM-dd"),
        holdUntil = item.HoldUntil
    };

    private async Task SetLeaseKindChoiceAsync(bool isShared, int? tenantId)
    {
        var canCreate = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Create);
        ViewData[LeaseKindChoiceViewModel.ViewDataKey] = new LeaseKindChoiceViewModel(
            canCreate,
            await permissionService.HasPermissionAsync(PermissionCatalog.Lease.CreateGroup),
            isShared,
            canCreate ? Url.Action(nameof(Create), "Lease", new { tenantId })! : string.Empty,
            Url.Action(nameof(Create), "Lease", new { tenantId, tur = LeaseCreateRoutes.SharedType })!);
    }

    private async Task PopulateDraftOptionsAsync(LeaseDraftViewModel viewModel, bool fromPostedSpaces)
    {
        viewModel.AnchoredMonthlyPeriods = leaseService.GetFormSettings().AnchoredMonthlyPeriods;
        viewModel.SelectedSpaces = fromPostedSpaces
            ? await leaseService.GetSpaceOptionsAsync(new GetLeaseSpaceOptionsInput(viewModel.SpaceIds))
            : viewModel.Areas
                .Select(area => new LeaseSpaceOptionDto(
                    area.SpaceId, area.NamePath, area.NamePath, area.Area))
                .ToList();
        viewModel.SpaceTreeRoots = (await leaseService.GetSpaceTreeRootsAsync()).ToList();
        viewModel.Tenants = await tenantService.GetAllAsync();
    }

    private string CurrentActorUserId()
        => currentUserContext.UserId
            ?? throw new BusinessException("Oturum kullanıcısı bulunamadı.", ErrorType.Forbidden, "Lease.ActorNotFound");

    private void PopulateRegenerationDefaults(LeaseDetailsViewModel viewModel)
    {
        if (viewModel.Charges.Any())
        {
            var firstUnpaidCharge = viewModel.Charges
                .Where(charge => charge.SourceType == ChargeSourceType.Lease
                    && charge.Status != ChargeStatus.Paid
                    && charge.PaidAmount == 0)
                .OrderBy(charge => charge.PeriodStart)
                .FirstOrDefault();
            viewModel.DefaultRegenerationStartDate =
                firstUnpaidCharge?.PeriodStart ?? clock.Today;

            var lastPaidCharge = viewModel.Charges
                .Where(charge => charge.SourceType == ChargeSourceType.Lease
                    && (charge.Status == ChargeStatus.Paid || charge.PaidAmount > 0))
                .OrderByDescending(charge => charge.PeriodStart)
                .FirstOrDefault();
            viewModel.LastPaidPeriod = lastPaidCharge?.PeriodStart;
            viewModel.UnpaidChargeCount = viewModel.Charges.Count(charge =>
                charge.SourceType == ChargeSourceType.Lease
                && charge.Status != ChargeStatus.Paid
                && charge.PaidAmount == 0);
        }
        else
        {
            viewModel.DefaultRegenerationStartDate = clock.Today;
        }
    }

    private async Task<List<LeaseDraftDocumentUploadInput>> ReadDraftDocumentsAsync()
        => (await UploadedDocumentFiles.ReadAsync(Request))
            .Select(file => new LeaseDraftDocumentUploadInput(file.DocumentTypeId, file.FileName, file.ContentType, file.Content))
            .ToList();
}
