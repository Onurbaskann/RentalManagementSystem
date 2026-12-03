using KiraTakip.Domain.Common;
using KiraTakip.Data;
using KiraTakip.Domain.Tenants;
using KiraTakip.Helpers;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Repositories.Interfaces.Catalog;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Models.Dtos.Sector;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Tenants;

public class SectorService(
    ICategoryRepository categoryRepository,
    IUnitOfWork uow,
    IBusinessClock clock) : ISectorService
{
    private const CategoryType Type = CategoryType.Sector;

    public Task<List<CategoryListItemDto>> GetSectorsAsync()
        => categoryRepository.GetListByTipiAsync(Type);

    public Task<PagedResult<CategoryListItemDto>> GetSectorsPagedAsync(TableQuery query)
        => categoryRepository.GetPagedListByTypeAsync(Type, query);

    public async Task<int> GetNextOrderAsync()
        => (await categoryRepository.GetMaxSiraByTipiAsync(Type)) + 1;

    public async Task<CategoryListItemDto?> GetByIdAsync(GetSectorByIdInput input)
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

    public async Task CreateAsync(CreateSectorInput input)
    {
        ValidateInput(input.Name, input.Order);
        var kod = CodeSlugger.ToRequiredCode(
            input.Name,
            SectorInputRules.CodeMaxLength,
            nameof(input.Name),
            "Sector.NameProducesEmptyCode");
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

    public async Task UpdateAsync(EditSectorInput input)
    {
        var entity = Guard.NotFound(
            await categoryRepository.GetByIdAndTipiAsync(input.Id, Type),
            "Sektör bulunamadı.");

        ValidateInput(input.Name, input.Order);
        var kod = CodeSlugger.ToRequiredCode(
            input.Name,
            SectorInputRules.CodeMaxLength,
            nameof(input.Name),
            "Sector.NameProducesEmptyCode");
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
            !SectorInputRules.IsNameProvided(name),
            "Name",
            "Ad zorunludur.",
            "Sector.NameRequired");
        Guard.InvalidField(
            !SectorInputRules.IsNameWithinLimit(name),
            "Name",
            $"Ad en fazla {SectorInputRules.NameMaxLength} karakter olabilir.",
            "Sector.NameTooLong");
        Guard.InvalidField(
            !SectorInputRules.IsValidOrder(order),
            "Order",
            $"Sıra en az {SectorInputRules.OrderMin} olmalıdır.",
            "Sector.OrderTooSmall");
    }

    public async Task<bool> ToggleStatusAsync(ToggleSectorStatusInput input)
    {
        var entity = Guard.NotFound(
            await categoryRepository.GetByIdAndTipiAsync(input.Id, Type),
            "Sektör bulunamadı.");

        entity.IsActive = !entity.IsActive;
        await uow.SaveChangesAsync();

        return entity.IsActive;
    }
}
