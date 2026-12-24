using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;

namespace KiraTakip.Models.Dtos;

public record SystemSettingListItemDto(
    int Id,
    string Key,
    string DisplayName,
    string GroupDisplayName,
    string Description,
    string Value,
    SystemSettingInputKind InputKind,
    bool IsEditable,
    decimal? MinimumValue,
    decimal? MaximumValue,
    bool IsLocked = false,
    string? LockReason = null);

public record GetSystemSettingInput(int Id);

public record UpdateSystemSettingInput(int Id, string Value);

public record SystemSettingUpdateResult(IReadOnlyList<string> Warnings);
