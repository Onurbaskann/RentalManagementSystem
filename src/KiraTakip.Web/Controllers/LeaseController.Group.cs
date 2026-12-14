using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Leases;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Web.Controllers;

// Paylaşımlı sözleşme grubu endpoint'leri (F7a).
public partial class LeaseController
{
    private const string GroupFormView = "GroupForm";
    private const string GroupRestructureView = "GroupRestructure";

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public IActionResult CreateGroup()
        => RedirectToAction(nameof(Create), new { tur = LeaseCreateRoutes.SharedType });

    private async Task<IActionResult> CreateGroupFormAsync(int? spaceId, int? tenantId)
    {
        var viewModel = new LeaseGroupFormViewModel
        {
            StartDate = clock.Today,
            EndDate = clock.Today.AddYears(1).AddDays(-1)
        };
        await PopulateGroupCreateOptionsAsync(viewModel);
        if (spaceId.HasValue)
        {
            var options = await leaseService.GetSpaceOptionsAsync(new GetLeaseSpaceOptionsInput([spaceId.Value]));
            if (options.Count > 0)
            {
                viewModel.SpaceId = spaceId;
                viewModel.SelectedSpaces = options;
            }
        }
        if (tenantId.HasValue)
        {
            if (viewModel.Tenants.All(tenant => tenant.Id != tenantId.Value)) return NotFound();
            viewModel.Members[0].TenantId = tenantId.Value;
        }
        await SetLeaseKindChoiceAsync(true, tenantId);
        return View(GroupFormView, viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.CreateGroup)]
    public async Task<IActionResult> CreateGroup(LeaseGroupFormViewModel viewModel)
    {
        viewModel.GroupId = 0;
        if (!ModelState.IsValid)
        {
            await PopulateGroupCreateOptionsAsync(viewModel);
            return View(GroupFormView, viewModel);
        }

        try
        {
            var group = await leaseGroupService.CreateGroupAsync(new CreateLeaseGroupInput(
                viewModel.SpaceId!.Value,
                viewModel.StartDate,
                viewModel.EndDate,
                viewModel.DueDateRuleType,
                viewModel.DueDay,
                viewModel.Description,
                viewModel.IsRentFree,
                BuildGroupMemberInputs(viewModel),
                CurrentActorUserId(),
                viewModel.ShownPreAllocationIds,
                viewModel.ConfirmPreAllocationRemoval));
            return RedirectToAction(nameof(Group), new { id = group.Id });
        }
        catch (BusinessException exception) when (TryGetFormError(exception, out var field))
        {
            ModelState.AddModelError(field, exception.Message);
            await PopulateGroupCreateOptionsAsync(viewModel);
            return View(GroupFormView, viewModel);
        }
    }

