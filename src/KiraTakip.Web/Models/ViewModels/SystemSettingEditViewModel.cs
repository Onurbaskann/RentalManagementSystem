using KiraTakip.Models.Settings;

namespace KiraTakip.Web.Models.ViewModels;

public class SystemSettingEditViewModel
{
    public int Id { get; set; }
    public string Key { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string GroupDisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public SystemSettingInputKind InputKind { get; set; }
    public decimal? MinimumValue { get; set; }
    public decimal? MaximumValue { get; set; }
    public bool IsLocked { get; set; }
    public string? LockReason { get; set; }
}
