using KiraTakip.Data;
using KiraTakip.Infrastructure.Settings;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories.Interfaces.Settings;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.ExcelAktarim;

public static class DesisToolSetup
{
    public const int CommandTimeoutSeconds = 600;

    public static async Task PrepareAsync(IServiceProvider root, CancellationToken ct = default)
    {
        using var scope = root.CreateScope();
        var sp = scope.ServiceProvider;

        var actorId = await sp.GetRequiredService<DesisActorBootstrap>().EnsureAsync();

        sp.GetRequiredService<IPermissionScopeInitializer>()
            .InitializeUser(actorId, new UserScopeDto { GlobalAccess = true });

        await SystemSettingDefaults.EnsureMissingAsync(sp.GetRequiredService<ApplicationDbContext>(), ct);
        await RefreshPoliciesAsync(root, ct);
        await DisableOnlinePaymentAsync(sp, ct);
        await EnableAnchoredMonthlyAsync(sp, ct);
    }

    private static async Task RefreshPoliciesAsync(IServiceProvider root, CancellationToken ct)
    {
        await root.GetRequiredService<IReservationPolicyProvider>().RefreshAsync(ct);
        await root.GetRequiredService<IOperationalPolicyProvider>().RefreshAsync(ct);
    }

    private static async Task DisableOnlinePaymentAsync(IServiceProvider sp, CancellationToken ct)
    {
        var key = SystemSettingDefinitions.Payment.OnlinePaymentEnabled;
        var settings = await sp.GetRequiredService<ISystemSettingRepository>().GetActiveByKeysAsync([key], ct);
        var setting = settings.SingleOrDefault()
            ?? throw new InvalidOperationException($"Sistem ayarı bulunamadı: {key}");

        if (string.Equals(setting.Value?.Trim(), SystemSettingDefinitions.BooleanFalse, StringComparison.OrdinalIgnoreCase))
            return;

        await sp.GetRequiredService<ISystemSettingService>()
            .UpdateAsync(new UpdateSystemSettingInput(setting.Id, SystemSettingDefinitions.BooleanFalse), ct);
    }

    // DESİS aylık sözleşmeleri başlangıç gününe bağlı dönemle aktarılır (P3). Aylık sözleşme varken ayar kilitlidir; UpdateAsync hata verir.
    private static async Task EnableAnchoredMonthlyAsync(IServiceProvider sp, CancellationToken ct)
    {
        var key = SystemSettingDefinitions.Lease.AnchoredMonthlyPeriods;
        var settings = await sp.GetRequiredService<ISystemSettingRepository>().GetActiveByKeysAsync([key], ct);
        var setting = settings.SingleOrDefault()
            ?? throw new InvalidOperationException($"Sistem ayarı bulunamadı: {key}");

        if (string.Equals(setting.Value?.Trim(), SystemSettingDefinitions.BooleanTrue, StringComparison.OrdinalIgnoreCase))
            return;

        await sp.GetRequiredService<ISystemSettingService>()
            .UpdateAsync(new UpdateSystemSettingInput(setting.Id, SystemSettingDefinitions.BooleanTrue), ct);
    }
}

public static class DesisApprovalDefaults
{
    /// <summary>Onay planında tarifesi bulunamayan DEPOZITO satırlarını her alan için "kesilmeyecek" işaretler (Y13).</summary>
    public static IReadOnlyList<LeaseRateFreezeDecision> CreateDepositDecisions(LeaseRateFreezePlan plan)
        => plan.MissingLines
            .Where(line => line.ChargeTypeCode == BorcTipiConsts.Depozito)
            .Select(line => new LeaseRateFreezeDecision(line.LeaseAreaId, line.ChargeTypeId, NotCharged: true))
            .ToList();
}
