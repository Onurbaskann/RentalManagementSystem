using KiraTakip.Models.Common;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Tests.Integration.Security;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.Spaces;

[Collection("Database collection")]
public sealed class SpaceRootPageTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private readonly string _uid = NewUid();

    private SpaceTestServices Global => new(Ctx);

    private async Task<int> NewTypeAsync()
        => await Global.Types.CreateAsync(TypeInput($"ZP{_uid}", $"Tur {_uid}"));

    private async Task<int> NewRootAsync(int typeId, string code, SpaceAddressInput? address = null, SpaceUsage usage = SpaceUsage.Rentable)
        => (await Global.Spaces.CreateAsync(new CreateSpaceInput(
            null, typeId, code, $"Ad {code}", 1, null, 100m, usage, false, false, address ?? Address))).Id;

    private async Task<int> AddChildAsync(int parentId, int typeId, string code, SpaceUsage usage = SpaceUsage.Rentable)
        => (await Global.Spaces.CreateAsync(Child(parentId, typeId, code, 10m, usage))).Id;

    private static TableQuery Query(string? q = null, int page = 1, int size = 10)
        => new() { Q = q, Page = page, Size = size };

    [Fact]
    public async Task RootPage_SearchMatchesNameCodeCityAndDistrict()
    {
        var typeId = await NewTypeAsync();
        var city = $"Sehir{_uid}";
        var district = $"Ilce{_uid}";
        var id = await NewRootAsync(typeId, $"ZR{_uid}", new SpaceAddressInput(city, district, "Mah", "Adres"));
        var other = await NewRootAsync(typeId, $"ZO{_uid}");

        foreach (var term in new[] { $"ZR{_uid}", $"Ad ZR{_uid}", city, district })
        {
            var page = await Global.Spaces.GetRootPageAsync(Query(term));
            var card = Assert.Single(page.Roots.Items);
            Assert.Equal(id, card.Id);
            Assert.Equal(city, card.City);
            Assert.Equal(district, card.District);
        }

        Assert.Equal(other, Assert.Single((await Global.Spaces.GetRootPageAsync(Query($"ZO{_uid}"))).Roots.Items).Id);
        Assert.Empty((await Global.Spaces.GetRootPageAsync(Query($"yok{_uid}"))).Roots.Items);
    }

    [Fact]
    public async Task RootPage_SearchMatchesSpaceTypeName()
    {
        var typeId = await NewTypeAsync();
        var id = await NewRootAsync(typeId, $"ZT{_uid}");

        Assert.Equal(id, Assert.Single((await Global.Spaces.GetRootPageAsync(Query($"Tur {_uid}"))).Roots.Items).Id);
    }

    [Fact]
    public async Task RootPage_PagesInSqlWithTotalAndSkip()
    {
        var typeId = await NewTypeAsync();
        var ids = new List<int>();
        foreach (var suffix in new[] { "A", "B", "C" })
            ids.Add(await NewRootAsync(typeId, $"ZP{_uid}{suffix}"));

        var first = await Global.Spaces.GetRootPageAsync(Query($"ZP{_uid}", page: 1, size: 2));
        var second = await Global.Spaces.GetRootPageAsync(Query($"ZP{_uid}", page: 2, size: 2));

        Assert.Equal(3, first.Roots.Total);
        Assert.Equal(ids.Take(2), first.Roots.Items.Select(r => r.Id));
        Assert.Equal(ids.Skip(2), second.Roots.Items.Select(r => r.Id));
        Assert.Equal(2, second.Roots.Page);
        Assert.Equal(2, first.Roots.Size);
    }

    [Fact]
    public async Task RootPage_GlobalUserCanCreateRoot()
    {
        Assert.True((await Global.Spaces.GetRootPageAsync(Query("zzz-yok"))).CanCreateRoot);
        Assert.True(await Global.Spaces.CanCreateRootAsync());
    }

    [Fact]
    public async Task RootPage_NarrowScope_SeesOnlyVisibleRootWithoutAddressAndCannotCreateRoot()
    {
        var matrix = await SeedAsync();

        var leafScope = await new SpaceTestServices(Ctx, matrix.ScopeA1()).Spaces.GetRootPageAsync(Query(size: 200));
        var rootScope = await new SpaceTestServices(Ctx, matrix.ScopeA()).Spaces.GetRootPageAsync(Query(size: 200));

        var leafCard = Assert.Single(leafScope.Roots.Items);
        Assert.Equal(matrix.ChildA1.Id, leafCard.Id);
        Assert.Null(leafCard.City);
        Assert.False(leafScope.CanCreateRoot);
        Assert.Equal(1, leafScope.Roots.Total);

        Assert.Equal(matrix.RootA.Id, Assert.Single(rootScope.Roots.Items).Id);
        Assert.False(rootScope.CanCreateRoot);
        Assert.False(await new SpaceTestServices(Ctx, matrix.ScopeA()).Spaces.CanCreateRootAsync());
    }

    [Fact]
    public async Task RootPage_NarrowScopeWithoutRoots_IsEmpty()
    {
        var matrix = await SeedAsync();

        var page = await new SpaceTestServices(Ctx, matrix.ScopeNone()).Spaces.GetRootPageAsync(Query(size: 200));

        Assert.Empty(page.Roots.Items);
        Assert.Equal(0, page.Roots.Total);
    }

    [Fact]
    public async Task RootPage_CountsOnlyActiveLeafRentableSpaces()
    {
        var typeId = await NewTypeAsync();
        var root = await NewRootAsync(typeId, $"ZL{_uid}");
        var floor = await AddChildAsync(root, typeId, "F");
        await AddChildAsync(floor, typeId, "L1");
        await AddChildAsync(floor, typeId, "L2");
        await AddChildAsync(floor, typeId, "N1", SpaceUsage.NotRentable);

        var card = Assert.Single((await Global.Spaces.GetRootPageAsync(Query($"ZL{_uid}"))).Roots.Items);

        Assert.Equal(2, card.Occupancy.RentableCount);
        Assert.Equal(2, card.Occupancy.Empty);
        Assert.Equal(1, card.ChildCount);
    }

    [Fact]
    public async Task RootPage_RentableRootWithoutChildrenCountsItself()
    {
        var typeId = await NewTypeAsync();
        await NewRootAsync(typeId, $"ZS{_uid}");

        var card = Assert.Single((await Global.Spaces.GetRootPageAsync(Query($"ZS{_uid}"))).Roots.Items);

        Assert.Equal(1, card.Occupancy.RentableCount);
        Assert.Equal(0, card.ChildCount);
    }
}
