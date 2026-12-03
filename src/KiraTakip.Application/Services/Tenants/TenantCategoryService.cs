using KiraTakip.Domain.Common;
using KiraTakip.Data;
using KiraTakip.Domain.Tenants;
using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Repositories.Interfaces.Catalog;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Models.Dtos.TenantCategory;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Tenants;

public class TenantCategoryService(
    ICategoryRepository categoryRepository,
    IUnitOfWork uow,
    IBusinessClock clock) : ITenantCategoryService
{
    private const CategoryType Type = CategoryType.Tenant;

    public Task<List<CategoryListItemDto>> GetTenantCategoriesAsync()
        => categoryRepository.GetListByTipiAsync(Type);

    public Task<PagedResult<CategoryListItemDto>> GetTenantCategoriesPagedAsync(TableQuery query)
        => categoryRepository.GetPagedListByTypeAsync(Type, query);

    public async Task<int> GetNextOrderAsync()
        => (await categoryRepository.GetMaxSiraByTipiAsync(Type)) + 1;

    public async Task<CategoryListItemDto?> GetByIdAsync(GetTenantCategoryByIdInput input)
    {
        var e = await categoryRepository.GetByIdAndTipiAsync(input.Id, Type);
        if (e == null) return null;

        return new CategoryListItemDto
        {
            Id = e.Id,
            Type = e.Type,
            Name = e.Name,
            Code = e.Code,
            Order = e.Order,
            IsActive = e.IsActive
        };
    }

    public async Task CreateAsync(CreateTenantCategoryInput input)
    {
        ValidateInput(input.Name, input.Order);
        var kod = CodeSlugger.ToRequiredCode(
            input.Name,
            TenantCategoryInputRules.CodeMaxLength,
            nameof(input.Name),
            "TenantCategory.NameProducesEmptyCode");
        Guard.InvalidField(
            await categoryRepository.KodExistsByTipiAsync(Type, kod),
            nameof(input.Name),
            FieldRules.NameProducesExistingCodeMessage);

        var entity = new Category
        {
            Type = Type,
            Name = input.Name,
            Code = kod,
            Order = input.Order,
            IsActive = input.IsActive,
            CreatedAt = clock.Now
        };

        await categoryRepository.AddAsync(entity);
        await uow.SaveChangesAsync();
    }

    public async Task UpdateAsync(EditTenantCategoryInput input)
    {
        var entity = Guard.NotFound(
            await categoryRepository.GetByIdAndTipiAsync(input.Id, Type),
            "Kiracı kategorisi bulunamadı.");

        ValidateInput(input.Name, input.Order);
        var kod = CodeSlugger.ToRequiredCode(
            input.Name,
            TenantCategoryInputRules.CodeMaxLength,
            nameof(input.Name),
            "TenantCategory.NameProducesEmptyCode");
        Guard.InvalidField(
            await categoryRepository.KodExistsByTipiAsync(Type, kod, input.Id),
            nameof(input.Name),
            FieldRules.NameProducesExistingCodeMessage);

        entity.Name = input.Name;
        entity.Code = kod;
        entity.Order = input.Order;
        entity.IsActive = input.IsActive;

        await uow.SaveChangesAsync();
    }

    private static void ValidateInput(string? name, int order)
    {
        Guard.InvalidField(
            !TenantCategoryInputRules.IsNameProvided(name),
            "Name",
            "Ad zorunludur.",
            "TenantCategory.NameRequired");
        Guard.InvalidField(
            !TenantCategoryInputRules.IsNameWithinLimit(name),
            "Name",
            $"Ad en fazla {TenantCategoryInputRules.NameMaxLength} karakter olabilir.",
            "TenantCategory.NameTooLong");
        Guard.InvalidField(
            !TenantCategoryInputRules.IsValidOrder(order),
            "Order",
            $"Sıra en az {TenantCategoryInputRules.OrderMin} olmalıdır.",
            "TenantCategory.OrderTooSmall");
    }

    public async Task<bool> ToggleStatusAsync(ToggleTenantCategoryStatusInput input)
    {
        var entity = Guard.NotFound(
            await categoryRepository.GetByIdAndTipiAsync(input.Id, Type),
            "Kiracı kategorisi bulunamadı.");

        entity.IsActive = !entity.IsActive;
        await uow.SaveChangesAsync();

        return entity.IsActive;
    }
}
