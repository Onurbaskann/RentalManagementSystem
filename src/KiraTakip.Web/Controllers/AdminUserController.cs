using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Models.Dtos.AdminUser;

namespace KiraTakip.Web.Controllers;

[Authorize(Policy = PermissionCatalog.User.Module)]
[Route("Admin/Users")]
public class AdminUserController(
    IAdminUserService adminUserService,
    ICurrentUserContext currentUserContext) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string? tab, [FromQuery] TableQuery query)
    {
        var activeTab = tab == "tenant" ? "tenant" : "ic";
        var data = await adminUserService.GetIndexPageAsync(
            new GetAdminUserIndexPageInput(query, activeTab == "tenant"));
        var viewModel = new AdminUserIndexViewModel
        {
            InternalUsers = MapPage(data.InternalUsers, user => new AdminUserListItemViewModel
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email,
                Role = user.Role,
                IsActive = user.IsActive
            }),
            TenantUsers = MapPage(data.TenantUsers, user => new AdminTenantUserListItemViewModel
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email,
                TenantId = user.TenantId,
                TenantName = user.TenantName,
                RoleName = user.RoleName,
                IsActive = user.IsActive
            }),
            PendingInvitations = data.PendingInvitations.Select(invitation => new AdminPendingInvitationViewModel
            {
                Id = invitation.Id,
                Email = invitation.Email,
                FullName = invitation.FullName,
                ExpiresAt = invitation.ExpiresAt
            }).ToList(),
            Query = query,
            ActiveTab = activeTab
        };

        return View(viewModel);
    }

    [HttpGet("Edit/{id}")]
    public async Task<IActionResult> Edit(string id)
    {
        var data = await adminUserService.GetEditDataAsync(new GetAdminUserEditDataInput(id, currentUserContext.UserId));
        if (data == null) return NotFound();

        return View(ToEditViewModel(data));
    }

    [HttpPost("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.User.Edit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(string id, AdminUserEditViewModel model)
    {
        var data = await adminUserService.GetEditDataAsync(new GetAdminUserEditDataInput(id, currentUserContext.UserId));
        if (data == null) return NotFound();

        model.Id = data.Id;
        model.Email = data.Email;
        model.IsCurrentUser = data.IsCurrentUser;
        model.PreservedAssignmentCount = data.PreservedAssignmentCount;

        if (!ModelState.IsValid)
        {
            ApplyFormOptions(model, data.Options);
            return View(model);
        }

        try
        {
            await adminUserService.UpdateAsync(new UpdateAdminUserInput(
                id,
                currentUserContext.UserId,
                model.FullName,
                model.RoleId,
                model.HasAccessToAllSpaces,
                model.SelectedSpaceIds ?? []));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            ApplyFormOptions(model, data.Options);
            return View(model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("ToggleActive/{id}")]
    [Authorize(Policy = PermissionCatalog.User.ToggleActive)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(string id)
    {
        await adminUserService.ToggleActiveAsync(
            new ToggleAdminUserActiveInput(id, currentUserContext.UserId));
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("Invite")]
    public async Task<IActionResult> Invite()
    {
        var model = new AdminUserInviteViewModel();
        ApplyFormOptions(model, await adminUserService.GetFormOptionsAsync());

        return View(model);
    }

    [HttpPost("Invite")]
    [Authorize(Policy = PermissionCatalog.Invitation.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Invite(AdminUserInviteViewModel model)
    {
        if (!ModelState.IsValid)
        {
            ApplyFormOptions(model, await adminUserService.GetFormOptionsAsync());
            return View(model);
        }

        var currentUserId = currentUserContext.UserId!;
        try
        {
            await adminUserService.SendInvitationAsync(new SendAdminUserInvitationInput(
                model.Email,
                model.FullName,
                model.RoleId,
                currentUserId,
                model.HasAccessToAllSpaces,
                model.SelectedSpaceIds ?? []));
        }
        catch (BusinessValidationException exception)
        {
            ModelState.AddModelError(exception.Field, exception.Message);
            ApplyFormOptions(model, await adminUserService.GetFormOptionsAsync());
            return View(model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Invitation/Cancel/{id}")]
    [Authorize(Policy = PermissionCatalog.Invitation.Cancel)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelInvitation(int id)
    {
        await adminUserService.CancelInvitationAsync(new CancelAdminUserInvitationInput(id));
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("Invitation/Resend/{id}")]
    [Authorize(Policy = PermissionCatalog.Invitation.Resend)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendInvitation(int id)
    {
        var currentUserId = currentUserContext.UserId!;
        await adminUserService.ResendInvitationAsync(new ResendAdminUserInvitationInput(id, currentUserId));
        return RedirectToAction(nameof(Index));
    }

    private static AdminUserEditViewModel ToEditViewModel(AdminUserEditDataDto data)
    {
        var model = new AdminUserEditViewModel
        {
            Id = data.Id,
            FullName = data.FullName,
            Email = data.Email,
            RoleId = data.RoleId,
            IsActive = data.IsActive,
            IsCurrentUser = data.IsCurrentUser,
            HasAccessToAllSpaces = data.HasAccessToAllSpaces,
            SelectedSpaceIds = data.SelectedSpaceIds,
            PreservedAssignmentCount = data.PreservedAssignmentCount
        };
        ApplyFormOptions(model, data.Options);

        return model;
    }

    private static void ApplyFormOptions(AdminUserEditViewModel model, AdminUserFormOptionsDto options)
    {
        model.CanGrantAllSpaces = options.CanGrantAllSpaces;
        model.Roles = options.Roles
            .Select(role => new AdminUserRoleOptionViewModel { Id = role.Id, Name = role.Name })
            .ToList();
        model.Spaces = BuildSpaceTree(options.Spaces, model.SelectedSpaceIds);
    }

    private static void ApplyFormOptions(AdminUserInviteViewModel model, AdminUserFormOptionsDto options)
    {
        model.CanGrantAllSpaces = options.CanGrantAllSpaces;
        model.Roles = options.Roles
            .Select(role => new AdminUserRoleOptionViewModel { Id = role.Id, Name = role.Name })
            .ToList();
        model.Spaces = BuildSpaceTree(options.Spaces, model.SelectedSpaceIds);
    }

    public static List<AdminUserSpaceOptionViewModel> BuildSpaceTree(
        IReadOnlyList<SpaceOptionDto> spaces,
        IReadOnlyCollection<int>? selectedIds)
    {
        var ids = spaces.Select(space => space.Id).ToHashSet();
        var parentById = spaces.ToDictionary(
            space => space.Id,
            space => SpaceTreePolicy.GetAncestorIds(space.Path)
                .Where(ids.Contains)
                .Select(id => (int?)id)
                .LastOrDefault());
        var childrenByParent = spaces
            .OrderBy(space => space.Name, StringComparer.CurrentCulture)
            .ToLookup(space => parentById[space.Id]);

        var result = new List<AdminUserSpaceOptionViewModel>(spaces.Count);
        void Visit(int? parentId, int depth)
        {
            foreach (var space in childrenByParent[parentId])
            {
                result.Add(new AdminUserSpaceOptionViewModel
                {
                    SpaceId = space.Id,
                    Name = space.Name,
                    NamePath = space.NamePath,
                    ParentId = parentId,
                    Depth = depth,
                    HasChildren = childrenByParent[space.Id].Any(),
                    Selected = selectedIds?.Contains(space.Id) ?? false
                });
                Visit(space.Id, depth + 1);
            }
        }
        Visit(null, 0);
        return result;
    }

    private static PagedResult<TOutput> MapPage<TInput, TOutput>(
        PagedResult<TInput> source,
        Func<TInput, TOutput> map)
        => new()
        {
            Items = source.Items.Select(map).ToList(),
            Total = source.Total,
            Page = source.Page,
            Size = source.Size
        };
}
