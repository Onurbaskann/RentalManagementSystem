using KiraTakip.Data;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Settings;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Infrastructure.Settings;

// Tanımı olup DB'de satırı olmayan sistem ayarlarını varsayılan değerle ekler; mevcut değerlere dokunmaz.
public static class SystemSettingDefaults
{
    public static async Task EnsureMissingAsync(ApplicationDbContext dbContext, CancellationToken ct = default)
    {
        var existingKeys = await dbContext.SystemSettings.IgnoreQueryFilters()
            .Where(setting => !setting.IsDeleted)
            .Select(setting => setting.Key)
            .ToListAsync(ct);

        var missing = SystemSettingDefinitions.All
            .Where(definition => !existingKeys.Contains(definition.Key))
            .Select(definition => new SystemSetting { Key = definition.Key, Value = definition.DefaultValue })
            .ToList();

        if (missing.Count == 0)
            return;

        dbContext.SystemSettings.AddRange(missing);
        await dbContext.SaveChangesAsync(ct);
    }
}
