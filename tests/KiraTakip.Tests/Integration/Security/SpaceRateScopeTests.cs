using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Pricing;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Repositories.Pricing;
using KiraTakip.Repositories.Spaces;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Pricing;
using KiraTakip.Services.Spaces;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class SpaceRateScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string Forbidden = "Space.Forbidden";

    private async Task<(ScopeMatrix Matrix, ChargeType RateType, int CategoryId)> SeedRatesAsync()
    {
        var matrix = await SeedAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var rateType = new ChargeType
        {
            Name = $"Tarife Borç {suffix}",
            Code = $"SRT_{suffix}",
            IsActive = true,
            Behavior = ChargeTypeBehavior.MonthlyFixed
        };
        Ctx.ChargeTypes.Add(rateType);
        await Ctx.SaveChangesAsync();
        return (matrix, rateType, matrix.A1.Tenant.TenantCategoryId);
    }

    private SpaceRateService Rates(PermissionScopeContext scope) => new SpaceTestServices(Ctx, scope).Rates;

    private static SpaceRateInput Input(Space space, int categoryId, int chargeTypeId, decimal value = 100m)
        => new(space.Id, categoryId, chargeTypeId, CalculationMethod.Fixed, value, 20m);

    private Task<int> RateCountAsync(int spaceId)
        => Ctx.SpaceRates.CountAsync(rate => rate.SpaceId == spaceId);

    [Fact]
    public async Task GetList_OutOfScopeSpace_IsForbidden()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        await SpaceTestSeed.AddRateAsync(Ctx, matrix.RootB, categoryId, rateType.Id, 100m);

        await ScopeAssert.RejectsAsync(() => Rates(matrix.ScopeA()).GetListAsync(new GetSpaceRatesInput(matrix.RootB.Id)), ErrorType.Forbidden, Forbidden);
        await ScopeAssert.RejectsAsync(() => Rates(matrix.ScopeA()).GetListAsync(new GetSpaceRatesInput(matrix.PrefixRoot.Id)), ErrorType.Forbidden, Forbidden);
        await ScopeAssert.RejectsAsync(() => Rates(matrix.ScopeNone()).GetListAsync(new GetSpaceRatesInput(matrix.ChildA1.Id)), ErrorType.Forbidden, Forbidden);
    }

    [Fact]
    public async Task GetList_InScopeSpace_ReturnsRates_GlobalSeesAny()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        await SpaceTestSeed.AddRateAsync(Ctx, matrix.ChildA1, categoryId, rateType.Id, 100m);
        await SpaceTestSeed.AddRateAsync(Ctx, matrix.RootB, categoryId, rateType.Id, 200m);

        Assert.Single(await Rates(matrix.ScopeA1()).GetListAsync(new GetSpaceRatesInput(matrix.ChildA1.Id)));
        Assert.Single(await Rates(matrix.ScopeGlobal()).GetListAsync(new GetSpaceRatesInput(matrix.RootB.Id)));
    }

    [Fact]
    public async Task Save_OutOfScopeSpace_IsForbiddenAndDbUnchanged()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();

        foreach (var hidden in new[] { matrix.RootB, matrix.PrefixRoot, matrix.ChildA2 })
        {
            await ScopeAssert.RejectsAsync(
                () => Rates(matrix.ScopeA1()).SaveAsync(Input(hidden, categoryId, rateType.Id)),
                ErrorType.Forbidden, Forbidden);
            Assert.Equal(0, await RateCountAsync(hidden.Id));
        }
    }

    [Fact]
    public async Task Save_InScopeSpace_Succeeds_GlobalSavesAny()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();

        await Rates(matrix.ScopeA1()).SaveAsync(Input(matrix.ChildA1, categoryId, rateType.Id));
        await Rates(matrix.ScopeGlobal()).SaveAsync(Input(matrix.RootB, categoryId, rateType.Id));

        Assert.Equal(1, await RateCountAsync(matrix.ChildA1.Id));
        Assert.Equal(1, await RateCountAsync(matrix.RootB.Id));
    }

    [Fact]
    public async Task Save_NotRentableSpace_Succeeds()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        matrix.ChildA1.Usage = SpaceUsage.NotRentable;
        await Ctx.SaveChangesAsync();

        await Rates(matrix.ScopeA1()).SaveAsync(Input(matrix.ChildA1, categoryId, rateType.Id));

        Assert.Equal(1, await RateCountAsync(matrix.ChildA1.Id));
    }

    [Fact]
    public async Task Delete_OutOfScopeSpace_IsForbiddenAndRateKept()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        var rate = await SpaceTestSeed.AddRateAsync(Ctx, matrix.RootB, categoryId, rateType.Id, 100m);

        await ScopeAssert.RejectsAsync(
            () => Rates(matrix.ScopeA1()).DeleteAsync(new DeleteSpaceRateInput(matrix.RootB.Id, rate.Id)), ErrorType.Forbidden, Forbidden);
        await ScopeAssert.RejectsAsync(
            () => Rates(matrix.ScopeNone()).DeleteAsync(new DeleteSpaceRateInput(matrix.RootB.Id, rate.Id)), ErrorType.Forbidden, Forbidden);

        Assert.Equal(1, await RateCountAsync(matrix.RootB.Id));
    }

    [Fact]
    public async Task Delete_RateOfOutOfScopeSpaceThroughAuthorizedSpace_IsNotFoundAndRateKept()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        var foreignRate = await SpaceTestSeed.AddRateAsync(Ctx, matrix.RootB, categoryId, rateType.Id, 100m);

        await ScopeAssert.RejectsAsync(
            () => Rates(matrix.ScopeA1()).DeleteAsync(new DeleteSpaceRateInput(matrix.ChildA1.Id, foreignRate.Id)), ErrorType.NotFound);

        Assert.Equal(1, await RateCountAsync(matrix.RootB.Id));
    }

    [Fact]
    public async Task Delete_CrossRateIdBetweenTwoAuthorizedSpaces_IsRejectedAndRateKept()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        var rateOfA2 = await SpaceTestSeed.AddRateAsync(Ctx, matrix.ChildA2, categoryId, rateType.Id, 100m);

        await ScopeAssert.RejectsAsync(
            () => Rates(matrix.ScopeA()).DeleteAsync(new DeleteSpaceRateInput(matrix.ChildA1.Id, rateOfA2.Id)), ErrorType.NotFound);

        Assert.Equal(1, await RateCountAsync(matrix.ChildA2.Id));
    }

    [Fact]
    public async Task Delete_OwnRateInScope_Succeeds()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        var rate = await SpaceTestSeed.AddRateAsync(Ctx, matrix.ChildA1, categoryId, rateType.Id, 100m);

        await Rates(matrix.ScopeA1()).DeleteAsync(new DeleteSpaceRateInput(matrix.ChildA1.Id, rate.Id));

        Assert.Equal(0, await RateCountAsync(matrix.ChildA1.Id));
    }

    [Fact]
    public async Task Resolve_LeafOnlyScope_UsesRateFromAncestorAboveScope()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        await SpaceTestSeed.AddRateAsync(Ctx, matrix.RootA, categoryId, rateType.Id, 150m);
        var resolver = new SpaceRateResolver(
            new SpaceRepository(Ctx, TestBusinessClock.Create()), new SpaceRateRepository(Ctx), new RateScheduleRepository(Ctx));

        var snapshot = await resolver.ResolveAsync(new ResolveSpaceRateInput(matrix.ChildA1.Id, categoryId, rateType.Id, new DateTime(2026, 5, 1)));

        Assert.NotNull(snapshot);
        Assert.Equal(150m, snapshot!.UnitValue);
        Assert.Equal(LineItemSourceType.SpaceRate, snapshot.SourceType);
    }

    [Fact]
    public async Task NumericPrefixScope_HidesPrefixRootRates()
    {
        var (matrix, rateType, categoryId) = await SeedRatesAsync();
        var rate = await SpaceTestSeed.AddRateAsync(Ctx, matrix.PrefixRoot, categoryId, rateType.Id, 100m);
        var service = Rates(matrix.ScopeNumericPrefix());

        await ScopeAssert.RejectsAsync(() => service.GetListAsync(new GetSpaceRatesInput(matrix.PrefixRoot.Id)), ErrorType.Forbidden, Forbidden);
        await ScopeAssert.RejectsAsync(
            () => service.SaveAsync(Input(matrix.PrefixRoot, categoryId, rateType.Id, 300m)), ErrorType.Forbidden, Forbidden);
        await ScopeAssert.RejectsAsync(
            () => service.DeleteAsync(new DeleteSpaceRateInput(matrix.PrefixRoot.Id, rate.Id)), ErrorType.Forbidden, Forbidden);

        Assert.Equal(1, await RateCountAsync(matrix.PrefixRoot.Id));
    }
}
