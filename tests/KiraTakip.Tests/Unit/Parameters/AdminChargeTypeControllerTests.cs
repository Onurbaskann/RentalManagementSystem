using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.ChargeType;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class AdminChargeTypeControllerTests
{
    [Fact]
    public async Task Edit_ForwardsRouteIdInUpdateInput()
    {
        const int chargeTypeId = 31;
        var service = new RecordingChargeTypeService(chargeTypeId);
        var controller = new AdminChargeTypeController(service);
        var model = new ChargeTypeFormViewModel
        {
            Id = chargeTypeId,
            Name = "Test borç tipi",
            Behavior = ChargeTypeBehavior.UserManual,
            SortOrder = 7,
            IsActive = true
        };

        var result = await controller.Edit(chargeTypeId, model);

        Assert.Equal(nameof(AdminChargeTypeController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal(new EditInput(chargeTypeId, model.Name, model.Behavior, model.SortOrder, model.IsActive),
            service.UpdateInput);
    }

    [Fact]
    public async Task ChangeSortOrder_ForwardsRouteIdAndNewSortOrderInInput()
    {
        const int chargeTypeId = 32;
        const int newSortOrder = 9;
        var service = new RecordingChargeTypeService(chargeTypeId);
        var controller = new AdminChargeTypeController(service);

        var result = await controller.ChangeSortOrder(chargeTypeId, newSortOrder);

        Assert.Equal(nameof(AdminChargeTypeController.Index), Assert.IsType<RedirectToActionResult>(result).ActionName);
        Assert.Equal(new ChangeChargeTypeSortOrderInput(chargeTypeId, newSortOrder), service.SortOrderInput);
    }

    private sealed class RecordingChargeTypeService(int chargeTypeId) : IChargeTypeService
    {
        public EditInput? UpdateInput { get; private set; }
        public ChangeChargeTypeSortOrderInput? SortOrderInput { get; private set; }

        public Task<ChargeType?> GetByIdAsync(GetChargeTypeByIdInput input) =>
            Task.FromResult<ChargeType?>(input.ChargeTypeId == chargeTypeId ? new ChargeType { Id = chargeTypeId } : null);

        public Task UpdateAsync(EditInput input)
        {
            UpdateInput = input;
            return Task.CompletedTask;
        }

        public Task ChangeSortOrderAsync(ChangeChargeTypeSortOrderInput input)
        {
            SortOrderInput = input;
            return Task.CompletedTask;
        }

        public Task<List<ChargeTypeListItemDto>> GetListAsync() => throw new NotSupportedException();
        public Task<PagedResult<ChargeTypeListItemDto>> GetPagedListAsync(TableQuery query) => throw new NotSupportedException();
        public Task<int> GetNextSortOrderAsync() => throw new NotSupportedException();
        public Task<int> CreateAsync(CreateInput input) => throw new NotSupportedException();
        public Task<bool> ToggleStatusAsync(ToggleChargeTypeStatusInput input) => throw new NotSupportedException();
    }
}
