using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Constants;
using KiraTakip.Models.Dtos.ChargeType;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Models.Settings;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Services.Charges;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class ChargeTypeDefaultRoutingTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public ChargeTypeDefaultRoutingTests(DatabaseFixture fixture)
    {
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
    public async Task NewChargeType_ShouldStartPassiveAndRequireUsableDefaultForActivation()
    {
        var routingRepository = new PaymentStoreRoutingRepository(_context);
        var service = new ChargeTypeService(
            new ChargeTypeRepository(_context),
            new ReservationRateOverrideRepository(_context),
            routingRepository,
            new UnitOfWork(_context), new TestOperationalPolicyProvider());
        var name = $"Yeni Borç {Guid.NewGuid():N}";

        var id = await service.CreateAsync(new CreateInput(name, ChargeTypeBehavior.UserManual, 999));
        Assert.False((await _context.ChargeTypes.SingleAsync(item => item.Id == id)).IsActive);

        var missing = await Assert.ThrowsAsync<BusinessException>(() => service.ToggleStatusAsync(new ToggleChargeTypeStatusInput(id)));
        Assert.Equal("CHARGE_TYPE_DEFAULT_STORE_REQUIRED", missing.Code);

        var store = new Store
        {
            Name = $"Mağaza {Guid.NewGuid():N}",
            Code = $"STORE-{Guid.NewGuid():N}",
            IsActive = true,
            Accounts =
            [
                new StoreAccount
                {
                    ProviderCode = PaymentProviderCodes.Paratika,
                    Currency = CurrencyCodes.Try,
                    MerchantId = "merchant",
                    MerchantUser = "user",
                    ProtectedMerchantPassword = "protected",
                    ValidFrom = DateTime.UtcNow,
                    IsActive = true
                }
            ]
        };
        _context.Stores.Add(store);
        await _context.SaveChangesAsync();
        _context.PaymentStoreRoutings.Add(new PaymentStoreRouting
        {
            ChargeTypeId = id,
            StoreId = store.Id,
            IsActive = true
        });
        await _context.SaveChangesAsync();

        Assert.True(await service.ToggleStatusAsync(new ToggleChargeTypeStatusInput(id)));
    }

    [Fact]
    public async Task Update_ShouldAlsoBlockPassiveToActiveWithoutDefault()
    {
        var routingRepository = new PaymentStoreRoutingRepository(_context);
        var service = new ChargeTypeService(
            new ChargeTypeRepository(_context),
            new ReservationRateOverrideRepository(_context),
            routingRepository,
            new UnitOfWork(_context), new TestOperationalPolicyProvider());
        var name = $"Güncellenecek {Guid.NewGuid():N}";
        var id = await service.CreateAsync(new CreateInput(name, ChargeTypeBehavior.UserManual, 998));

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.UpdateAsync(
            new EditInput(id, name, ChargeTypeBehavior.UserManual, 998, true)));

        Assert.Equal("CHARGE_TYPE_DEFAULT_STORE_REQUIRED", exception.Code);
    }

    [Fact]
    public async Task Update_ShouldNotDeactivateAnySystemChargeType()
    {
        var systemChargeType = new ChargeType
        {
            Name = $"Sistem Borç Tipi {Guid.NewGuid():N}",
            Code = $"SYS-{Guid.NewGuid():N}",
            Behavior = ChargeTypeBehavior.MonthlyFixed,
            SortOrder = 997,
            IsSystem = true,
            IsActive = true
        };
        _context.ChargeTypes.Add(systemChargeType);
        await _context.SaveChangesAsync();

        var service = new ChargeTypeService(
            new ChargeTypeRepository(_context),
            new ReservationRateOverrideRepository(_context),
            new PaymentStoreRoutingRepository(_context),
            new UnitOfWork(_context), new TestOperationalPolicyProvider());

        var exception = await Assert.ThrowsAsync<BusinessException>(() => service.UpdateAsync(
            new EditInput(
                systemChargeType.Id,
                systemChargeType.Name,
                systemChargeType.Behavior,
                systemChargeType.SortOrder,
                false)));

        Assert.Equal("CHARGE_TYPE_SYSTEM_DEACTIVATION_FORBIDDEN", exception.Code);
        _context.ChangeTracker.Clear();
        Assert.True((await _context.ChargeTypes.SingleAsync(type => type.Id == systemChargeType.Id)).IsActive);
    }

    [Fact]
    public async Task Update_ShouldKeepSystemChargeTypeCodeWhenRenamed()
    {
        var originalCode = $"SYS_{Guid.NewGuid():N}";
        var systemChargeType = new ChargeType
        {
            Name = $"Sistem Borç Tipi {Guid.NewGuid():N}",
            Code = originalCode,
            Behavior = ChargeTypeBehavior.MonthlyFixed,
            SortOrder = 996,
            IsSystem = true,
            IsActive = true
        };
        _context.ChargeTypes.Add(systemChargeType);
        await _context.SaveChangesAsync();

        var service = new ChargeTypeService(
            new ChargeTypeRepository(_context),
            new ReservationRateOverrideRepository(_context),
            new PaymentStoreRoutingRepository(_context),
            new UnitOfWork(_context), new TestOperationalPolicyProvider());
        var newName = $"Yeni Ad {Guid.NewGuid():N}";

        await service.UpdateAsync(
            new EditInput(systemChargeType.Id, newName, systemChargeType.Behavior, systemChargeType.SortOrder, true));

        _context.ChangeTracker.Clear();
        var updated = await _context.ChargeTypes.SingleAsync(type => type.Id == systemChargeType.Id);
        Assert.Equal(newName, updated.Name);
        Assert.Equal(originalCode, updated.Code);
    }

    [Fact]
    public async Task OnlinePaymentDisabled_ShouldActivateChargeTypeWithoutDefaultRouting()
    {
        var service = new ChargeTypeService(
            new ChargeTypeRepository(_context),
            new ReservationRateOverrideRepository(_context),
            new PaymentStoreRoutingRepository(_context),
            new UnitOfWork(_context),
            new TestOperationalPolicyProvider(new OperationalPolicySettings { OnlinePaymentEnabled = false }));
        var toggledName = $"Mağazasız Borç {Guid.NewGuid():N}";
        var editedName = $"Mağazasız Borç {Guid.NewGuid():N}";

        var toggledId = await service.CreateAsync(new CreateInput(toggledName, ChargeTypeBehavior.UserManual, 995));
        var editedId = await service.CreateAsync(new CreateInput(editedName, ChargeTypeBehavior.UserManual, 994));
        await service.ToggleStatusAsync(new ToggleChargeTypeStatusInput(toggledId));
        await service.UpdateAsync(new EditInput(editedId, editedName, ChargeTypeBehavior.UserManual, 994, true));

        Assert.True((await _context.ChargeTypes.AsNoTracking().SingleAsync(item => item.Id == toggledId)).IsActive);
        Assert.True((await _context.ChargeTypes.AsNoTracking().SingleAsync(item => item.Id == editedId)).IsActive);
    }
}
