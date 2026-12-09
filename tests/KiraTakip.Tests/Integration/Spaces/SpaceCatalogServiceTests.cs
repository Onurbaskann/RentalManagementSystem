using KiraTakip.Models.Entities;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.Spaces;

[Collection("Database collection")]
public class SpaceCatalogServiceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly SpaceTestServices _svc;
    private readonly string _uid = NewUid();

    public SpaceCatalogServiceTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _svc = new SpaceTestServices(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private Task<int> NewAttributeAsync(string suffix, AttributeDataType type, string? options = null)
        => _svc.Attributes.CreateAsync(new SpaceAttributeInput($"ZA{_uid}{suffix}", $"Ozellik {suffix}", type, options));

    private async Task<int> NewRootAsync()
    {
        var typeId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}"));
        return (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}R"))).Id;
    }

    [Fact]
    public async Task SpaceType_CreateAndUpdate_RejectUndefinedDefaultUsage_WithoutWriting()
    {
        var input = TypeInput($"ZT{_uid}");
        var invalid = input with { DefaultUsage = (SpaceUsage)99 };
        var create = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Types.CreateAsync(invalid));
        Assert.Equal("DefaultUsage", create.Field);
        Assert.False(await _ctx.SpaceTypes.AnyAsync(type => type.Code == input.Code));

        var id = await _svc.Types.CreateAsync(input);
        var update = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Types.UpdateAsync(new UpdateSpaceTypeInput(id, invalid)));
        Assert.Equal("SpaceType.InvalidDefaultUsage", update.Code);
        Assert.Equal(input.DefaultUsage, await _ctx.SpaceTypes.Where(type => type.Id == id).Select(type => type.DefaultUsage).SingleAsync());
    }

    [Fact]
    public async Task SpaceType_RejectsDuplicateCode_AndStoresDefaults()
    {
        var attributeId = await NewAttributeAsync("a", AttributeDataType.Text);
        var id = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}") with { DefaultAttributeIds = [attributeId] });

        await AssertBusinessErrorAsync(() => _svc.Types.CreateAsync(TypeInput($"ZT{_uid}")), "SpaceType.CodeExists");

        var listed = (await _svc.Types.GetListAsync()).Single(t => t.Id == id);
        Assert.Equal([attributeId], listed.DefaultAttributeIds);
        var suggestions = await _svc.Attributes.GetTypeSuggestionsAsync(new GetSpaceTypeAttributeSuggestionsInput(id));
        Assert.Single(suggestions);
    }

    [Fact]
    public async Task SpaceType_Delete_SoftDeletesWhenUnused_DeactivatesWhenUsed()
    {
        var unusedId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}u"));
        Assert.Equal(SpaceTypeDeleteResult.Deleted, await _svc.Types.DeleteAsync(new DeleteSpaceTypeInput(unusedId)));
        Assert.False(await _ctx.SpaceTypes.AnyAsync(t => t.Id == unusedId));

        var usedId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}x"));
        await _svc.Spaces.CreateAsync(Root(usedId, $"Z{_uid}R"));
        Assert.Equal(SpaceTypeDeleteResult.Deactivated, await _svc.Types.DeleteAsync(new DeleteSpaceTypeInput(usedId)));
        var used = await _ctx.SpaceTypes.SingleAsync(t => t.Id == usedId);
        Assert.False(used.IsActive);
        Assert.False(used.IsDeleted);

        Assert.True(await _svc.Types.ToggleStatusAsync(new ToggleSpaceTypeStatusInput(usedId)));
    }

    [Fact]
    public async Task SpaceType_Inactive_CannotBeUsedForNewSpace()
    {
        var typeId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}"));
        await _svc.Types.ToggleStatusAsync(new ToggleSpaceTypeStatusInput(typeId));

        await AssertBusinessErrorAsync(
            () => _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}R")),
            "Space.TypeInactive");
    }

    [Fact]
    public async Task Attribute_ValueValidation_ByDataType()
    {
        var rootId = await NewRootAsync();
        var list = await NewAttributeAsync("l", AttributeDataType.List, "Kuzey\nGuney");
        var number = await NewAttributeAsync("n", AttributeDataType.Number);
        var flag = await NewAttributeAsync("b", AttributeDataType.Boolean);
        var text = await NewAttributeAsync("t", AttributeDataType.Text);

        await Assert.ThrowsAnyAsync<Exception>(() => _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId, [new(list, "Dogu")])));
        await Assert.ThrowsAnyAsync<Exception>(() => _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId, [new(number, "abc")])));
        await Assert.ThrowsAnyAsync<Exception>(() => _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId, [new(flag, "belki")])));

        await _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId,
            [new(list, "Kuzey"), new(number, "12.5"), new(flag, "true"), new(text, "serbest")]));
        var saved = await _svc.Attributes.GetValuesAsync(new GetSpaceAttributeValuesInput(rootId));
        Assert.Equal(4, saved.Count);
        Assert.Equal("12.5", saved.Single(v => v.AttributeDefinitionId == number).Value);

        await _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId, [new(list, "Guney"), new(number, "")]));
        saved = await _svc.Attributes.GetValuesAsync(new GetSpaceAttributeValuesInput(rootId));
        Assert.Single(saved);
        Assert.Equal("Guney", saved[0].Value);
    }

    [Fact]
    public async Task Attribute_ListRequiresOptions_AndUsedAttributeCannotBeDeleted()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => NewAttributeAsync("l", AttributeDataType.List, "  "));

        var rootId = await NewRootAsync();
        var id = await NewAttributeAsync("t", AttributeDataType.Text);
        await _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId, [new(id, "x")]));

        await AssertBusinessErrorAsync(() => _svc.Attributes.DeleteAsync(new DeleteSpaceAttributeInput(id)), "SpaceAttribute.InUse");
        Assert.False(await _svc.Attributes.ToggleStatusAsync(new ToggleSpaceAttributeStatusInput(id)));
    }

    [Fact]
    public async Task Rate_UpsertsByKey_ValidatesValues_AndSoftDeletes()
    {
        var rootId = await NewRootAsync();
        var category = new Category { Type = CategoryType.Tenant, Name = $"K{_uid}", Code = $"ZK{_uid}", Order = 1 };
        var chargeType = new ChargeType { Name = $"B{_uid}", Code = $"ZB{_uid}", SortOrder = 1 };
        _ctx.AddRange(category, chargeType);
        await _ctx.SaveChangesAsync();

        var first = await _svc.Rates.SaveAsync(new(rootId, category.Id, chargeType.Id, CalculationMethod.M2, 25m, 20m));
        var second = await _svc.Rates.SaveAsync(new(rootId, category.Id, chargeType.Id, CalculationMethod.Fixed, 30m, 10m));
        Assert.Equal(first, second);
        var list = await _svc.Rates.GetListAsync(new GetSpaceRatesInput(rootId));
        Assert.Equal(30m, Assert.Single(list).UnitValue);

        await AssertBusinessErrorAsync(
            () => _svc.Rates.SaveAsync(new(rootId, category.Id, chargeType.Id, CalculationMethod.Fixed, -1m, 10m)),
            "SPACE_RATE_INVALID_VALUE");

        await _svc.Rates.DeleteAsync(new DeleteSpaceRateInput(rootId, first));
        Assert.Empty(await _svc.Rates.GetListAsync(new GetSpaceRatesInput(rootId)));
        Assert.True((await _ctx.SpaceRates.IgnoreQueryFilters().SingleAsync(r => r.Id == first)).IsDeleted);
    }

    private async Task<(int CategoryId, int ChargeTypeId)> NewRateKeysAsync()
    {
        var category = new Category { Type = CategoryType.Tenant, Name = $"K{_uid}", Code = $"ZK{_uid}", Order = 1 };
        var chargeType = new ChargeType { Name = $"B{_uid}", Code = $"ZB{_uid}", SortOrder = 1 };
        _ctx.AddRange(category, chargeType);
        await _ctx.SaveChangesAsync();
        return (category.Id, chargeType.Id);
    }

    [Fact]
    public async Task Rate_NullKdvOrUnitValue_IsRejectedWithFieldAndZeroKdvIsAccepted()
    {
        var rootId = await NewRootAsync();
        var (categoryId, chargeTypeId) = await NewRateKeysAsync();
        var valid = new SpaceRateInput(rootId, categoryId, chargeTypeId, CalculationMethod.Fixed, 10m, 20m);

        var kdv = await Assert.ThrowsAsync<KiraTakip.Infrastructure.Exceptions.BusinessValidationException>(
            () => _svc.Rates.SaveAsync(valid with { KdvRate = null }));
        Assert.Equal("KdvRate", kdv.Field);
        var value = await Assert.ThrowsAsync<KiraTakip.Infrastructure.Exceptions.BusinessValidationException>(
            () => _svc.Rates.SaveAsync(valid with { UnitValue = null }));
        Assert.Equal("UnitValue", value.Field);
        Assert.Empty(await _svc.Rates.GetListAsync(new GetSpaceRatesInput(rootId)));

        await _svc.Rates.SaveAsync(valid with { KdvRate = 0m });
        Assert.Equal(0m, Assert.Single(await _svc.Rates.GetListAsync(new GetSpaceRatesInput(rootId))).KdvRate);
    }

    [Fact]
    public async Task GetDescendantRates_ReturnsAllLevelsWithRelativePath_ExcludingSelectedNode()
    {
        var typeId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}"));
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}R"))).Id;
        var a = (await _svc.Spaces.CreateAsync(Child(root, typeId, $"Z{_uid}A"))).Id;
        var b = (await _svc.Spaces.CreateAsync(Child(a, typeId, $"Z{_uid}B"))).Id;
        var (categoryId, chargeTypeId) = await NewRateKeysAsync();
        foreach (var spaceId in new[] { root, a, b })
            await _svc.Rates.SaveAsync(new SpaceRateInput(spaceId, categoryId, chargeTypeId, CalculationMethod.Fixed, 10m + spaceId, 20m));

        var fromRoot = await _svc.Rates.GetDescendantRatesAsync(new GetSpaceDescendantRatesInput(root));

        Assert.Equal([a, b], fromRoot.Select(r => r.SpaceId));
        Assert.Equal($"Ad Z{_uid}A / Ad Z{_uid}B", fromRoot[1].RelativePath);
        Assert.Equal($"Ad Z{_uid}A", fromRoot[0].RelativePath);
        Assert.Equal($"K{_uid}", fromRoot[0].CategoryName);
        Assert.Equal($"B{_uid}", fromRoot[0].ChargeTypeName);
        Assert.Equal(10m + b, fromRoot[1].UnitValue);
        Assert.Equal(b, Assert.Single(await _svc.Rates.GetDescendantRatesAsync(new GetSpaceDescendantRatesInput(a))).SpaceId);

        var scoped = new SpaceTestServices(_ctx, TestScopes.For((await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == a)).Path));
        await AssertBusinessErrorAsync(() => scoped.Rates.GetDescendantRatesAsync(new GetSpaceDescendantRatesInput(root)), "Space.Forbidden");
    }

    [Fact]
    public async Task ParentRateRows_CarryCategoryAndChargeTypeIds()
    {
        var rootId = await NewRootAsync();
        var (categoryId, chargeTypeId) = await NewRateKeysAsync();
        await _svc.Rates.SaveAsync(new SpaceRateInput(rootId, categoryId, chargeTypeId, CalculationMethod.Fixed, 10m, 20m));

        var rows = await new KiraTakip.Repositories.Spaces.SpaceRateRepository(_ctx).GetParentRowsAsync([rootId], null);

        var row = Assert.Single(rows).Row;
        Assert.Equal(categoryId, row.TenantCategoryId);
        Assert.Equal(chargeTypeId, row.ChargeTypeId);
    }

    [Theory]
    [InlineData("12.345", "UnitValue", "20", false)]
    [InlineData("12.34", "UnitValue", "20", true)]
    [InlineData("99999999999999.99", "UnitValue", "20", true)]
    [InlineData("100000000000000", "UnitValue", "20", false)]
    [InlineData("99999999999999.995", "UnitValue", "20", false)]
    [InlineData("10", "KdvRate", "20.555", false)]
    public async Task Rate_UnitValueAndKdv_ValidatedWithFieldBeforeWrite(string unit, string field, string kdv, bool accepted)
    {
        var rootId = await NewRootAsync();
        var category = new Category { Type = CategoryType.Tenant, Name = $"K{_uid}", Code = $"ZK{_uid}", Order = 1 };
        var chargeType = new ChargeType { Name = $"B{_uid}", Code = $"ZB{_uid}", SortOrder = 1 };
        _ctx.AddRange(category, chargeType);
        await _ctx.SaveChangesAsync();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var input = new SpaceRateInput(
            rootId, category.Id, chargeType.Id, CalculationMethod.Fixed,
            decimal.Parse(unit, inv), decimal.Parse(kdv, inv));

        if (accepted)
        {
            await _svc.Rates.SaveAsync(input);
            Assert.Equal(decimal.Parse(unit, inv), Assert.Single(await _svc.Rates.GetListAsync(new GetSpaceRatesInput(rootId))).UnitValue);
            return;
        }

        var exception = await Assert.ThrowsAsync<KiraTakip.Infrastructure.Exceptions.BusinessValidationException>(
            () => _svc.Rates.SaveAsync(input));
        Assert.Equal(field, exception.Field);
        Assert.Empty(await _svc.Rates.GetListAsync(new GetSpaceRatesInput(rootId)));
    }

    [Fact]
    public async Task Delete_WritesChildDeletedHistoryOnParent()
    {
        var typeId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}"));
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}R"))).Id;
        var child = (await _svc.Spaces.CreateAsync(Child(root, typeId, $"Z{_uid}C"))).Id;
        var childSpace = await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == child);

        await _svc.Spaces.DeleteAsync(new DeleteSpaceInput(child));

        var entry = Assert.Single(await _svc.Spaces.GetHistoryAsync(new GetSpaceHistoryInput(root)), h => h.Field == SpaceHistoryField.ChildDeleted);
        Assert.Equal($"{childSpace.Code} · {childSpace.Name}", entry.OldValue);
        Assert.Null(entry.NewValue);
    }
}
