namespace KiraTakip.Models.Dtos;

public class LeaseDropdownDto
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public string TenantDisplayName { get; set; } = string.Empty;
    public List<LeaseDropdownSpaceDto> Spaces { get; set; } = [];
}

public record LeaseDropdownSpaceDto(int Id, string Path);
