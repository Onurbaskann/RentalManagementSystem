using KiraTakip.Authorization;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Web.Feedback;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Web.Controllers;

[Authorize]
public class PreAllocationController(
    IPreAllocationService preAllocationService,
    ISpaceService spaceService,
    ITenantService tenantService) : Controller
{

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.PreAllocation.Module)]
    public async Task<IActionResult> Index([FromQuery] TableQuery query, int? spaceRootId)
    {
        PreAllocationDisplayStatus? status = Enum.TryParse<PreAllocationDisplayStatus>(query.Status, true, out var parsed)
            && Enum.IsDefined(parsed)
                ? parsed
                : null;

        var filter = new PreAllocationFilter(status, query.TenantId, spaceRootId);
        var page = await preAllocationService.GetPageAsync(new GetPreAllocationsPageInput(query, filter));

        return View(new PreAllocationIndexViewModel
        {
            Page = page,
            Query = query,
            Status = status,
            SpaceRootId = spaceRootId,
            Roots = await spaceService.GetRootsAsync(),
            Tenants = await tenantService.GetAllAsync()
        });
    }

    [HttpGet]
    [Authorize(Policy = PermissionCatalog.PreAllocation.Module)]
    public async Task<IActionResult> Create(int? spaceId)
    {
        var model = new CreatePreAllocationViewModel();
        await PopulateOptionsAsync(model);

        if (spaceId.HasValue && model.Spaces.Any(space => space.Id == spaceId.Value))
        {
            model.SpaceId = spaceId.Value;
            model.SpaceLocked = true;
        }

        return View(model);
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.PreAllocation.Create)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreatePreAllocationViewModel model)
    {
        if (ModelState.IsValid)
        {
            try
            {
                await preAllocationService.CreateAsync(new CreatePreAllocationInput(
                    model.SpaceId,
                    model.TenantId,
                    model.StartDate!.Value,
                    model.EndDate!.Value,
                    model.HoldUntil!.Value));

                TempData[FeedbackTempDataKeys.SuccessMessage] = "Ön tahsis oluşturuldu.";
                return RedirectToAction(nameof(Index));
            }
            catch (BusinessValidationException exception)
            {
                ModelState.AddModelError(exception.Field, exception.Message);
            }
            catch (BusinessException exception)
            {
                ModelState.AddModelError(string.Empty, exception.Message);
            }
        }

        await PopulateOptionsAsync(model);
        return View(model);
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.PreAllocation.Extend)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Extend(int id, DateTime? newHoldUntil)
    {
        if (newHoldUntil is null)
            throw new BusinessException("Yeni tutma süresi zorunludur.");

        await preAllocationService.ExtendAsync(new ExtendPreAllocationInput(id, newHoldUntil.Value));
        TempData[FeedbackTempDataKeys.SuccessMessage] = "Tutma süresi uzatıldı.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [Authorize(Policy = PermissionCatalog.PreAllocation.Cancel)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string? reason)
    {
        await preAllocationService.CancelAsync(new CancelPreAllocationInput(id, reason));
        TempData[FeedbackTempDataKeys.SuccessMessage] = "Ön tahsis iptal edildi.";
        return RedirectToAction(nameof(Index));
    }

    private async Task PopulateOptionsAsync(CreatePreAllocationViewModel model)
    {
        model.Spaces = await preAllocationService.GetCreatableSpacesAsync();
        model.Tenants = await tenantService.GetAllAsync();
    }
}
