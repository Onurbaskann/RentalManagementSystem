using KiraTakip.Web.Authorization;
using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Models.Dtos.Role;

namespace KiraTakip.Web.Controllers;

[Authorize(Policy = "TenantUser")]
[RequireKiraciId]
[Route("Tenant/Roles")]
public class TenantRoleController(
    IRoleService roleService) : Controller
{
    [HttpGet("")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.System.Role.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query)
    {
        var roles = await roleService.GetTenantRolesWithDetailsPagedAsync(query);
        ViewBag.Query = query;
        return View(roles);
    }

    [HttpGet("Create")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.System.Role.Module)]
    public IActionResult Create()
    {
        var model = new TenantRoleFormViewModel();
        PopulateTenantPermissions(model.Permissions, []);

        return View(model);
    }

    [HttpPost("Create")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.System.Role.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(TenantRoleFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            PopulateTenantPermissions(model.Permissions, model.SelectedPermissions);
            return View(model);
        }

        try
        {
            await roleService.CreateTenantRoleAsync(new CreateTenantRoleInput(
                model.Name,
                model.Description,
                model.SelectedPermissions));

            return RedirectToAction(nameof(Index));
        }
        catch (BusinessValidationException ex)
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            PopulateTenantPermissions(model.Permissions, model.SelectedPermissions);

            return View(model);
        }
    }

    [HttpGet("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.System.Role.Module)]
    public async Task<IActionResult> Edit(int id)
    {
        var role = await roleService.GetTenantRoleForEditAsync(new GetTenantRoleForEditInput(id));
        var model = new TenantRoleFormViewModel
        {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description,
            SelectedPermissions = role.SelectedPermissions
        };
        PopulateTenantPermissions(model.Permissions, role.SelectedPermissions);

        return View(model);
    }

    [HttpPost("Edit/{id}")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.System.Role.Edit)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, TenantRoleFormViewModel model)
    {
        model.Id = id;
        if (!ModelState.IsValid)
        {
            PopulateTenantPermissions(model.Permissions, model.SelectedPermissions);
            return View(model);
        }

        try
        {
            await roleService.UpdateTenantRoleAsync(new UpdateTenantRoleInput(
                id,
                model.Name,
                model.Description,
                model.SelectedPermissions));

            return RedirectToAction(nameof(Index));
        }
        catch (BusinessValidationException ex)
        {
            ModelState.AddModelError(ex.Field, ex.Message);
            PopulateTenantPermissions(model.Permissions, model.SelectedPermissions);

            return View(model);
        }
    }

    [HttpPost("Delete/{id}")]
    [Authorize(Policy = PermissionCatalog.TenantPortal.System.Role.Delete)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        await roleService.DeleteTenantRoleAsync(new DeleteTenantRoleInput(id));

        return RedirectToAction(nameof(Index));
    }

    private static void PopulateTenantPermissions(
        List<PermissionGroupViewModel> target,
        List<string> selected)
    {
        target.Clear();
        target.AddRange(
            PermissionCatalog.AllModules
                .Where(m => m.Path.StartsWith("Tenant."))
                .Select(m =>
                {
                    var items = new List<PermissionCheckboxViewModel>
                    {
                        new() { Value = m.Path, Label = m.AccessDisplayName, Selected = selected.Contains(m.Path) }
                    };
                    items.AddRange(m.ActionDefinitions.Select(action => new PermissionCheckboxViewModel
                    {
                        Value = action.Path,
                        Label = action.DisplayName,
                        Selected = selected.Contains(action.Path)
                    }));
                    return new PermissionGroupViewModel
                    {
                        GroupName = m.DisplayName,
                        ParentGroupName = m.ParentGroupDisplayName,
                        Permissions = items
                    };
                })
        );
    }

}
