using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Lease;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Data;
using KiraTakip.Repositories;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Repositories.Tenants;
using KiraTakip.Services.Charges;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Pricing;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class ChargeGenerationScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private static readonly DateTime Period = new(2026, 5, 1);

    private ChargeGenerationService Service(PermissionScopeContext scope)
        => new(
            new ChargeRepository(Ctx),
            new ChargeTypeRepository(Ctx),
            new UnitOfWork(Ctx),
            new RateResolverService(
                new LeaseRateRepository(Ctx),
                new SpaceRateResolver(
                    new SpaceRepository(Ctx, TestBusinessClock.Create()),
                    new SpaceRateRepository(Ctx),
                    new RateScheduleRepository(Ctx)),
                new LeaseRepository(Ctx, TestBusinessClock.Create()),
                new TenantRepository(Ctx, TestBusinessClock.Create())),
            new LeaseRepository(Ctx, TestBusinessClock.Create()),
            new LeaseRateRepository(Ctx),
            new SpaceRepository(Ctx, TestBusinessClock.Create()),
            new TenantRepository(Ctx, TestBusinessClock.Create()),
            scope, TestBusinessClock.Create(), new ChargeLineItemRepository(Ctx));

    private async Task<(ScopeMatrix Matrix, ChargeType RateType)> SeedWithAncestorRateAsync()
    {
        var matrix = await SeedAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var rateType = new ChargeType
        {
            Name = $"Kapsam Aidat {suffix}",
            Code = $"SAI_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.MonthlyFixed
        };
        Ctx.ChargeTypes.Add(rateType);
        await Ctx.SaveChangesAsync();
        await SpaceTestSeed.AddRateAsync(Ctx, matrix.RootA, matrix.A1.Tenant.TenantCategoryId, rateType.Id, 100m);
        return (matrix, rateType);
    }

    private async Task<int> MissingTenantIdAsync()
        => (await Ctx.Tenants.IgnoreQueryFilters().MaxAsync(tenant => tenant.Id)) + 100_000;

    [Fact]
    public async Task Compose_NarrowUserWithOutOfScopeTenant_FailsLikeNonexistentTenant()
    {
        var matrix = await SeedAsync();
        var service = Service(matrix.ScopeA1());
        var missingTenantId = await MissingTenantIdAsync();

        var outOfScope = await ScopeAssert.RejectsAsync(
            () => service.ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(matrix.ChildA1.Id, matrix.B.Tenant.Id, Period)),
            ErrorType.NotFound, "Tenant.NotFound");
        var missing = await ScopeAssert.RejectsAsync(
            () => service.ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(matrix.ChildA1.Id, missingTenantId, Period)),
            ErrorType.NotFound, "Tenant.NotFound");

        Assert.Equal(missing.GetType(), outOfScope.GetType());
        Assert.Equal(missing.Message, outOfScope.Message);
    }

    [Fact]
    public async Task Compose_NarrowUserWithInScopeTenant_ProducesPreviewFromAncestorRate()
    {
        var (matrix, rateType) = await SeedWithAncestorRateAsync();

        var previews = await Service(matrix.ScopeA1())
            .ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(matrix.ChildA1.Id, matrix.A1.Tenant.Id, Period));

        var preview = Assert.Single(previews, item => item.ChargeTypeId == rateType.Id);
        Assert.True(preview.IsRateFound);
        Assert.Equal(100m, preview.UnitValue);
    }

    [Fact]
    public async Task Compose_GlobalUserWithAnyTenant_Succeeds()
    {
        var matrix = await SeedAsync();

        var previews = await Service(matrix.ScopeGlobal())
            .ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(matrix.RootB.Id, matrix.B.Tenant.Id, Period));

        Assert.NotEmpty(previews);
    }

    [Fact]
    public async Task Compose_NarrowUserWithOutOfScopeSpace_IsForbidden()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA1())
                .ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(matrix.RootB.Id, matrix.A1.Tenant.Id, Period)),
            ErrorType.Forbidden, "Lease.SpaceOutOfScope");
    }

    [Fact]
    public async Task Compose_ZeroRootScope_IsForbiddenForSpace()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeNone())
                .ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(matrix.ChildA1.Id, matrix.A1.Tenant.Id, Period)),
            ErrorType.Forbidden, "Lease.SpaceOutOfScope");
    }

    [Fact]
    public async Task Compose_LeaseWithMismatchedTenant_IsRejected()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeGlobal()).ComposeLineItemsAsync(
                new ComposeLeaseLineItemsInput(matrix.ChildA1.Id, matrix.A2.Tenant.Id, Period, matrix.A1.Lease.Id)),
            ErrorType.Failure, "Lease.PricingContextMismatch");
    }

    [Fact]
    public async Task Compose_LeaseWithMismatchedSpace_IsRejected()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeA()).ComposeLineItemsAsync(
                new ComposeLeaseLineItemsInput(matrix.ChildA2.Id, matrix.A1.Tenant.Id, Period, matrix.A1.Lease.Id)),
            ErrorType.Failure, "Lease.PricingContextMismatch");
    }

    [Fact]
    public async Task Compose_UnknownLease_IsNotFound()
    {
        var matrix = await SeedAsync();
        var missingLeaseId = (await Ctx.Leases.IgnoreQueryFilters().MaxAsync(lease => lease.Id)) + 100_000;

        await ScopeAssert.RejectsAsync(
            () => Service(matrix.ScopeGlobal()).ComposeLineItemsAsync(
                new ComposeLeaseLineItemsInput(matrix.ChildA1.Id, matrix.A1.Tenant.Id, Period, missingLeaseId)),
            ErrorType.NotFound, "Lease.NotFound");
    }

    [Fact]
    public async Task ComposeCore_UninitializedReader_DoesNotReadScope()
    {
        var matrix = await SeedAsync();
        var service = Service(TestScopes.Uninitialized());

        var previews = await service.ComposeLineItemsCoreAsync(
            new ComposeLeaseLineItemsInput(matrix.RootB.Id, matrix.B.Tenant.Id, Period, matrix.B.Lease.Id));

        Assert.NotNull(previews);
    }

    [Fact]
    public async Task Compose_UninitializedReader_FailsClosed()
    {
        var matrix = await SeedAsync();
        var service = Service(TestScopes.Uninitialized());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ComposeLineItemsAsync(new ComposeLeaseLineItemsInput(matrix.RootB.Id, matrix.B.Tenant.Id, Period)));
    }
}
