using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.DocumentType;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class AdminDocumentTypeControllerTests
{
    private const int Id = 31;

    [Fact]
    public async Task Edit_ValidPost_ForwardsInputWithoutReadingRecord()
    {
        var service = new RecordingDocumentTypeService();
        var controller = new AdminDocumentTypeController(service);
        var model = PostedModel();

        var result = await controller.Edit(Id, model);

        Assert.Equal(nameof(AdminDocumentTypeController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal(new EditInput(Id, model.Name, model.Description, model.TargetEntity, model.ApplicableTenantType, model.Required,
            model.AllowedExtensions, model.MaxSizeMb, model.SortOrder, model.IsActive), service.UpdateInput);
        Assert.Equal(new[] { "update" }, service.Calls);
    }

    [Fact]
    public async Task Edit_RouteAndFormIdMismatch_ReturnsBadRequestWithoutServiceCall()
    {
        var service = new RecordingDocumentTypeService();
        var controller = new AdminDocumentTypeController(service);

        Assert.IsType<BadRequestResult>(await controller.Edit(Id + 1, PostedModel()));
        Assert.Empty(service.Calls);
    }

    [Fact]
    public async Task Edit_HtmlPost_ServiceNotFound_Returns404WithoutReadingRecord()
    {
        var service = new RecordingDocumentTypeService { UpdateError = new BusinessException("Kayıt bulunamadı.", ErrorType.NotFound) };
        var controller = new AdminDocumentTypeController(service)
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
        var service = new RecordingDocumentTypeService { UpdateError = conflict };
        var controller = new AdminDocumentTypeController(service);

        Assert.Same(conflict, await Assert.ThrowsAsync<BusinessException>(() => controller.Edit(Id, PostedModel())));
        Assert.Equal(new[] { "update" }, service.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Edit_Redisplay_UsesStoredLockedValuesAndKeepsFieldErrors(bool hasServiceError)
    {
        var model = PostedModel();
        var service = new RecordingDocumentTypeService();
        var controller = new AdminDocumentTypeController(service);
        controller.ModelState.SetModelValue(nameof(model.IsSystem), false, "false");
        controller.ModelState.SetModelValue(nameof(model.TargetEntity), model.TargetEntity, model.TargetEntity.ToString());
        controller.ModelState.MarkFieldValid(nameof(model.IsSystem));
        controller.ModelState.MarkFieldValid(nameof(model.TargetEntity));

        const string error = "Alan hatası.";
        if (hasServiceError)
        {
            service.UpdateError = new BusinessValidationException(nameof(model.TargetEntity), error);
        }
        else
        {
            controller.ModelState.AddModelError(nameof(model.IsSystem), "Sistem alanı hatası.");
            controller.ModelState.AddModelError(nameof(model.TargetEntity), error);
        }

        var result = await controller.Edit(Id, model);

        Assert.Same(model, Assert.IsType<ViewResult>(result).Model);
        Assert.Equal(hasServiceError ? new[] { "update", "read" } : new[] { "read" }, service.Calls);
        Assert.True(model.IsSystem);
        Assert.Equal(DocumentOwnerType.Tenant, model.TargetEntity);
        Assert.Equal(bool.TrueString, controller.ModelState[nameof(model.IsSystem)]!.AttemptedValue);
        Assert.Equal(model.TargetEntity.ToString(), controller.ModelState[nameof(model.TargetEntity)]!.AttemptedValue);
        Assert.Equal(error, Assert.Single(controller.ModelState[nameof(model.TargetEntity)]!.Errors).ErrorMessage);
        if (!hasServiceError)
            Assert.Equal("Sistem alanı hatası.", Assert.Single(controller.ModelState[nameof(model.IsSystem)]!.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Edit_RedisplayWithoutRecord_Returns404(bool hasServiceError)
    {
        var model = PostedModel();
        var service = new RecordingDocumentTypeService { Record = null };
        var controller = new AdminDocumentTypeController(service);
        if (hasServiceError)
            service.UpdateError = new BusinessValidationException(nameof(model.Name), "Alan hatası.");
        else
            controller.ModelState.AddModelError(nameof(model.Name), "Alan hatası.");

        Assert.IsType<NotFoundResult>(await controller.Edit(Id, model));
        Assert.Equal(hasServiceError ? new[] { "update", "read" } : new[] { "read" }, service.Calls);
    }

    [Fact]
    public async Task ToggleAndDelete_ForwardWithoutReadingRecord()
    {
        var service = new RecordingDocumentTypeService();
        var controller = new AdminDocumentTypeController(service);

        Assert.IsType<RedirectToActionResult>(await controller.ToggleStatus(Id));
        Assert.IsType<RedirectToActionResult>(await controller.Delete(Id));
        Assert.Equal(new[] { "toggle", "delete" }, service.Calls);
    }

    [Fact]
    public async Task ToggleAndDelete_ServiceNotFound_Return404WithoutReadingRecord()
    {
        var service = new RecordingDocumentTypeService
        {
            MutationError = new BusinessException("Belge türü bulunamadı.", ErrorType.NotFound)
        };
        var controller = new AdminDocumentTypeController(service);

        Assert.IsType<NotFoundResult>(await controller.ToggleStatus(Id));
        Assert.IsType<NotFoundResult>(await controller.Delete(Id));
        Assert.Equal(new[] { "toggle", "delete" }, service.Calls);
    }

    private static DocumentTypeFormViewModel PostedModel() => new()
    {
        Id = Id,
        Name = "Test belge tipi",
        TargetEntity = DocumentOwnerType.Payment,
        AllowedExtensions = "pdf",
        MaxSizeMb = 5,
        SortOrder = 7,
        IsActive = true
    };

    private sealed class RecordingDocumentTypeService : IDocumentTypeService
    {
        public DocumentTypeDto? Record { get; init; } =
            new(Id, "Sistem belgesi", null, DocumentOwnerType.Tenant, false, "pdf", 5, 1, true, true, DocumentTenantScope.Hepsi);
        public BusinessException? UpdateError { get; set; }
        public BusinessException? MutationError { get; init; }
        public EditInput? UpdateInput { get; private set; }
        public List<string> Calls { get; } = [];

        public Task<DocumentTypeDto?> GetByIdAsync(GetDocumentTypeByIdInput input)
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

        public Task<PagedResult<DocumentTypeDto>> GetPagedListAsync(TableQuery query) => throw new NotSupportedException();
        public Task<int> GetMaxSortOrderAsync() => throw new NotSupportedException();
        public Task CreateAsync(CreateInput input) => throw new NotSupportedException();
        public Task<bool> ToggleStatusAsync(ToggleDocumentTypeStatusInput input)
        {
            Calls.Add("toggle");
            return MutationError is { } error ? Task.FromException<bool>(error) : Task.FromResult(true);
        }

        public Task DeleteAsync(DeleteDocumentTypeInput input)
        {
            Calls.Add("delete");
            return MutationError is { } error ? Task.FromException(error) : Task.CompletedTask;
        }
    }
}
