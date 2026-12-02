using KiraTakip.Authorization;
using KiraTakip.Web.Extensions;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Models.Dtos.TenantUser;
using KiraTakip.Models.Dtos.Reservation;
using KiraTakip.Web.Authorization;

namespace KiraTakip.Web.Controllers;

[Authorize(Policy = PermissionCatalog.User.Module)]
[Route("Admin/Tenants/{tenantId}/Users")]
public class AdminTenantUserController(
    ITenantUserService tenantUserService,
    UserManager<ApplicationUser> userManager,
    ICurrentUserPermissionService permissionService
) : Controller
{
    private async Task PopulateRolesAndUnitsAsync(TenantInvitationFormViewModel model, int tenantId)
    {
        var actorUserId = userManager.GetUserId(User);
        var data = await tenantUserService.GetInviteDataAsync(new GetInviteDataInput(tenantId, actorUserId));
        model.Roles = data.Roles.Select(r => new RoleOptionViewModel { Id = r.Id, Name = r.Name }).ToList();
        model.Spaces = data.Spaces;
        model.CanGrantAllSpaces = data.CanGrantAllSpaces;
        model.LeaseCoverage = data.LeaseCoverage;
        ViewBag.TenantId = tenantId;
        ViewBag.TenantName = data.TenantDisplayName;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(int tenantId, [FromQuery] TableQuery query)
    {
        try
        {
            var data = await tenantUserService.GetTenantUsersPageAsync(
                new GetTenantUsersPageInput(tenantId, query));
            ViewBag.TenantId = tenantId;
            ViewBag.TenantName = data.TenantDisplayName;

            return View(new TenantUserListViewModel
            {
                Users = new PagedResult<TenantUserListItemViewModel>
                {
                    Items = data.Users.Items.Select(user => new TenantUserListItemViewModel
                    {
                        Id = user.Id,
                        FullName = user.FullName,
                        Email = user.Email,
                        RoleName = user.RoleName,
                        RoleId = user.RoleId,
                        IsActive = user.IsActive
                    }).ToList(),
                    Total = data.Users.Total,
                    Page = data.Users.Page,
                    Size = data.Users.Size
                },
                PendingInvitations = data.PendingInvitations.Select(invitation =>
                    new TenantInvitationListItemViewModel
                    {
                        Id = invitation.Id,
                        Email = invitation.Email,
                        FullName = invitation.FullName,
                        RoleName = invitation.RoleName,
                        SentAt = invitation.SentAt,
                        ExpiresAt = invitation.ExpiresAt
                    }).ToList(),
                Query = query,
                CanInvite = true,
                CanEdit = await permissionService.HasPermissionAsync(PermissionCatalog.User.Edit),
                CanToggleStatus = true
            });
        }
        catch (BusinessException exception) when (exception.ErrorType == ErrorType.NotFound)
        {
            return NotFound();
        }
    }

    [HttpGet("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.User.Module)]
    public async Task<IActionResult> Edit(int tenantId, string id)
    {
        var currentUserId = userManager.GetUserId(User)!;
        var data = await tenantUserService.GetTenantUserForEditAsync(
            new GetTenantUserForEditInput(
                tenantId,
                id,
                currentUserId));
        await PopulateEditContextAsync(tenantId);
        return View(ToEditViewModel(data));
    }

    [HttpPost("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.User.Edit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        int tenantId,
        string id,
        TenantUserEditViewModel model)
    {
        model.Id = id;
        var currentUserId = userManager.GetUserId(User)!;
        if (!ModelState.IsValid)
        {
            await PopulateEditOptionsAsync(model, tenantId, id, currentUserId);
            return View(model);
        }

        try
        {
            await tenantUserService.EditTenantUserAsync(new EditTenantUserInput(
                tenantId,
                id,
                model.FullName,
                model.RoleId,
                model.HasAccessToAllSpaces,
                model.SpaceIds,
                currentUserId));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            await PopulateEditOptionsAsync(model, tenantId, id, currentUserId);
            return View(model);
        }

        return RedirectToAction(nameof(Index), new { tenantId });
    }

    [HttpPost("ToggleActive/{id}")]
    [Authorize(Policy = PermissionCatalog.User.ToggleActive)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int tenantId, string id)
    {
        var currentUserId = userManager.GetUserId(User)!;
        await tenantUserService.ToggleUserActiveAsync(
            new ToggleTenantUserActiveInput(tenantId, id, currentUserId));
        return RedirectToAction(nameof(Index), new { tenantId });
    }

    [HttpPost("Invitation/Cancel/{id}")]
    [Authorize(Policy = PermissionCatalog.Invitation.Cancel)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelInvitation(int tenantId, int id)
    {
        await tenantUserService.CancelInvitationAsync(new CancelTenantInvitationInput(tenantId, id));
        return RedirectToAction(nameof(Index), new { tenantId });
    }

    [HttpPost("Invitation/Resend/{id}")]
    [Authorize(Policy = PermissionCatalog.Invitation.Resend)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendInvitation(int tenantId, int id)
    {
        var currentUserId = userManager.GetUserId(User)!;
        await tenantUserService.ResendInvitationAsync(new ResendTenantInvitationInput(tenantId, id, currentUserId));
        return RedirectToAction(nameof(Index), new { tenantId });
    }

    [HttpGet("Invite")]
    public async Task<IActionResult> Invite(int tenantId)
    {
        try
        {
            var model = new TenantInvitationFormViewModel();
            await PopulateRolesAndUnitsAsync(model, tenantId);

            return View("Invite", model);
        }
        catch (BusinessException exception) when (exception.ErrorType == ErrorType.NotFound)
        {
            return NotFound();
        }
    }

    [HttpPost("Invite")]
    [Authorize(Policy = PermissionCatalog.Invitation.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Invite(int tenantId, TenantInvitationFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            await PopulateRolesAndUnitsAsync(model, tenantId);

            return View("Invite", model);
        }

        var currentUserId = userManager.GetUserId(User)!;
        var unitIds = model.SpaceIds.Count > 0 ? model.SpaceIds : null;

        try
        {
            await tenantUserService.SendInvitationAsync(new SendTenantInvitationInput(
                tenantId,
                model.Email,
                model.FullName ?? string.Empty,
                model.RoleId,
                currentUserId,
                unitIds
            ));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            await PopulateRolesAndUnitsAsync(model, tenantId);

            return View("Invite", model);
        }

        return RedirectToAction(nameof(Index), new { tenantId });
    }

    private async Task PopulateEditOptionsAsync(
        TenantUserEditViewModel model,
        int tenantId,
        string userId,
        string currentUserId)
    {
        var data = await tenantUserService.GetTenantUserForEditAsync(
            new GetTenantUserForEditInput(
                tenantId,
                userId,
                currentUserId));
        model.Email = data.Email;
        model.IsActive = data.IsActive;
        model.Roles = data.Roles
            .Select(role => new RoleOptionViewModel { Id = role.Id, Name = role.Name })
            .ToList();
        model.LeaseSpaces = data.LeaseSpaces;
        model.ReservableSpaces = data.ReservableSpaces;
        model.CanGrantAllSpaces = data.CanGrantAllSpaces;
        model.LeaseCoverage = data.LeaseCoverage;
        await PopulateEditContextAsync(tenantId);
    }

    private async Task PopulateEditContextAsync(int tenantId)
    {
        var actorUserId = userManager.GetUserId(User);
        var data = await tenantUserService.GetInviteDataAsync(new GetInviteDataInput(tenantId, actorUserId));
        ViewBag.TenantId = tenantId;
        ViewBag.TenantName = data.TenantDisplayName;
    }

    private static TenantUserEditViewModel ToEditViewModel(TenantUserEditDataDto data)
        => new()
        {
            Id = data.Id,
            FullName = data.FullName,
            Email = data.Email,
            IsActive = data.IsActive,
            RoleId = data.RoleId,
            HasAccessToAllSpaces = data.HasAccessToAllSpaces,
            SpaceIds = data.SelectedSpaceIds,
            Roles = data.Roles
                .Select(role => new RoleOptionViewModel { Id = role.Id, Name = role.Name })
                .ToList(),
            LeaseSpaces = data.LeaseSpaces,
            ReservableSpaces = data.ReservableSpaces,
            CanGrantAllSpaces = data.CanGrantAllSpaces,
            LeaseCoverage = data.LeaseCoverage
        };
}
