using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.ChargeType;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class AdminChargeTypeControllerTests
{
    private const int Id = 31;

    [Fact]
    public async Task Edit_ValidPost_ForwardsInputWithoutReadingRecord()
    {
        var service = new RecordingChargeTypeService();
        var controller = new AdminChargeTypeController(service);
        var model = PostedModel();

        var result = await controller.Edit(Id, model);

        Assert.Equal(nameof(AdminChargeTypeController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal(new EditInput(Id, model.Name, model.Behavior, model.SortOrder, model.IsActive), service.UpdateInput);
        Assert.Equal(new[] { "update" }, service.Calls);
    }

    [Fact]
    public async Task Edit_RouteAndFormIdMismatch_ReturnsBadRequestWithoutServiceCall()
    {
        var service = new RecordingChargeTypeService();
        var controller = new AdminChargeTypeController(service);

        Assert.IsType<BadRequestResult>(await controller.Edit(Id + 1, PostedModel()));
        Assert.Empty(service.Calls);
    }

    [Fact]
    public async Task Edit_HtmlPost_ServiceNotFound_Returns404WithoutReadingRecord()
    {
        var service = new RecordingChargeTypeService { UpdateError = new BusinessException("Kayıt bulunamadı.", ErrorType.NotFound) };
        var controller = new AdminChargeTypeController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controller.Request.Headers.Accept = "text/html";

        Assert.IsType<NotFoundResult>(await controller.Edit(Id, PostedModel()));
        Assert.Equal(new[] { "update" }, service.Calls);
    }

    [Fact]
    public async Task Edit_ServiceConflict_PropagatesWithoutReadingRecord()
    {
        var conflict = new BusinessException("Çakışma.", ErrorType.Conflict);
        var service = new RecordingChargeTypeService { UpdateError = conflict };
        var controller = new AdminChargeTypeController(service);

        Assert.Same(conflict, await Assert.ThrowsAsync<BusinessException>(() => controller.Edit(Id, PostedModel())));
        Assert.Equal(new[] { "update" }, service.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Edit_Redisplay_UsesStoredLockedValuesAndKeepsFieldErrors(bool hasServiceError)
    {
        var model = PostedModel();
        var service = new RecordingChargeTypeService();
        var controller = new AdminChargeTypeController(service);
        controller.ModelState.SetModelValue(nameof(model.IsSystem), false, "false");
        controller.ModelState.SetModelValue(nameof(model.Behavior), model.Behavior, model.Behavior.ToString());
        controller.ModelState.MarkFieldValid(nameof(model.IsSystem));
        controller.ModelState.MarkFieldValid(nameof(model.Behavior));

        const string error = "Alan hatası.";
        if (hasServiceError)
        {
            service.UpdateError = new BusinessValidationException(nameof(model.Behavior), error);
        }
        else
        {
            controller.ModelState.AddModelError(nameof(model.IsSystem), "Sistem alanı hatası.");
            controller.ModelState.AddModelError(nameof(model.Behavior), error);
        }

        var result = await controller.Edit(Id, model);

        Assert.Same(model, Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(hasServiceError ? new[] { "update", "read" } : new[] { "read" }, service.Calls);
        Assert.True(model.IsSystem);
        Assert.Equal(ChargeTypeBehavior.MonthlyFixed, model.Behavior);
        Assert.Equal(bool.TrueString, controller.ModelState[nameof(model.IsSystem)]!.AttemptedValue);
        Assert.Equal(model.Behavior.ToString(), controller.ModelState[nameof(model.Behavior)]!.AttemptedValue);
        Assert.Equal(error, Assert.Single(controller.ModelState[nameof(model.Behavior)]!.Errors).ErrorMessage);
        if (!hasServiceError)
            Assert.Equal("Sistem alanı hatası.", Assert.Single(controller.ModelState[nameof(model.IsSystem)]!.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Edit_RedisplayWithoutRecord_Returns404(bool hasServiceError)
    {
        var model = PostedModel();
        var service = new RecordingChargeTypeService { Record = null };
        var controller = new AdminChargeTypeController(service);
        if (hasServiceError)
            service.UpdateError = new BusinessValidationException(nameof(model.Name), "Alan hatası.");
        else
            controller.ModelState.AddModelError(nameof(model.Name), "Alan hatası.");

        Assert.IsType<NotFoundResult>(await controller.Edit(Id, model));
        Assert.Equal(hasServiceError ? new[] { "update", "read" } : new[] { "read" }, service.Calls);
    }

    [Fact]
    public async Task ChangeSortOrder_ForwardsRouteIdAndNewSortOrderInInput()
    {
        const int newSortOrder = 9;
        var service = new RecordingChargeTypeService();
        var controller = new AdminChargeTypeController(service);

        var result = await controller.ChangeSortOrder(Id, newSortOrder);

        Assert.Equal(nameof(AdminChargeTypeController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal(new ChangeChargeTypeSortOrderInput(Id, newSortOrder), service.SortOrderInput);
    }

    [Fact]
    public async Task ToggleStatus_ForwardsWithoutReadingRecord()
    {
        var service = new RecordingChargeTypeService();

        var result = await new AdminChargeTypeController(service).ToggleStatus(Id);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(new[] { "toggle" }, service.Calls);
    }

    [Fact]
    public async Task ToggleAndSort_ServiceNotFound_Return404WithoutReadingRecord()
    {
        var service = new RecordingChargeTypeService
        {
            MutationError = new BusinessException("Kayıt bulunamadı.", ErrorType.NotFound)
        };
        var controller = new AdminChargeTypeController(service);

        Assert.IsType<NotFoundResult>(await controller.ToggleStatus(Id));
        Assert.IsType<NotFoundResult>(await controller.ChangeSortOrder(Id, 3));
        Assert.Equal(new[] { "toggle", "sort" }, service.Calls);
    }

    private static ChargeTypeFormViewModel PostedModel() => new()
    {
        Id = Id,
        Name = "Test borç tipi",
        Behavior = ChargeTypeBehavior.UserManual,
        SortOrder = 7,
        IsActive = true
    };

    private sealed class RecordingChargeTypeService : IChargeTypeService
    {
        public ChargeTypeEditDto? Record { get; init; } = new(Id, "Sistem tipi", ChargeTypeBehavior.MonthlyFixed, 1, true, true);
        public BusinessException? UpdateError { get; set; }
        public BusinessException? MutationError { get; init; }
        public EditInput? UpdateInput { get; private set; }
        public List<string> Calls { get; } = [];

        public Task<ChargeTypeEditDto?> GetByIdAsync(GetChargeTypeByIdInput input)
        {
            Calls.Add("read");
            return Task.FromResult(Record);
        }

        public Task UpdateAsync(EditInput input)
        {
            Calls.Add("update");
            UpdateInput = input;
            return UpdateError is { } error ? Task.FromException(error) : Task.CompletedTask;
        }

        public Task<List<ChargeTypeListItemDto>> GetListAsync() => throw new NotSupportedException();
        public Task<PagedResult<ChargeTypeListItemDto>> GetPagedListAsync(TableQuery query) => throw new NotSupportedException();
        public Task<int> GetNextSortOrderAsync() => throw new NotSupportedException();
        public Task<int> CreateAsync(CreateInput input) => throw new NotSupportedException();
        public Task<bool> ToggleStatusAsync(ToggleChargeTypeStatusInput input)
        {
            Calls.Add("toggle");
            return MutationError is { } error ? Task.FromException<bool>(error) : Task.FromResult(true);
        }

        public ChangeChargeTypeSortOrderInput? SortOrderInput { get; private set; }

        public Task ChangeSortOrderAsync(ChangeChargeTypeSortOrderInput input)
        {
            Calls.Add("sort");
            SortOrderInput = input;
            return MutationError is { } error ? Task.FromException(error) : Task.CompletedTask;
        }
    }
}
