using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests.Integration.Security;

[Collection("Database collection")]
public sealed class SpaceScopeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string Forbidden = "Space.Forbidden";

    private Task<string> StoredNameAsync(int spaceId)
        => Ctx.Spaces.AsNoTracking().Where(space => space.Id == spaceId).Select(space => space.Name).SingleAsync();

    [Fact]
    public async Task Roots_GlobalUser_SeesAllRoots()
    {
        var matrix = await SeedAsync();

        var roots = await new SpaceTestServices(Ctx, matrix.ScopeGlobal()).Spaces.GetRootsAsync();

        ScopeAssert.Contains(roots.Select(row => row.Id), matrix.RootA.Id, matrix.RootB.Id, matrix.PrefixRoot.Id);
    }

    [Fact]
    public async Task Roots_RootScope_SeesOnlyOwnRootNotSiblingOrNumericPrefixRoot()
    {
        var matrix = await SeedAsync();

        var roots = await new SpaceTestServices(Ctx, matrix.ScopeA()).Spaces.GetRootsAsync();

        ScopeAssert.Exactly(roots.Select(row => row.Id), matrix.RootA.Id);
    }

    [Fact]
    public async Task Roots_LeafScope_ShowsLeafAsEntryPointWithoutSibling()
    {
        var matrix = await SeedAsync();

        var roots = await new SpaceTestServices(Ctx, matrix.ScopeA1()).Spaces.GetRootsAsync();

        ScopeAssert.Exactly(roots.Select(row => row.Id), matrix.ChildA1.Id);
    }

    [Fact]
    public async Task Roots_ZeroRootScope_SeesNothing()
    {
        var matrix = await SeedAsync();

        Assert.Empty(await new SpaceTestServices(Ctx, matrix.ScopeNone()).Spaces.GetRootsAsync());
    }

    [Fact]
    public async Task GetDetail_RootScope_ReturnsSubtreeAndRejectsSiblingAndNumericPrefixRoot()
    {
        var matrix = await SeedAsync();
        var spaces = new SpaceTestServices(Ctx, matrix.ScopeA()).Spaces;

        Assert.Equal(matrix.RootA.Id, (await spaces.GetDetailAsync(new GetSpaceDetailInput(matrix.RootA.Id))).Id);
        Assert.Equal(matrix.ChildA2.Id, (await spaces.GetDetailAsync(new GetSpaceDetailInput(matrix.ChildA2.Id))).Id);
        foreach (var hidden in new[] { matrix.RootB.Id, matrix.PrefixRoot.Id })
            await ScopeAssert.RejectsAsync(() => spaces.GetDetailAsync(new GetSpaceDetailInput(hidden)), ErrorType.Forbidden, Forbidden);
    }

    [Fact]
    public async Task GetDetail_LeafScope_RejectsSiblingAndAncestorAboveScope()
    {
        var matrix = await SeedAsync();
        var spaces = new SpaceTestServices(Ctx, matrix.ScopeA1()).Spaces;

        Assert.Equal(matrix.ChildA1.Id, (await spaces.GetDetailAsync(new GetSpaceDetailInput(matrix.ChildA1.Id))).Id);
        foreach (var hidden in new[] { matrix.ChildA2.Id, matrix.RootA.Id })
            await ScopeAssert.RejectsAsync(() => spaces.GetDetailAsync(new GetSpaceDetailInput(hidden)), ErrorType.Forbidden, Forbidden);
    }

    [Fact]
    public async Task GetDetail_ZeroRootScope_IsForbidden()
    {
        var matrix = await SeedAsync();

        await ScopeAssert.RejectsAsync(
            () => new SpaceTestServices(Ctx, matrix.ScopeNone()).Spaces.GetDetailAsync(new GetSpaceDetailInput(matrix.ChildA1.Id)),
            ErrorType.Forbidden, Forbidden);
    }

    [Fact]
    public async Task GetDetail_GlobalUser_SeesEverySpace()
    {
        var matrix = await SeedAsync();
        var spaces = new SpaceTestServices(Ctx, matrix.ScopeGlobal()).Spaces;

        foreach (var id in new[] { matrix.RootA.Id, matrix.RootB.Id, matrix.PrefixRoot.Id, matrix.ChildA1.Id })
            Assert.Equal(id, (await spaces.GetDetailAsync(new GetSpaceDetailInput(id))).Id);
    }

    [Fact]
    public async Task GetTree_OutOfScopeSpace_IsForbidden()
    {
        var matrix = await SeedAsync();
        var spaces = new SpaceTestServices(Ctx, matrix.ScopeA1()).Spaces;

        await ScopeAssert.RejectsAsync(() => spaces.GetTreeAsync(new GetSpaceTreeInput(matrix.RootA.Id)), ErrorType.Forbidden, Forbidden);
        await ScopeAssert.RejectsAsync(() => spaces.GetTreeAsync(new GetSpaceTreeInput(matrix.ChildA2.Id)), ErrorType.Forbidden, Forbidden);
        Assert.Equal(matrix.ChildA1.Id, (await spaces.GetTreeAsync(new GetSpaceTreeInput(matrix.ChildA1.Id))).Id);
    }

    [Fact]
    public async Task Update_OutOfScopeSpace_IsForbiddenAndDbUnchanged()
    {
        var matrix = await SeedAsync();
        var spaces = new SpaceTestServices(Ctx, matrix.ScopeA1()).Spaces;

        foreach (var hidden in new[] { matrix.ChildA2, matrix.RootB, matrix.PrefixRoot })
        {
            var originalName = await StoredNameAsync(hidden.Id);
            await ScopeAssert.RejectsAsync(
                () => spaces.UpdateAsync(SpaceTestData.Update(hidden) with { Name = "Yetkisiz ad" }),
                ErrorType.Forbidden, Forbidden);
            Assert.Equal(originalName, await StoredNameAsync(hidden.Id));
        }
    }

    [Fact]
    public async Task Update_ZeroRootScope_IsForbiddenAndDbUnchanged()
    {
        var matrix = await SeedAsync();
        var originalName = await StoredNameAsync(matrix.ChildA1.Id);

        await ScopeAssert.RejectsAsync(
            () => new SpaceTestServices(Ctx, matrix.ScopeNone()).Spaces
                .UpdateAsync(SpaceTestData.Update(matrix.ChildA1) with { Name = "Yetkisiz ad" }),
            ErrorType.Forbidden, Forbidden);

        Assert.Equal(originalName, await StoredNameAsync(matrix.ChildA1.Id));
    }

    [Fact]
    public async Task Update_InScopeSpace_Succeeds()
    {
        var matrix = await SeedAsync();

        await new SpaceTestServices(Ctx, matrix.ScopeA1()).Spaces
            .UpdateAsync(SpaceTestData.Update(matrix.ChildA1) with { Name = "Yetkili ad" });

        Assert.Equal("Yetkili ad", await StoredNameAsync(matrix.ChildA1.Id));
    }

    [Fact]
    public async Task Update_GlobalUser_UpdatesAnySpace()
    {
        var matrix = await SeedAsync();

        await new SpaceTestServices(Ctx, matrix.ScopeGlobal()).Spaces
            .UpdateAsync(SpaceTestData.Update(matrix.ChildA2) with { Name = "Global ad" });

        Assert.Equal("Global ad", await StoredNameAsync(matrix.ChildA2.Id));
    }

    [Fact]
    public async Task NumericPrefixScope_HidesPrefixRoot()
    {
        var matrix = await SeedAsync();
        var spaces = new SpaceTestServices(Ctx, matrix.ScopeNumericPrefix()).Spaces;
        var hidden = matrix.PrefixRoot;
        var originalName = await StoredNameAsync(hidden.Id);

        Assert.DoesNotContain(hidden.Id, (await spaces.GetRootsAsync()).Select(row => row.Id));
        await ScopeAssert.RejectsAsync(() => spaces.GetDetailAsync(new GetSpaceDetailInput(hidden.Id)), ErrorType.Forbidden, Forbidden);
        await ScopeAssert.RejectsAsync(
            () => spaces.UpdateAsync(SpaceTestData.Update(hidden) with { Name = "Yetkisiz ad" }),
            ErrorType.Forbidden, Forbidden);
        Assert.Equal(originalName, await StoredNameAsync(hidden.Id));
    }
}
