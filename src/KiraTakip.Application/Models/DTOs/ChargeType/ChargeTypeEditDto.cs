using KiraTakip.Models.Enums;

namespace KiraTakip.Models.Dtos.ChargeType;

public sealed record ChargeTypeEditDto(
    int Id,
    string Name,
    ChargeTypeBehavior Behavior,
    int SortOrder,
    bool IsActive,
    bool IsSystem);
