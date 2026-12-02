namespace KiraTakip.Models.Dtos;

public interface IChargeSpaceDisplay
{
    int? LeaseId { get; }
    int? SpaceId { get; set; }
    string? SpaceName { get; set; }
    string? SpacePath { get; set; }
    int AreaCount { get; set; }
}

public record ChargeSpaceRefDto(int SpaceId, string Name, string Path);

public static class ChargeSpaceText
{
    private const string AreaUnit = "alan";

    public static string Format(string? name, int areaCount)
        => areaCount > 1
            ? $"{name} (+{areaCount - 1} {AreaUnit})"
            : name ?? string.Empty;

    public static string AreaCountLabel(int areaCount) => $"{areaCount} {AreaUnit}";
}
