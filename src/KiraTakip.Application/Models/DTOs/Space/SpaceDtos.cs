using KiraTakip.Domain.Spaces;
using KiraTakip.Models.Common;
using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.Space;

public record SpaceAddressInput(string City, string District, string Neighborhood, string Address);

public record CreateSpaceInput(
    int? ParentId,
    int SpaceTypeId,
    string Code,
    string Name,
    int SortOrder,
    string? Description,
    decimal Area,
    SpaceUsage Usage,
    SpaceAddressInput? Address);

public record UpdateSpaceInput(
    int Id,
    int? ParentId,
    int SpaceTypeId,
    string Name,
    int SortOrder,
    string? Description,
    decimal Area,
    SpaceUsage Usage);

public record SpaceSaveResult(int Id, IReadOnlyList<SpaceChangeWarning> Warnings);

public record SpaceOptionDto(int Id, string Name, string NamePath, string Path);

public record SpaceTreeRow(
    int Id,
    int? ParentId,
    string Code,
    string Name,
    string SpaceTypeName,
    SpaceUsage Usage,
    decimal Area,
    bool IsActive,
    int Depth,
    int SortOrder);

public record SpaceRootCardRow(
    int Id,
    string Code,
    string Name,
    string SpaceTypeName,
    SpaceUsage Usage,
    decimal Area,
    bool IsActive,
    string Path,
    string? City,
    string? District,
    int ChildCount);

public record SpaceRootOccupancy(
    SpaceOccupancyState State,
    int Empty,
    int PreAllocated,
    int PartiallyOccupied,
    int Occupied)
{
    public int RentableCount => Empty + PreAllocated + PartiallyOccupied + Occupied;

    public static SpaceRootOccupancy FromLeaves(SpaceOccupancyState state, IReadOnlyCollection<SpaceOccupancyState> leafStates)
        => new(
            state,
            leafStates.Count(s => s == SpaceOccupancyState.Empty),
            leafStates.Count(s => s == SpaceOccupancyState.PreAllocated),
            leafStates.Count(s => s == SpaceOccupancyState.PartiallyOccupied),
            leafStates.Count(s => s == SpaceOccupancyState.Occupied));
}

public record SpaceRootCardDto(
    int Id,
    string Code,
    string Name,
    string SpaceTypeName,
    SpaceUsage Usage,
    decimal Area,
    bool IsActive,
    string? City,
    string? District,
    int ChildCount,
    SpaceRootOccupancy Occupancy);

public record SpaceRootPageDto(PagedResult<SpaceRootCardDto> Roots, bool CanCreateRoot);

public record SpaceOccupancyRow(
    int Id,
    int? ParentId,
    string Name,
    string Path,
    SpaceUsage Usage,
    decimal Area,
    bool IsActive);

public record SpaceOccupancyNodeDto(
    int Id,
    int? ParentId,
    int VisibleRootId,
    string Name,
    string NamePath,
    SpaceUsage Usage,
    bool IsActive,
    decimal Area,
    SpaceOccupancyState State);

public class SpaceTreeNodeDto
{
    public int Id { get; init; }
    public int? ParentId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string SpaceTypeName { get; init; } = string.Empty;
    public SpaceUsage Usage { get; init; }
    public decimal Area { get; init; }
    public bool IsActive { get; init; }
    public int Depth { get; init; }
    public SpaceOccupancyState OccupancyState { get; init; }
    public List<SpaceTreeNodeDto> Children { get; } = new();
}

public record SpaceDetailDto(
    int Id,
    int? ParentId,
    int SpaceTypeId,
    string Code,
    string Name,
    int SortOrder,
    string? Description,
    decimal Area,
    SpaceUsage Usage,
    bool IsActive,
    int Depth);

public record SpaceReservationRuleDto(
    decimal PeriodRate,
    int BillingPeriodMinutes,
    int FreeDurationMinutes,
    decimal KdvRate,
    string ChargeTypeName,
    string? InheritedFromName,
    int? OwnRuleId);

public record SpaceDescendantRateRow(
    int SpaceId,
    string Code,
    string Name,
    string Path,
    string CategoryName,
    string ChargeTypeName,
    CalculationMethod CalculationMethod,
    decimal UnitValue,
    decimal KdvRate);

public record SpaceDescendantRateDto(
    int SpaceId,
    string Code,
    string Name,
    string RelativePath,
    string CategoryName,
    string ChargeTypeName,
    CalculationMethod CalculationMethod,
    decimal UnitValue,
    decimal KdvRate);

public record SpaceDescendantRuleRow(
    int SpaceId,
    string Code,
    string Name,
    string Path,
    decimal PeriodRate,
    int BillingPeriodMinutes,
    int FreeDurationMinutes,
    decimal KdvRate,
    string ChargeTypeName,
    bool IsActive);

