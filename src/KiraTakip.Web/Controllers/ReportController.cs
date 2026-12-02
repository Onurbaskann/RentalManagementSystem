using KiraTakip.Authorization;
using KiraTakip.Web.Models.ViewModels;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Models.Dtos.Report;

namespace KiraTakip.Web.Controllers;

[Authorize(Policy = PermissionCatalog.Payment.Module)]
[Route("Report")]
public class ReportController(
    IReportService reportService,
    IBusinessClock clock) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(ReportQueryViewModel query)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var selectedYear = query.Year ?? clock.Today.Year;

        var report = await reportService.GetMonthlyCollectionReportAsync(
            new GetMonthlyCollectionReportInput(
                selectedYear,
                clock.Today,
                query.StoreId,
                query.ChargeTypeId,
                query.SpaceId));

        return View(report.ToViewModel());
    }
}
