using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Payments;
using KiraTakip.Repositories.Leases;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Identity;
using Microsoft.EntityFrameworkCore.Storage;
using KiraTakip.Models.Dtos.Charge;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class TenantChargeAuthorizationTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public TenantChargeAuthorizationTests(DatabaseFixture fixture)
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

    private ChargeService CreateService(PermissionScopeContext? scope = null)
    {
        return new(new ChargeRepository(_context),
                   new PaymentAllocationRepository(_context),
                   new LeaseRepository(_context, TestBusinessClock.Create()),
                   new ChargeLineItemRepository(_context),
                   scope ?? TestScopes.Global(),
                   new UnitOfWork(_context), TestBusinessClock.Create());
    }

    private async Task<(Space Space, Tenant Tenant, Tenant OtherTenant, Charge Charge)> SeedAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenant = new Tenant { TenantCategory = TestTenantCategory.New(), Name = $"Yetki Testi Kiracı {suffix}", TenantNo = $"AUTH-{suffix}" };
        var otherTenant = new Tenant { TenantCategory = TestTenantCategory.New(), Name = $"Diğer Kiracı {suffix}", TenantNo = $"AUTHB-{suffix}" };

        _context.Tenants.AddRange(tenant, otherTenant);
        await _context.SaveChangesAsync();

        var space = await SpaceTestSeed.AddRootAsync(_context, $"Yetki Testi Ofis {suffix}", 50);

        var charge = new Charge
        {
            ChargeNo = $"TEST-{Guid.NewGuid():N}"[..20],
            TenantId = tenant.Id,
            SpaceId = space.Id,
            PeriodStart = new DateTime(2026, 1, 1),
            PeriodEnd = new DateTime(2026, 1, 31),
            DueDate = new DateTime(2026, 2, 5),
            ExpectedAmount = 1000m,
            TotalAmount = 1000m,
            PaidAmount = 0m,
            Status = ChargeStatus.Pending
        };
        _context.Charges.Add(charge);
        await _context.SaveChangesAsync();

        return (space, tenant, otherTenant, charge);
    }

    [Fact]
    public async Task GetTenantDetailsAsync_DifferentTenant_ThrowsNotFound()
    {
        var seed = await SeedAsync();
        var service = CreateService();

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            service.GetTenantDetailsAsync(new GetTenantChargeDetailsInput(
                seed.Charge.Id, seed.OtherTenant.Id)));

        Assert.Equal("TENANT_CHARGE_NOT_FOUND", exception.Code);
    }

    [Fact]
    public async Task GetTenantDetailsAsync_OutsideUnitScope_ThrowsNotFound()
    {
        var seed = await SeedAsync();
        var service = CreateService(TestScopes.For());

        var exception = await Assert.ThrowsAsync<BusinessException>(() =>
            service.GetTenantDetailsAsync(new GetTenantChargeDetailsInput(
                seed.Charge.Id, seed.Tenant.Id)));

        Assert.Equal("TENANT_CHARGE_NOT_FOUND", exception.Code);
    }

    [Fact]
    public async Task GetTenantDetailsAsync_SameTenantWithinScope_Succeeds()
    {
        var seed = await SeedAsync();
        var service = CreateService(TestScopes.For(seed.Space.Path));

        var details = await service.GetTenantDetailsAsync(new GetTenantChargeDetailsInput(
            seed.Charge.Id,
            seed.Tenant.Id));

        Assert.Equal(seed.Charge.Id, details.Id);
    }

    [Fact]
    public async Task GetTenantDetailsAsync_SameTenantGlobalAccess_Succeeds()
    {
        var seed = await SeedAsync();
        var service = CreateService();

        var details = await service.GetTenantDetailsAsync(new GetTenantChargeDetailsInput(
            seed.Charge.Id, seed.Tenant.Id));

        Assert.Equal(seed.Charge.Id, details.Id);
    }
}