public record SpaceDescendantReservationRuleDto(
    int SpaceId,
    string Code,
    string Name,
    string RelativePath,
    decimal PeriodRate,
    int BillingPeriodMinutes,
    int FreeDurationMinutes,
    decimal KdvRate,
    string ChargeTypeName,
    bool IsActive);

public record SpaceEditLockInfoDto(bool HasOpenLeaseForAreaLock);

public record SpaceHistoryDto(SpaceHistoryField Field, string? OldValue, string? NewValue, DateTime ChangedAt, string UserId);

public record SpaceDeletePreviewDto(
    IReadOnlyList<SpaceChangeViolation> Violations,
    bool HasAddress,
    IReadOnlyList<string> AttributeNames,
    IReadOnlyList<string> RateDescriptions,
    IReadOnlyList<string> ReservationRuleDescriptions,
    IReadOnlyList<string> PaymentRoutingDescriptions)
{
    public bool CanDelete => Violations.Count == 0;
}

public record SpaceLinkedDefinitions(
    SpaceAddress? Address,
    List<SpaceAttributeValue> AttributeValues,
    List<SpaceRate> Rates,
    List<ReservationRateOverride> ReservationRules,
    List<KiraTakip.Models.Entities.PaymentStoreRouting> PaymentRoutings);

public enum SpaceTypeDeleteResult { Deleted = 1, Deactivated = 2 }

public record SpaceTypeInput(
    string Code,
    string Name,
    int SortOrder,
    SpaceUsage DefaultUsage,
    IReadOnlyList<int>? DefaultAttributeIds);

public record SpaceTypeDto(
    int Id,
    string Code,
    string Name,
    int SortOrder,
    SpaceUsage DefaultUsage,
    bool IsActive,
    IReadOnlyList<int> DefaultAttributeIds);

public record SpaceAttributeInput(string Code, string Name, AttributeDataType DataType, string? Options);

public record SpaceAttributeDto(int Id, string Code, string Name, AttributeDataType DataType, IReadOnlyList<string> Options, bool IsActive);

public record SpaceAttributeValueInput(int AttributeDefinitionId, string? Value);

public record SpaceAttributeValueDto(int AttributeDefinitionId, string Name, AttributeDataType DataType, string Value);

public record SpaceRateInput(
    int SpaceId,
    int TenantCategoryId,
    int ChargeTypeId,
    CalculationMethod CalculationMethod,
    decimal? UnitValue,
    decimal? KdvRate);

public record SpaceRateDto(
    int Id,
    int SpaceId,
    int TenantCategoryId,
    int ChargeTypeId,
    CalculationMethod CalculationMethod,
    decimal UnitValue,
    decimal KdvRate);

public record GetSpaceTreeInput(int SpaceId);

public record GetSpaceDetailInput(int SpaceId);

public record GetSpaceReservationRuleInput(int SpaceId);

public record GetSpaceDescendantReservationRulesInput(int SpaceId);

public record GetSpaceEditLockInfoInput(int SpaceId);

public record GetSpaceHistoryInput(int SpaceId);

public record GetSpaceAddressInput(int SpaceId);

public record UpdateSpaceAddressInput(int SpaceId, SpaceAddressInput Address);

public record DeactivateSpaceInput(int SpaceId);

public record ActivateSpaceInput(int SpaceId);

public record GetSpaceDeletePreviewInput(int SpaceId);

public record DeleteSpaceInput(int SpaceId);

public record UpdateSpaceAttributeInput(int Id, SpaceAttributeInput Values);

public record ToggleSpaceAttributeStatusInput(int Id);

public record DeleteSpaceAttributeInput(int Id);

public record GetSpaceAttributeValuesInput(int SpaceId);

public record SaveSpaceAttributeValuesInput(int SpaceId, IReadOnlyList<SpaceAttributeValueInput> Values);

public record GetSpaceTypeAttributeSuggestionsInput(int SpaceTypeId);

public record GetSpaceRatesInput(int SpaceId);

public record GetSpaceDescendantRatesInput(int SpaceId);

public record DeleteSpaceRateInput(int ExpectedSpaceId, int RateId);

public record UpdateSpaceTypeInput(int Id, SpaceTypeInput Values);

public record ToggleSpaceTypeStatusInput(int Id);

public record DeleteSpaceTypeInput(int Id);

public record GetSpaceOccupancyStatesInput(IReadOnlyCollection<string> RootPaths);

public record GetSpaceOccupancyStatesForRowsInput(IReadOnlyCollection<string> RootPaths, IReadOnlyList<SpaceOccupancyRow> Rows);

public record BuildTargetSpaceScopeInput(bool TargetHasGlobalAccess, IReadOnlyCollection<int> TargetSpaceIds);
