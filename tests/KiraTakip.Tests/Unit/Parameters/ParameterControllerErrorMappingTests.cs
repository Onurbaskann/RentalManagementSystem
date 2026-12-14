using KiraTakip.Models.Common;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Store;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests;

public class ParameterControllerErrorMappingTests
{
    private sealed class ThrowingStoreService(BusinessValidationException exception) : IStoreService
    {
        public UpdateStoreInput? UpdateInput { get; private set; }

        public Task<PagedResult<StoreListItemDto>> GetPagedListAsync(TableQuery query) => throw new NotSupportedException();
        public Task<StoreDetailDto?> GetDetailAsync(GetStoreDetailInput input) => Task.FromResult<StoreDetailDto?>(new StoreDetailDto { Id = input.StoreId });
        public Task<int> CreateAsync(CreateStoreInput input) => throw exception;
        public Task UpdateAsync(UpdateStoreInput input)
        {
            UpdateInput = input;
            throw exception;
        }
        public Task<bool> ToggleStatusAsync(ToggleStoreStatusInput input) => throw new NotSupportedException();
        public Task ReplaceAccountAsync(CreateStoreAccountVersionInput input) => throw exception;
        public Task DeactivateAccountAsync(DeactivateStoreAccountInput input) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ReplaceAccount_ServiceFieldError_LandsOnMatchingFormField()
    {
        var controller = new AdminStoreController(new ThrowingStoreService(
            new BusinessValidationException("MerchantUser", "Merchant kullanıcı zorunludur.", "StoreAccount.MerchantUserRequired")));

        var result = await controller.ReplaceAccount(5, new StoreAccountFormViewModel { StoreId = 5, MerchantPassword = "x" });

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.TryGetValue("MerchantUser", out var entry));
        Assert.Equal("Merchant kullanıcı zorunludur.", entry!.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task StoreCreate_ServiceFieldError_LandsOnNameField()
    {
        var controller = new AdminStoreController(new ThrowingStoreService(
            new BusinessValidationException("Name", "Ad en az bir harf veya rakam içermelidir.", "Store.NameProducesEmptyCode")));

        var result = await controller.Create(new StoreFormViewModel { Name = "***" });

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey("Name"));
    }

    [Fact]
    public async Task StoreEdit_ForwardsRouteStoreIdAndKeepsNameFieldError()
    {
        const int storeId = 5;
        var service = new ThrowingStoreService(
            new BusinessValidationException("Name", "Ad en az bir harf veya rakam içermelidir.", "Store.NameProducesEmptyCode"));
        var controller = new AdminStoreController(service);

        var result = await controller.Edit(storeId, new StoreFormViewModel { Id = storeId, Name = "***", IsActive = true });

        Assert.IsType<ViewResult>(result);
        Assert.Equal(new UpdateStoreInput(storeId, "***", null, true), service.UpdateInput);
        Assert.True(controller.ModelState.ContainsKey("Name"));
    }
}
