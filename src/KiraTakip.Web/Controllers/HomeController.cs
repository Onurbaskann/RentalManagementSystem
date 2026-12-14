using KiraTakip.Authorization;
using KiraTakip.Models.Dtos.Home;
using KiraTakip.Web.Authorization;
using KiraTakip.Models.Enums;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Home;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Diagnostics;

namespace KiraTakip.Web.Controllers;

[Authorize]
public class HomeController(
    IHomeDashboardService homeDashboardService,
    UserManager<ApplicationUser> userManager,
    ICurrentUserPermissionService permissionService) : Controller
{
    private const string SuperAdminDisplayName = "Sistem Yöneticisi";

    public async Task<IActionResult> Index()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Challenge();
        var currentUser = user!;

        if (currentUser.UserType == UserType.Tenant)
            return RedirectToAction(nameof(TenantPanelController.Index), "TenantPanel");

        var includePayment = await permissionService.HasModuleAccessAsync(PermissionCatalog.Payment.Module);
        var viewModel = await homeDashboardService.GetDashboardAsync(new GetHomeDashboardInput(includePayment));

        viewModel.UserName = currentUser.AdSoyad ?? currentUser.Email ?? "Kullanıcı";
        viewModel.UserRole = currentUser.IsSuperAdmin ? SuperAdminDisplayName
            : User.Claims.FirstOrDefault(claim => claim.Type == System.Security.Claims.ClaimTypes.Role)?.Value
            ?? "Kullanıcı";

        return View(viewModel);
    }

    [SkipPermissionScope]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
