using System.Reflection;
using KiraTakip.Data;
using KiraTakip.Repositories.Interfaces.Leases;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories.Interfaces;
using KiraTakip.Repositories.Interfaces.Settings;
using KiraTakip.Repositories.Settings;
using KiraTakip.Services;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Payments;
using KiraTakip.Services.Reservations;
using KiraTakip.Services.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class SystemSettingTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly DatabaseFixture _fixture;

    public SystemSettingTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task Migration_ShouldSeedAllDefinedSystemSettings()
    {
        var repository = new SystemSettingRepository(_context);

        var settings = await repository.GetActiveListAsync();

        Assert.Equal(SystemSettingDefinitions.All.Count, settings.Count);
        Assert.All(SystemSettingDefinitions.All, definition =>
            Assert.Contains(settings, setting =>
                setting.Key == definition.Key && setting.Value == definition.DefaultValue));
    }

    [Fact]
    public async Task Update_ShouldNormalizeValueAndRefreshPolicyCache()
    {
        var repository = new SystemSettingRepository(_context);
        var provider = new RecordingPolicyProvider();
        var operationalProvider = new TestOperationalPolicyProvider();
        var service = new SystemSettingService(
            repository,
            provider,
            operationalProvider,
            new UnitOfWork(_context), new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context), new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));
        var setting = (await repository.GetActiveListAsync()).Single(item =>
            item.Key == SystemSettingDefinitions.Reservation.MinimumDurationMinutes);

        await service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, " 30 "));

        Assert.Equal("30", (await repository.GetByIdAsync(setting.Id))!.Value);
        Assert.Equal(1, provider.RefreshCount);
        Assert.Equal(1, operationalProvider.RefreshCount);
    }

    [Theory]
    [InlineData("Not/A_Zone")]
    [InlineData("Mars Standard Time")]
    public async Task Update_ShouldRejectUnresolvableBusinessTimeZoneAndKeepValue(string value)
    {
        var (service, setting) = await CreateTimeZoneSettingAsync();
        var previousValue = setting.Value;

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, value)));

        Assert.Equal("SYSTEM_SETTING_INVALID_VALUE", exception.Code);
        _context.ChangeTracker.Clear();
        Assert.Equal(
            previousValue,
            (await new SystemSettingRepository(_context).GetByIdAsync(setting.Id))!.Value);
    }

    [Theory]
    [InlineData(BusinessTimeZone.DefaultIanaId)]
    [InlineData(BusinessTimeZone.DefaultWindowsId)]
    public async Task Update_ShouldAcceptResolvableBusinessTimeZone(string value)
    {
        var (service, setting) = await CreateTimeZoneSettingAsync();

        await service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, value));

        _context.ChangeTracker.Clear();
        Assert.Equal(value, (await new SystemSettingRepository(_context).GetByIdAsync(setting.Id))!.Value);
    }

    private async Task<(SystemSettingService Service, KiraTakip.Models.Entities.SystemSetting Setting)> CreateTimeZoneSettingAsync()
    {
        var repository = new SystemSettingRepository(_context);
        var setting = (await repository.GetActiveListAsync())
            .Single(item => item.Key == SystemSettingDefinitions.General.BusinessTimeZoneId);

        var service = new SystemSettingService(
            repository,
            new RecordingPolicyProvider(),
            new TestOperationalPolicyProvider(),
            new UnitOfWork(_context), new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context), new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));
        return (service, setting);
    }

    [Fact]
    public async Task GetPaged_ShouldReturnRequestedPageWithTotalCount()
    {
        var service = new SystemSettingService(
            new SystemSettingRepository(_context),
            new RecordingPolicyProvider(),
            new TestOperationalPolicyProvider(),
            new UnitOfWork(_context), new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context), new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));

        var result = await service.GetPagedAsync(new TableQuery { Page = 2, Size = 5 });

        Assert.Equal(SystemSettingDefinitions.All.Count, result.Total);
        Assert.Equal(2, result.Page);
        Assert.Equal(5, result.Size);
        Assert.Equal(5, result.Items.Count);
    }

    [Fact]
    public async Task Update_ShouldRejectPolicyThatMakesMaximumSmallerThanMinimum()
    {
        var repository = new SystemSettingRepository(_context);
        var service = new SystemSettingService(
            repository,
            new RecordingPolicyProvider(),
            new TestOperationalPolicyProvider(),
            new UnitOfWork(_context), new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context), new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));
        var maximum = (await repository.GetActiveListAsync()).Single(item =>
            item.Key == SystemSettingDefinitions.Reservation.MaximumDurationMinutes);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.UpdateAsync(new UpdateSystemSettingInput(maximum.Id, "10")));

        Assert.Equal("SYSTEM_SETTING_INVALID_VALUE", exception.Code);
    }

    [Fact]
    public void Definitions_ShouldCreateStronglyTypedReservationPolicy()
    {
        var values = SystemSettingDefinitions.All.ToDictionary(
            definition => definition.Key,
            definition => definition.DefaultValue,
            StringComparer.OrdinalIgnoreCase);

        var policy = SystemSettingDefinitions.CreateReservationPolicy(values);

        Assert.Equal(15, policy.MinimumDurationMinutes);
        Assert.Equal(1440, policy.MaximumDurationMinutes);
        Assert.Equal(
            BusinessTimeZone.DefaultIanaId,
            SystemSettingDefinitions.CreateOperationalPolicy(values).BusinessTimeZoneId);
    }

    [Fact]
    public void Definitions_ShouldCreateStronglyTypedOperationalPolicy()
    {
        var values = SystemSettingDefinitions.All.ToDictionary(
            definition => definition.Key,
            definition => definition.DefaultValue,
            StringComparer.OrdinalIgnoreCase);

        var policy = SystemSettingDefinitions.CreateOperationalPolicy(values);

        Assert.Equal(7, policy.InvitationValidityDays);
        Assert.Equal(2, policy.BankMatchingAmountTolerancePercent);
        Assert.Equal(15, policy.BankMatchingDateToleranceDays);
        Assert.True(policy.OnlinePaymentEnabled);
    }

    [Fact]
    public async Task Provider_ShouldLoadStronglyTypedPolicyFromDatabase()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _fixture.CreateContext());
        services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
        using var rootProvider = services.BuildServiceProvider();
        var provider = new ReservationPolicyProvider(
            rootProvider.GetRequiredService<IServiceScopeFactory>());

        await provider.RefreshAsync();

        Assert.Equal(15, provider.Current.MinimumDurationMinutes);
        Assert.Equal(100, provider.Current.MaximumAttendeeCount);
    }

    [Fact]
    public async Task OperationalProvider_ShouldLoadStronglyTypedPolicyFromDatabase()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _fixture.CreateContext());
        services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
        using var rootProvider = services.BuildServiceProvider();
        var provider = new OperationalPolicyProvider(
            rootProvider.GetRequiredService<IServiceScopeFactory>());

        await provider.RefreshAsync();

        Assert.Equal(30, provider.Current.LeaseExpiringSoonStatusDays);
        Assert.True(provider.Current.OnlinePaymentEnabled);
    }

    [Fact]
    public async Task Update_ShouldNormalizeOnlinePaymentSettingAndRefreshOperationalPolicy()
    {
        var repository = new SystemSettingRepository(_context);
        var operationalProvider = new TestOperationalPolicyProvider();
        var service = new SystemSettingService(
            repository,
            new RecordingPolicyProvider(),
            operationalProvider,
            new UnitOfWork(_context), new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context), new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));
        var setting = (await repository.GetActiveListAsync()).Single(item =>
            item.Key == SystemSettingDefinitions.Payment.OnlinePaymentEnabled);

        await service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, " False "));

        Assert.Equal(SystemSettingDefinitions.BooleanFalse, (await repository.GetByIdAsync(setting.Id))!.Value);
        Assert.Equal(1, operationalProvider.RefreshCount);
    }

    [Fact]
    public async Task Update_ShouldRejectInvalidOnlinePaymentSettingAndKeepValue()
    {
        var repository = new SystemSettingRepository(_context);
        var service = new SystemSettingService(
            repository,
            new RecordingPolicyProvider(),
            new TestOperationalPolicyProvider(),
            new UnitOfWork(_context), new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context), new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));
        var setting = (await repository.GetActiveListAsync()).Single(item =>
            item.Key == SystemSettingDefinitions.Payment.OnlinePaymentEnabled);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, "evet")));

        Assert.Equal(nameof(UpdateSystemSettingInput.Value), exception.Field);
        Assert.Equal("Evet veya Hayır seçilmelidir.", exception.Message);
        Assert.Equal(SystemSettingDefinitions.BooleanTrue, (await repository.GetByIdAsync(setting.Id))!.Value);
    }

    [Fact]
    public async Task Update_TurningOnlinePaymentOn_ShouldWarnAboutActiveChargeTypesWithoutDefaultRouting()
    {
        var service = CreateServiceWithRepositories();
        var setting = await GetOnlinePaymentSettingAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var withoutRouting = new KiraTakip.Models.Entities.ChargeType
        {
            Name = $"Yönlendirmesiz {suffix}", Code = $"NOROUTE_{suffix}", IsActive = true, SortOrder = 990,
            Behavior = KiraTakip.Models.Enums.ChargeTypeBehavior.UserManual
        };
        var passive = new KiraTakip.Models.Entities.ChargeType
        {
            Name = $"Pasif Yönlendirmesiz {suffix}", Code = $"NOROUTEP_{suffix}", IsActive = false, SortOrder = 991,
            Behavior = KiraTakip.Models.Enums.ChargeTypeBehavior.UserManual
        };
        _context.ChargeTypes.AddRange(withoutRouting, passive);
        await _context.SaveChangesAsync();

        var turnedOff = await service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, SystemSettingDefinitions.BooleanFalse));
        var turnedOn = await service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, SystemSettingDefinitions.BooleanTrue));
        var unchanged = await service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, SystemSettingDefinitions.BooleanTrue));

        Assert.Empty(turnedOff.Warnings);
        var warning = Assert.Single(turnedOn.Warnings);
        Assert.Contains(withoutRouting.Name, warning);
        Assert.DoesNotContain(passive.Name, warning);
        Assert.Empty(unchanged.Warnings);
        Assert.False(await _context.PaymentStoreRoutings.AnyAsync(item => item.ChargeTypeId == withoutRouting.Id));
        Assert.True((await _context.ChargeTypes.AsNoTracking().SingleAsync(item => item.Id == withoutRouting.Id)).IsActive);
    }

    private SystemSettingService CreateServiceWithRepositories()
        => new(
            new SystemSettingRepository(_context),
            new RecordingPolicyProvider(),
            new TestOperationalPolicyProvider(),
            new UnitOfWork(_context),
            new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context),
            new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));

    [Fact]
    public async Task Update_ShouldRejectMonthlyPeriodSettingWhenMonthlyLeaseExists()
    {
        var harness = new LeaseServiceTestHarness(_context);
        var seed = await harness.SeedAsync();
        await harness.CreateDraftAsync(seed, new DateTime(2026, 1, 1), new DateTime(2026, 12, 31));
        var (service, setting) = await CreateMonthlyPeriodSettingAsync(
            new KiraTakip.Repositories.Leases.LeaseRepository(_context, TestBusinessClock.Create()));
        var previousValue = setting.Value;
        var changed = previousValue == SystemSettingDefinitions.BooleanTrue
            ? SystemSettingDefinitions.BooleanFalse
            : SystemSettingDefinitions.BooleanTrue;

        var item = await service.GetByIdAsync(new GetSystemSettingInput(setting.Id));
        var listed = (await service.GetPagedAsync(new TableQuery { Size = 100 })).Items;
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() =>
            service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, changed)));

        Assert.True(item!.IsLocked);
        Assert.False(string.IsNullOrWhiteSpace(item.LockReason));
        Assert.Equal(setting.Key, Assert.Single(listed, entry => entry.IsLocked).Key);
        Assert.Equal(SystemSettingErrorCodes.Locked, exception.Code);
        _context.ChangeTracker.Clear();
        Assert.Equal(
            previousValue,
            (await new SystemSettingRepository(_context).GetByIdAsync(setting.Id))!.Value);
    }

    [Fact]
    public async Task Update_ShouldChangeMonthlyPeriodSettingWhenNoMonthlyLeaseExists()
    {
        var (service, setting) = await CreateMonthlyPeriodSettingAsync(
            DispatchProxy.Create<ILeaseRepository, NoMonthlyLeaseRepository>());
        var changed = setting.Value == SystemSettingDefinitions.BooleanTrue
            ? SystemSettingDefinitions.BooleanFalse
            : SystemSettingDefinitions.BooleanTrue;

        var item = await service.GetByIdAsync(new GetSystemSettingInput(setting.Id));
        await service.UpdateAsync(new UpdateSystemSettingInput(setting.Id, changed));

        Assert.False(item!.IsLocked);
        Assert.Null(item.LockReason);
        Assert.Equal(changed, (await new SystemSettingRepository(_context).GetByIdAsync(setting.Id))!.Value);
    }

    private async Task<(SystemSettingService Service, KiraTakip.Models.Entities.SystemSetting Setting)>
        CreateMonthlyPeriodSettingAsync(ILeaseRepository leaseRepository)
    {
        var repository = new SystemSettingRepository(_context);
        var setting = (await repository.GetActiveListAsync()).Single(item =>
            item.Key == SystemSettingDefinitions.Lease.AnchoredMonthlyPeriods);
        var service = new SystemSettingService(
            repository,
            new RecordingPolicyProvider(),
            new TestOperationalPolicyProvider(),
            new UnitOfWork(_context), new KiraTakip.Repositories.Charges.ChargeTypeRepository(_context),
            new KiraTakip.Repositories.Payments.PaymentStoreRoutingRepository(_context), leaseRepository);
        return (service, setting);
    }

    public class NoMonthlyLeaseRepository : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == nameof(ILeaseRepository.AnyMonthlyAsync)
                ? Task.FromResult(false)
                : throw new NotSupportedException(targetMethod?.Name);
    }

    private async Task<KiraTakip.Models.Entities.SystemSetting> GetOnlinePaymentSettingAsync()
        => (await new SystemSettingRepository(_context).GetActiveListAsync()).Single(item =>
            item.Key == SystemSettingDefinitions.Payment.OnlinePaymentEnabled);

    [Fact]
    public async Task PaymentStoreAccountColumn_ShouldBeNullable()
    {
        var nullable = await _context.Database
            .SqlQueryRaw<string>(
                "SELECT IS_NULLABLE AS Value FROM INFORMATION_SCHEMA.COLUMNS " +
                "WHERE TABLE_NAME = 'TahakkukOdemeleri' AND COLUMN_NAME = 'MagazaHesapBilgisiId'")
            .SingleAsync();

        Assert.Equal("YES", nullable);
    }

    private sealed class RecordingPolicyProvider : IReservationPolicyProvider
    {
        public int RefreshCount { get; private set; }
        public ReservationPolicySettings Current { get; } = new();

        public Task RefreshAsync(CancellationToken cancellationToken = default)
        {
            RefreshCount++;
            return Task.CompletedTask;
        }
    }
}
