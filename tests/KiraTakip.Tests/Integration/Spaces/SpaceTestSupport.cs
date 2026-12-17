using KiraTakip.Models.Entities;
using KiraTakip.Data;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Catalog;
using KiraTakip.Repositories.Charges;
using KiraTakip.Repositories.Identity;
using KiraTakip.Repositories.Leases;
using KiraTakip.Repositories.Reservations;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Spaces;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Spaces;

internal sealed class NoOpScopeCacheInvalidator : IPermissionScopeCacheInvalidator
{
    public void InvalidateAfterCommit(string userId)
    {
    }

    public void InvalidateManyAfterCommit(IEnumerable<string> userIds)
    {
    }
}

internal sealed class SpaceTestServices(ApplicationDbContext ctx, PermissionScopeContext? scope = null)
{
    private readonly PermissionScopeContext _scope = scope ?? TestScopes.Global();

    public static SpaceOccupancyService Occupancy(ApplicationDbContext ctx)
        => new(
            new SpaceRepository(ctx, TestBusinessClock.Create()),
            new LeaseRepository(ctx, TestBusinessClock.Create()),
            new PreAllocationRepository(ctx, TestBusinessClock.Create()),
            TestBusinessClock.Create());

    public SpaceService Spaces => new(
        new SpaceRepository(ctx, TestBusinessClock.Create()),
        new SpaceTypeRepository(ctx),
        new SpaceLockRepository(ctx),
        new UserPermissionScopeRepository(ctx),
        new NoOpScopeCacheInvalidator(),
        _scope,
        new UnitOfWork(ctx),
        new DummyCurrentUserContext(),
        TestBusinessClock.Create(),
        Occupancy(ctx),
        new ReservationRateOverrideRepository(ctx));

    public SpaceTypeService Types { get; } = new(
        new SpaceTypeRepository(ctx),
        new SpaceAttributeRepository(ctx),
        new SpaceRepository(ctx, TestBusinessClock.Create()),
        new UnitOfWork(ctx));

    public SpaceAttributeService Attributes => new(
        new SpaceAttributeRepository(ctx),
        new SpaceRepository(ctx, TestBusinessClock.Create()),
        _scope,
        new UnitOfWork(ctx));

    public SpaceRateService Rates => new(
        new SpaceRateRepository(ctx),
        new SpaceRepository(ctx, TestBusinessClock.Create()),
        new CategoryRepository(ctx),
        new ChargeTypeRepository(ctx),
        _scope,
        new KiraTakip.Services.Pricing.ReferenceRateService(new KiraTakip.Repositories.Pricing.ReferenceRateRepository(ctx), new UnitOfWork(ctx)),
        new UnitOfWork(ctx));
}

internal static class SpaceTestData
{
    public static SpaceAddressInput Address { get; } = new("Ankara", "Cankaya", "Test Mah.", "Test Sk. 1");

    public static SpaceAddressInput Blank { get; } = new("", " ", "", "");

    public static SpaceTypeInput TypeInput(string code, string name = "Test Turu")
        => new(code, name, 1, SpaceUsage.Rentable, null);

    public static CreateSpaceInput Root(int typeId, string code, decimal area = 100m, SpaceUsage usage = SpaceUsage.Rentable)
        => new(null, typeId, code, $"Ad {code}", 1, null, area, usage, Address);

    public static CreateSpaceInput Child(int parentId, int typeId, string code, decimal area = 10m, SpaceUsage usage = SpaceUsage.Rentable)
        => new(parentId, typeId, code, $"Ad {code}", 1, null, area, usage, null);

    public static UpdateSpaceInput Update(Space space)
        => new(space.Id, space.ParentId, space.SpaceTypeId, space.Name, space.SortOrder, space.Description,
            space.Area, space.Usage);

    public static string NewUid() => Guid.NewGuid().ToString("N")[..8];

    public static async Task<BusinessException> AssertBusinessErrorAsync(Func<Task> action, string code)
    {
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(action);
        Assert.Equal(code, exception.Code);
        return exception;
    }
}
