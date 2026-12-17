using KiraTakip.Models.Enums;
using KiraTakip.Models.Dtos.Sector;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Dtos.Tenant;
using KiraTakip.Models.Dtos.TenantCategory;

namespace KiraTakip.ExcelAktarim;

/// <summary>Plan düğümlerinden servis girdilerine saf (veritabanından bağımsız) eşleme.</summary>
public static class ServiceInputMapper
{
    public static CreateSpaceInput ToSpaceInput(PlannedSpace node, int? parentId, int spaceTypeId)
        => new(
            parentId,
            spaceTypeId,
            node.Code,
            node.Name,
            node.SortOrder,
            node.Description,
            node.Area,
            SpacePlanner.UsageOf(node),
            node.Address is { } a ? new SpaceAddressInput(a.City, a.District, a.Neighborhood, a.Street) : null);

    public static SaveTenantInput ToTenantInput(PlannedTenant tenant, string tenantNo, int categoryId, int sectorId)
        => new(
            TenantId: null,
            tenantNo,
            tenant.Name,
            TradeRegistryNo: null,
            TaxNo: TenantPlanner.MissingTaxNoFor(tenantNo),
            TaxOffice: ImportConstants.MissingMarker,
            MersisNo: null,
            tenant.Phone,
            TenantPlanner.EmailFor(tenantNo),
            Address: ImportConstants.MissingMarker,
            categoryId,
            sectorId,
            Documents: [],
            Type: TenantType.Tuzel);

    public static SpaceTypeInput ToSpaceTypeInput(SpaceTypeDef def, int sortOrder)
        => new(def.Code, def.Name, sortOrder, SpaceUsage.Rentable, DefaultAttributeIds: null);

    public static CreateTenantCategoryInput ToCategoryInput(CategoryDef def, int order)
        => new(def.Name, order, IsActive: true);

    public static CreateSectorInput ToMissingSectorInput(int order)
        => new(ImportConstants.MissingMarker, order, IsActive: true);
}
