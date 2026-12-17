using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.RateSchedule;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class AdminRateMatrixControllerTests
{
    private const int Year = 2026;

    [Fact]
    public async Task UpdateLine_RejectsDifferentPostedYearBeforeCallingService()
    {
        var rates = new RecordingRateSchedule();
        var controller = new AdminRateController(rates, TestBusinessClock.Create());

        Assert.IsType<BadRequestResult>(await controller.UpdateLine(Year, new RateMatrixPostViewModel { Year = Year + 1 }));
        Assert.Null(rates.MatrixInput);
        Assert.Null(rates.SaveInput);
    }

    [Fact]
    public async Task UpdateLine_InvalidModelReloadsRouteYearAndShowsPostedValues()
    {
        var rates = new RecordingRateSchedule();
        var controller = new AdminRateController(rates, TestBusinessClock.Create());
        controller.ModelState.AddModelError("Cells[0].UnitValue", "Geçersiz fiyat.");

        var result = Assert.IsType<ViewResult>(await controller.UpdateLine(Year, PostedMatrix(-5m)));

        Assert.Equal(nameof(AdminRateController.Detail), result.ViewName);
        Assert.Equal(new GetRateMatrixInput(Year), rates.MatrixInput);
        Assert.Null(rates.SaveInput);
        var matrix = Assert.IsType<RateMatrixViewModel>(result.Model);
        Assert.Equal(-5m, Assert.Single(Assert.Single(matrix.Rows).Cells).UnitValue);
    }

    [Fact]
    public async Task UpdateLine_ValidModelSavesYearAndCellsInSameInput()
    {
        var rates = new RecordingRateSchedule();
        var controller = new AdminRateController(rates, TestBusinessClock.Create());

        var result = Assert.IsType<RedirectToActionResult>(await controller.UpdateLine(Year, PostedMatrix(25m)));

        Assert.Equal(nameof(AdminRateController.Detail), result.ActionName);
        Assert.Equal(Year, result.RouteValues!["year"]);
        var input = Assert.IsType<SaveRateMatrixInput>(rates.SaveInput);
        Assert.Equal(Year, input.Year);
        Assert.Equal(new SaveRateCellInput(3, 1, 2, CalculationMethod.Fixed, 25m, 0m), Assert.Single(input.Cells));
    }

    private static RateMatrixPostViewModel PostedMatrix(decimal value) => new()
    {
        Year = Year,
        Cells = [new RateMatrixCell
        {
            LineItemId = 3, TenantCategoryId = 1, ChargeTypeId = 2,
            CalculationMethod = CalculationMethod.Fixed, UnitValue = value, KdvRate = 0m
        }]
    };

    private sealed class RecordingRateSchedule : IRateScheduleService
    {
        public GetRateMatrixInput? MatrixInput { get; private set; }
        public SaveRateMatrixInput? SaveInput { get; private set; }

        public Task<RateMatrixDto?> GetMatrixAsync(GetRateMatrixInput input)
        {
            MatrixInput = input;
            return Task.FromResult<RateMatrixDto?>(new RateMatrixDto(input.Year, true, [],
                [new RateMatrixRowDto(1, "Kategori", [new RateMatrixCellDto(3, 1, 2, CalculationMethod.Fixed, 10m, 0m)])]));
        }

        public Task SaveMatrixAsync(SaveRateMatrixInput input)
        {
            SaveInput = input;
            return Task.CompletedTask;
        }

        public Task<List<RateYearSummaryDto>> GetYearSummariesAsync() => throw new NotSupportedException();
        public Task<PagedResult<RateYearSummaryDto>> GetYearSummariesPagedAsync(TableQuery query) => throw new NotSupportedException();
        public Task<List<int>> GetExistingYearsAsync() => throw new NotSupportedException();
        public Task CreateYearAsync(CreateRateYearInput input) => throw new NotSupportedException();
        public Task<bool> ToggleStatusAsync(ToggleRateYearStatusInput input) => throw new NotSupportedException();
    }
}
