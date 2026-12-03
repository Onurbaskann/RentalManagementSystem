using KiraTakip.Domain.Common;

namespace KiraTakip.Domain.Spaces;

public static class SpaceAddressInputRules
{
    public const int CityMaxLength = 100;
    public const int DistrictMaxLength = 100;
    public const int NeighborhoodMaxLength = 200;
    public const int AddressMaxLength = 500;

    public static bool IsValidCity(string? value) => FieldRules.IsWithinMaxLength(value?.Trim(), CityMaxLength);
    public static bool IsValidDistrict(string? value) => FieldRules.IsWithinMaxLength(value?.Trim(), DistrictMaxLength);
    public static bool IsValidNeighborhood(string? value) => FieldRules.IsWithinMaxLength(value?.Trim(), NeighborhoodMaxLength);
    public static bool IsValidAddress(string? value) => FieldRules.IsWithinMaxLength(value?.Trim(), AddressMaxLength);
}
