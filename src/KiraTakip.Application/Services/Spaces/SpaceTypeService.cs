using KiraTakip.Domain.Common;
using KiraTakip.Domain.Spaces;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Spaces;

namespace KiraTakip.Services.Spaces;

public class SpaceTypeService(
    ISpaceTypeRepository spaceTypeRepository,
    ISpaceAttributeRepository attributeRepository,
    ISpaceRepository spaceRepository,
    IUnitOfWork uow) : ISpaceTypeService
{
    private const string CodeField = "Code";
    private const string NameField = "Name";
    private const string DefaultAttributesField = "DefaultAttributeIds";

    public async Task<List<SpaceTypeDto>> GetListAsync()
    {
        var defaults = await spaceTypeRepository.GetDefaultAttributeIdsAsync();
        return (await spaceTypeRepository.GetAllOrderedAsync())
            .Select(t => new SpaceTypeDto(
                t.Id, t.Code, t.Name, t.SortOrder, t.DefaultUsage, t.IsActive,
                defaults.TryGetValue(t.Id, out var ids) ? ids : []))
            .ToList();
    }

    public Task<int> CreateAsync(SpaceTypeInput input)
        => uow.ExecuteInTransactionAsync(async _ =>
        {
            var (code, name) = await ValidateAsync(input, null);
            var entity = new SpaceType
            {
                Code = code,
                Name = name,
                SortOrder = input.SortOrder,
                DefaultUsage = input.DefaultUsage
            };
            await spaceTypeRepository.AddAsync(entity);
            await uow.SaveChangesAsync();
            await SyncDefaultsAsync(entity.Id, input.DefaultAttributeIds);
            await uow.SaveChangesAsync();
            return entity.Id;
        });

    public Task UpdateAsync(UpdateSpaceTypeInput input)
        => uow.ExecuteInTransactionAsync(async _ =>
        {
            var entity = Guard.NotFound(await spaceTypeRepository.GetByIdAsync(input.Id), "Alan türü bulunamadı.");
            var (code, name) = await ValidateAsync(input.Values, input.Id);
            entity.Code = code;
            entity.Name = name;
            entity.SortOrder = input.Values.SortOrder;
            entity.DefaultUsage = input.Values.DefaultUsage;
            await SyncDefaultsAsync(input.Id, input.Values.DefaultAttributeIds);
            await uow.SaveChangesAsync();
        });

    public async Task<bool> ToggleStatusAsync(ToggleSpaceTypeStatusInput input)
    {
        var entity = Guard.NotFound(await spaceTypeRepository.GetByIdAsync(input.Id), "Alan türü bulunamadı.");
        entity.IsActive = !entity.IsActive;
        await uow.SaveChangesAsync();
        return entity.IsActive;
    }

    public Task<SpaceTypeDeleteResult> DeleteAsync(DeleteSpaceTypeInput input)
        => uow.ExecuteInTransactionAsync(async _ =>
        {
            var entity = Guard.NotFound(await spaceTypeRepository.GetByIdAsync(input.Id), "Alan türü bulunamadı.");
            if (await spaceRepository.IsSpaceTypeUsedAsync(input.Id))
            {
                entity.IsActive = false;
                await uow.SaveChangesAsync();
                return SpaceTypeDeleteResult.Deactivated;
            }

            foreach (var item in await spaceTypeRepository.GetDefaultsAsync(input.Id))
            {
                item.IsDeleted = true;
                item.IsActive = false;
            }
            entity.IsDeleted = true;
            entity.IsActive = false;
            await uow.SaveChangesAsync();
            return SpaceTypeDeleteResult.Deleted;
        });

    private async Task<(string Code, string Name)> ValidateAsync(SpaceTypeInput input, int? excludeId)
    {
        Guard.InvalidField(!FieldRules.IsDefinedEnum(input.DefaultUsage), nameof(input.DefaultUsage),
            "Varsayılan kullanım türü geçersiz.", "SpaceType.InvalidDefaultUsage");

        var code = input.Code?.Trim() ?? string.Empty;
        var name = input.Name?.Trim() ?? string.Empty;
        Guard.InvalidField(code.Length is 0 or > SpaceTypeInputRules.CodeMaxLength, CodeField, $"Kod zorunludur ve en fazla {SpaceTypeInputRules.CodeMaxLength} karakter olabilir.");
        Guard.InvalidField(name.Length is 0 or > SpaceTypeInputRules.NameMaxLength, NameField, $"Ad zorunludur ve en fazla {SpaceTypeInputRules.NameMaxLength} karakter olabilir.");
        Guard.InvalidField(
            await spaceTypeRepository.CodeExistsAsync(code, excludeId),
            CodeField,
            "Bu kod zaten kullanılıyor.",
            "SpaceType.CodeExists");
        return (code, name);
    }

    private async Task SyncDefaultsAsync(int spaceTypeId, IReadOnlyList<int>? attributeIds)
    {
        var wanted = (attributeIds ?? []).Distinct().ToList();
        var definitions = await attributeRepository.GetByIdsAsync(wanted);
        Guard.InvalidField(
            definitions.Count != wanted.Count,
            DefaultAttributesField,
            "Seçilen özelliklerden biri bulunamadı.");

        var existing = await spaceTypeRepository.GetDefaultsAsync(spaceTypeId);
        foreach (var item in existing.Where(e => !wanted.Contains(e.AttributeDefinitionId)))
        {
            item.IsDeleted = true;
            item.IsActive = false;
        }
        foreach (var attributeId in wanted.Where(w => existing.All(e => e.AttributeDefinitionId != w)))
            spaceTypeRepository.AddDefault(new SpaceTypeDefaultAttribute
            {
                SpaceTypeId = spaceTypeId,
                AttributeDefinitionId = attributeId
            });
    }
}
