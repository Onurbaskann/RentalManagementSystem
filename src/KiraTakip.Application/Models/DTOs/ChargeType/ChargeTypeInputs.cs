namespace KiraTakip.Models.Dtos.ChargeType;

public record GetChargeTypeByIdInput(int ChargeTypeId);

public record ToggleChargeTypeStatusInput(int ChargeTypeId);

public record ChangeChargeTypeSortOrderInput(int ChargeTypeId, int NewSortOrder);
