using System.Globalization;
using KiraTakip.Data;
using KiraTakip.Models.Enums;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Charges;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Repositories.Interfaces.Payments;
using KiraTakip.Repositories.Interfaces.Settings;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Settings;

namespace KiraTakip.Services.Settings;

public class SystemSettingService(
    ISystemSettingRepository systemSettingRepository,
    IReservationPolicyProvider reservationPolicyProvider,
    IOperationalPolicyProvider operationalPolicyProvider,
    IUnitOfWork unitOfWork,
    IChargeTypeRepository chargeTypeRepository,
    IPaymentStoreRoutingRepository paymentStoreRoutingRepository,
    ILeaseRepository leaseRepository) : ISystemSettingService
{
    private const string MonthlyLeaseLockReason = "Aylık sözleşme bulunduğu için bu ayar değiştirilemez.";

    public async Task<PagedResult<SystemSettingListItemDto>> GetPagedAsync(
        TableQuery query,
        CancellationToken cancellationToken = default)
    {
        var settings = await systemSettingRepository.GetActiveListAsync(cancellationToken);
        var orderedItems = settings
            .Select(ToListItem)
            .Where(item => item != null)
            .Select(item => item!)
            .OrderBy(item => item.GroupDisplayName)
            .ThenBy(item => item.DisplayName)
            .ToList();
        var size = query.SafeSize;
        var total = orderedItems.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)size));
        var page = Math.Clamp(query.Page, 1, totalPages);

        var items = new List<SystemSettingListItemDto>();
        foreach (var item in orderedItems.Skip((page - 1) * size).Take(size))
            items.Add(await WithLockAsync(item, cancellationToken));

        return new PagedResult<SystemSettingListItemDto>
        {
            Items = items,
            Total = total,
            Page = page,
            Size = size
        };
    }

    public async Task<SystemSettingListItemDto?> GetByIdAsync(
        GetSystemSettingInput input,
        CancellationToken cancellationToken = default)
    {
        var setting = await systemSettingRepository.GetByIdAsync(input.Id);
        var item = setting == null || !setting.IsActive ? null : ToListItem(setting);
        return item == null ? null : await WithLockAsync(item, cancellationToken);
    }

    private async Task<SystemSettingListItemDto> WithLockAsync(
        SystemSettingListItemDto item,
        CancellationToken cancellationToken)
        => IsMonthlyPeriodSetting(item.Key) && await leaseRepository.AnyMonthlyAsync(cancellationToken)
            ? item with { IsLocked = true, LockReason = MonthlyLeaseLockReason }
            : item;

    private static bool IsMonthlyPeriodSetting(string key)
        => string.Equals(key, SystemSettingDefinitions.Lease.AnchoredMonthlyPeriods, StringComparison.OrdinalIgnoreCase);

    public async Task<SystemSettingUpdateResult> UpdateAsync(
        UpdateSystemSettingInput input,
        CancellationToken cancellationToken = default)
    {
        var setting = Guard.NotFound(
            await systemSettingRepository.GetByIdAsync(input.Id),
            "Sistem ayarı bulunamadı.");
        var definition = Guard.NotFound(
            SystemSettingDefinitions.Find(setting.Key),
            "Sistem ayarı tanımı bulunamadı.");

        Guard.Forbidden(
            !definition.IsEditable,
            "Bu sistem ayarı kullanıcı tarafından değiştirilemez.");

        var isValid = SystemSettingDefinitions.TryNormalizeValue(
            definition,
            input.Value,
            out var normalizedValue,
            out var error);
        Guard.InvalidField(!isValid, nameof(input.Value), error ?? "Geçersiz değer.");
        Guard.InvalidField(
            string.Equals(setting.Key, SystemSettingDefinitions.General.BusinessTimeZoneId, StringComparison.OrdinalIgnoreCase)
                && BusinessTimeZone.TryResolve(normalizedValue) == null,
            nameof(input.Value),
            "Geçerli bir saat dilimi kimliği girilmelidir.",
            "SYSTEM_SETTING_INVALID_VALUE");

        var activeSettings = await systemSettingRepository.GetActiveListAsync(cancellationToken);
        var candidateValues = activeSettings.ToDictionary(
            item => item.Key,
            item => item.Value,
            StringComparer.OrdinalIgnoreCase);
        candidateValues[setting.Key] = normalizedValue;

        try
        {
            _ = SystemSettingDefinitions.CreateReservationPolicy(candidateValues);
            _ = SystemSettingDefinitions.CreateOperationalPolicy(candidateValues);
        }
        catch (InvalidOperationException exception)
        {
            throw new BusinessValidationException(
                nameof(input.Value),
                exception.Message,
                "SYSTEM_SETTING_INVALID_VALUE");
        }

        var previousValue = setting.Value;
        var warnings = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var result = new List<string>();
            Guard.InvalidField(
                IsMonthlyPeriodSetting(setting.Key)
                    && !string.Equals(previousValue?.Trim(), normalizedValue, StringComparison.OrdinalIgnoreCase)
                    && await leaseRepository.AnyMonthlyAsync(ct),
                nameof(input.Value),
                MonthlyLeaseLockReason,
                SystemSettingErrorCodes.Locked);
            setting.Value = normalizedValue;
            await unitOfWork.SaveChangesAsync(ct);
            if (IsOnlinePaymentTurnedOn(setting.Key, previousValue, normalizedValue))
            {
                var missing = await GetActiveChargeTypesWithoutDefaultRoutingAsync();
                if (missing.Count > 0)
                    result.Add(
                        "Genel mağaza yönlendirmesi olmayan aktif borç tipleri: " + string.Join(", ", missing)
                        + ". Bu borç tiplerine ödeme girilemez; yönlendirme tanımlayın veya borç tipini pasifleştirin.");
            }
            return result;
        }, cancellationToken);

        await reservationPolicyProvider.RefreshAsync(cancellationToken);
        await operationalPolicyProvider.RefreshAsync(cancellationToken);
        return new SystemSettingUpdateResult(warnings);
    }

    private static bool IsOnlinePaymentTurnedOn(string key, string previousValue, string newValue)
        => string.Equals(key, SystemSettingDefinitions.Payment.OnlinePaymentEnabled, StringComparison.OrdinalIgnoreCase)
           && newValue == SystemSettingDefinitions.BooleanTrue
           && !string.Equals(previousValue?.Trim(), SystemSettingDefinitions.BooleanTrue, StringComparison.OrdinalIgnoreCase);

    private async Task<List<string>> GetActiveChargeTypesWithoutDefaultRoutingAsync()
    {
        var missing = new List<string>();
        foreach (var chargeType in (await chargeTypeRepository.GetListAsync()).Where(item => item.IsActive))
        {
            if (!await paymentStoreRoutingRepository.HasUsableDefaultAsync(chargeType.Id))
                missing.Add(chargeType.Name);
        }

        return missing;
    }

    private static SystemSettingListItemDto? ToListItem(SystemSetting setting)
    {
        var definition = SystemSettingDefinitions.Find(setting.Key);
        return definition == null
            ? null
            : new SystemSettingListItemDto(
                setting.Id,
                setting.Key,
                definition.DisplayName,
                definition.GroupDisplayName,
                definition.Description,
                setting.Value,
                definition.InputKind,
                definition.IsEditable,
                definition.MinimumValue,
                definition.MaximumValue);
    }
}