    [HttpGet("Lease/Group/{id}")]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> Group(int id)
    {
        var group = await leaseGroupService.GetDetailAsync(new GetLeaseGroupInput(id));
        if (group == null) return NotFound();

        var isOwner = string.Equals(group.OwnerUserId, CurrentActorUserId(), StringComparison.Ordinal);
        var viewModel = new LeaseGroupDetailViewModel { Group = group };
        viewModel.CanEdit = viewModel.IsPending && await CanEditGroupAsync(viewModel, isOwner);
        viewModel.CanResubmit = isOwner && viewModel.HasRevisionRequested
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.ResubmitGroup);
        viewModel.CanDelete = viewModel.IsPending
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.DeleteGroupDraft);
        viewModel.CanApprove = viewModel.AllDraft
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.ApproveGroup);
        viewModel.CanExtend = viewModel.AllExtendable
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.ExtendGroup);
        viewModel.CanTerminate = viewModel.AllTerminable
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.TerminateGroup);
        viewModel.CanRestructure = viewModel.AllTerminable
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.RestructureGroup);
        viewModel.CanOverrideRate = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate);
        if (viewModel.CanApprove)
        {
            var members = new List<LeaseApprovalPreviewViewModel>();
            foreach (var preview in (await leaseGroupService.GetApprovalPreviewAsync(new GetLeaseGroupApprovalPreviewInput(id))).Leases)
                members.Add(await ToApprovalPreviewViewModelAsync(preview));
            viewModel.ApprovalPreview = new LeaseGroupApprovalPreviewViewModel { Members = members };
        }
        return View("Group", viewModel);
    }

    /// <summary>Grubu sahibi, tüm üyeler Onay Bekliyor ise onaylayıcı da düzenleyebilir; servis aynı kuralı uygular.</summary>
    private async Task<bool> CanEditGroupAsync(LeaseGroupDetailViewModel viewModel, bool isOwner)
        => (isOwner || (viewModel.AllDraft && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.ApproveGroup)))
            && await permissionService.HasPermissionAsync(PermissionCatalog.Lease.UpdateGroup);

    [HttpGet("Lease/Group/{id}/Edit")]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> EditGroup(int id)
    {
        var group = await leaseGroupService.GetDetailAsync(new GetLeaseGroupInput(id));
        if (group == null) return NotFound();
        var detail = new LeaseGroupDetailViewModel { Group = group };
        var isOwner = string.Equals(group.OwnerUserId, CurrentActorUserId(), StringComparison.Ordinal);
        if (!await CanEditGroupAsync(detail, isOwner))
            return Forbid();
        if (!detail.IsPending)
        {
            TempData["Error"] = "Grup bu durumda düzenlenemez.";
            return RedirectToAction(nameof(Group), new { id });
        }

        var viewModel = new LeaseGroupFormViewModel
        {
            GroupId = group.GroupId,
            RowVersion = group.RowVersion,
            SpaceId = group.SpaceId,
            SpacePath = group.SpacePath,
            SpaceArea = group.SpaceArea,
            StartDate = group.StartDate,
            EndDate = group.EndDate,
            DueDateRuleType = group.DueDateRuleType,
            DueDay = group.DueDay,
            Description = group.Description,
            IsRentFree = group.IsRentFree,
            Members = group.Members.Select(member => new LeaseGroupMemberFormModel
            {
                LeaseId = member.LeaseId,
                LeaseNo = member.LeaseNo,
                TenantId = member.TenantId,
                Area = member.Area,
                LeaseLineItems = member.RateOverrides.Select(ToLeaseLineItemInput).ToList()
            }).ToList()
        };
        await PopulateGroupEditOptionsAsync(viewModel);
        return View(GroupFormView, viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.UpdateGroup)]
    public async Task<IActionResult> UpdateGroup(LeaseGroupFormViewModel viewModel)
    {
        if (viewModel.GroupId <= 0) return NotFound();
        if (!ModelState.IsValid)
        {
            await PopulateGroupEditOptionsAsync(viewModel);
            return View(GroupFormView, viewModel);
        }

        try
        {
            await leaseGroupService.UpdateGroupAsync(new UpdateLeaseGroupInput(
                viewModel.GroupId,
                viewModel.RowVersion,
                viewModel.StartDate,
                viewModel.EndDate,
                viewModel.DueDateRuleType,
                viewModel.DueDay,
                viewModel.Description,
                viewModel.IsRentFree,
                BuildGroupMemberInputs(viewModel),
                CurrentActorUserId(),
                viewModel.ShownPreAllocationIds,
                viewModel.ConfirmPreAllocationRemoval));
            return RedirectToAction(nameof(Group), new { id = viewModel.GroupId });
        }
        catch (BusinessException exception) when (TryGetFormError(exception, out var field))
        {
            ModelState.AddModelError(field, exception.Message);
            await PopulateGroupEditOptionsAsync(viewModel);
            return View(GroupFormView, viewModel);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.ResubmitGroup)]
    public async Task<IActionResult> ResubmitGroup(ResubmitLeaseGroupViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        try
        {
            await leaseGroupService.ResubmitGroupAsync(new ResubmitLeaseGroupInput(
                viewModel.GroupId, viewModel.RowVersion, viewModel.Explanation?.Trim(), CurrentActorUserId()));
        }
        catch (BusinessException exception) when (
            exception.Code is LeaseErrorCodes.PreAllocationListChanged or LeaseErrorCodes.PreAllocationRemovalNotConfirmed)
        {
            TempData["Error"] = "Grubu düzenleyip ön tahsis kaldırmayı onaylayın.";
            return RedirectToAction(nameof(EditGroup), new { id = viewModel.GroupId });
        }
        return RedirectToAction(nameof(Group), new { id = viewModel.GroupId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.DeleteGroupDraft)]
    public async Task<IActionResult> DeleteGroupDraft(DeleteLeaseGroupDraftViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        await leaseGroupService.DeleteGroupDraftAsync(new DeleteLeaseGroupDraftInput(
            viewModel.GroupId, viewModel.RowVersion, viewModel.Explanation.Trim(), CurrentActorUserId()));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.ApproveGroup)]
    public async Task<IActionResult> ApproveGroup(ApproveLeaseGroupViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        try
        {
            await leaseGroupService.ApproveGroupAsync(new ApproveLeaseGroupInput(
                viewModel.GroupId, viewModel.RowVersion, viewModel.Explanation?.Trim(), CurrentActorUserId(),
                LeaseRateDecisionMapper.ToDecisionsByLease(viewModel.RateDecisions)));
        }
        catch (BusinessException exception) when (exception.Code == LeaseErrorCodes.RatePreviewChanged)
        {
            TempData["Error"] = RatePreviewChangedMessage;
            return RedirectToAction(nameof(Group), new { id = viewModel.GroupId });
        }
        return RedirectToAction(nameof(Group), new { id = viewModel.GroupId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.ExtendGroup)]
    public async Task<IActionResult> ExtendGroup(ExtendLeaseGroupViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        try
        {
            await leaseGroupService.ExtendGroupAsync(new ExtendLeaseGroupInput(
                viewModel.GroupId,
                viewModel.RowVersion,
                viewModel.NewEndDate,
                viewModel.ApplyVat,
                viewModel.VatRate ?? 20,
                viewModel.ApplyInflation ? viewModel.InflationRate : null,
                viewModel.Description?.Trim(),
                await permissionService.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate),
                [],
                CurrentActorUserId(),
                LeaseRateDecisionMapper.ToDecisionsByLease(viewModel.RateDecisions)));
        }
        catch (BusinessException exception) when (exception.Code == LeaseErrorCodes.RatePreviewChanged)
        {
            TempData["Error"] = LifecyclePreviewChangedMessage;
            return RedirectToAction(nameof(Group), new { id = viewModel.GroupId });
        }
        TempData["Success"] = "Grup uzatıldı.";
        return RedirectToAction(nameof(Group), new { id = viewModel.GroupId });
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> GroupExtensionPreview(GetLeaseGroupExtensionPreviewViewModel query)
    {
        if (!await permissionService.HasPermissionAsync(PermissionCatalog.Lease.ExtendGroup))
            return Forbid();
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var group = await leaseGroupService.GetDetailAsync(new GetLeaseGroupInput(query.GroupId));
        if (group == null) return NotFound();
        var preview = await leaseGroupService.GetGroupExtensionPreviewAsync(new GetLeaseGroupExtensionPreviewInput(query.GroupId, query.NewEndDate));
        var titles = group.Members.ToDictionary(member => member.LeaseId, member => $"{member.LeaseNo} — {member.TenantName}");
        var members = new List<LeaseExtensionMemberPreviewViewModel>();
        foreach (var leasePreview in preview.Leases)
            members.Add(await ToExtensionMemberAsync(
                titles.GetValueOrDefault(leasePreview.LeaseId, string.Empty), leasePreview));
        return PartialView("_LeaseExtensionPreview", new LeaseExtensionPreviewViewModel
        {
            Members = members,
            CanOverrideRate = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.OverrideRate)
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.TerminateGroup)]
    public async Task<IActionResult> TerminateGroup(TerminateLeaseGroupViewModel viewModel)
    {
        ThrowIfModelStateInvalid();
        var retained = await leaseGroupService.TerminateGroupAsync(new TerminateLeaseGroupInput(
            viewModel.GroupId,
            viewModel.RowVersion,
            viewModel.TerminationDate,
            viewModel.TerminationReason,
            viewModel.Description?.Trim(),
            CurrentActorUserId()));
        SetRetainedChargesWarning(retained);
        TempData["Success"] = "Grup feshedildi.";
        return RedirectToAction(nameof(Group), new { id = viewModel.GroupId });
    }

    [HttpGet("Lease/Group/{id}/Restructure")]
    [Authorize(Policy = PermissionCatalog.Lease.Module)]
    public async Task<IActionResult> RestructureGroup(int id)
    {
        var group = await leaseGroupService.GetDetailAsync(new GetLeaseGroupInput(id));
        if (group == null) return NotFound();
        if (!await permissionService.HasPermissionAsync(PermissionCatalog.Lease.RestructureGroup))
            return Forbid();
        if (!new LeaseGroupDetailViewModel { Group = group }.AllTerminable)
        {
            TempData["Error"] = "Grup bu durumda yeniden yapılandırılamaz.";
            return RedirectToAction(nameof(Group), new { id });
        }

        var terminationDate = clock.Today;
        var viewModel = new LeaseGroupRestructureViewModel
        {
            GroupId = group.GroupId,
            RowVersion = group.RowVersion,
            TerminationDate = terminationDate,
            StartDate = terminationDate.AddDays(1),
            EndDate = group.EndDate,
            DueDateRuleType = group.DueDateRuleType,
            DueDay = group.DueDay,
            Description = group.Description,
            IsRentFree = group.IsRentFree,
            Members = group.Members.Select(member => new LeaseGroupMemberFormModel
            {
                TenantId = member.TenantId,
                Area = member.Area
            }).ToList()
        };
        await PopulateGroupRestructureOptionsAsync(viewModel);
        return View(GroupRestructureView, viewModel);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [Authorize(Policy = PermissionCatalog.Lease.RestructureGroup)]
    public async Task<IActionResult> RestructureGroup(LeaseGroupRestructureViewModel viewModel)
    {
        if (viewModel.GroupId <= 0) return NotFound();
        if (!ModelState.IsValid)
        {
            await PopulateGroupRestructureOptionsAsync(viewModel);
            return View(GroupRestructureView, viewModel);
        }

        try
        {
            var restructured = await leaseGroupService.RestructureGroupAsync(new RestructureLeaseGroupInput(
                viewModel.GroupId,
                viewModel.RowVersion,
                viewModel.TerminationDate,
                viewModel.TerminationReason,
                viewModel.TerminationDescription?.Trim(),
                viewModel.StartDate,
                viewModel.EndDate,
                viewModel.DueDateRuleType,
                viewModel.DueDay,
                viewModel.Description,
                viewModel.IsRentFree,
                viewModel.Members
                    .Select(member => new LeaseGroupMemberInput(
                        null,
                        member.TenantId,
                        member.Area,
                        BuildRateOverrideInputs(member.LeaseLineItems, viewModel.IsRentFree)))
                    .ToList(),
                CurrentActorUserId(),
                viewModel.ShownPreAllocationIds,
                viewModel.ConfirmPreAllocationRemoval));
            SetRetainedChargesWarning(restructured.Retained);
            TempData["Success"] = "Grup yeniden yapılandırıldı. Yeni grup onay bekliyor.";
            return RedirectToAction(nameof(Group), new { id = restructured.NewGroup.Id });
        }
        catch (BusinessException exception) when (TryGetFormError(exception, out var field))
        {
            ModelState.AddModelError(field, exception.Message);
            await PopulateGroupRestructureOptionsAsync(viewModel);
            return View(GroupRestructureView, viewModel);
        }
    }

    private async Task PopulateGroupRestructureOptionsAsync(LeaseGroupRestructureViewModel viewModel)
    {
        var group = await leaseGroupService.GetDetailAsync(
            new GetLeaseGroupInput(viewModel.GroupId));
        if (group != null)
        {
            viewModel.SpaceId = group.SpaceId;
            viewModel.SpacePath = group.SpacePath;
            viewModel.SpaceArea = group.SpaceArea;
        }
        viewModel.Tenants = await tenantService.GetAllAsync();
    }

    private static List<LeaseSpaceOptionDto> FixedSpaceOption(int? spaceId, string path, decimal area)
        => spaceId.HasValue ? [new LeaseSpaceOptionDto(spaceId.Value, path, path, area)] : [];

    private List<LeaseGroupMemberInput> BuildGroupMemberInputs(LeaseGroupFormViewModel viewModel)
        => viewModel.Members
            .Select(member => new LeaseGroupMemberInput(
                member.LeaseId,
                member.TenantId,
                member.Area,
                BuildRateOverrideInputs(member.LeaseLineItems, viewModel.IsRentFree)))
            .ToList();

    private async Task PopulateGroupCreateOptionsAsync(LeaseGroupFormViewModel viewModel)
    {
        if (viewModel.SpaceId.HasValue && viewModel.SelectedSpaces.Count == 0)
            viewModel.SelectedSpaces = await leaseService.GetSpaceOptionsAsync(new GetLeaseSpaceOptionsInput([viewModel.SpaceId.Value]));
        viewModel.SpaceTreeRoots = (await leaseService.GetSpaceTreeRootsAsync()).ToList();
        viewModel.Tenants = await tenantService.GetAllAsync();
        await SetLeaseKindChoiceAsync(true, null);
    }

    private async Task PopulateGroupEditOptionsAsync(LeaseGroupFormViewModel viewModel)
    {
        var group = await leaseGroupService.GetDetailAsync(
            new GetLeaseGroupInput(viewModel.GroupId));
        if (group != null)
        {
            viewModel.SpaceId = group.SpaceId;
            viewModel.SpacePath = group.SpacePath;
            viewModel.SpaceArea = group.SpaceArea;
        }
        viewModel.SelectedSpaces = FixedSpaceOption(viewModel.SpaceId, viewModel.SpacePath, viewModel.SpaceArea);
        viewModel.Tenants = await tenantService.GetAllAsync();
    }
}
