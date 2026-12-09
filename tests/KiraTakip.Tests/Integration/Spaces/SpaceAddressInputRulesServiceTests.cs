using KiraTakip.Data;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.Spaces;

[Collection("Database collection")]
public sealed class SpaceAddressInputRulesServiceTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly SpaceTestServices _svc;
    private readonly string _uid = NewUid();

    public SpaceAddressInputRulesServiceTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _svc = new SpaceTestServices(_ctx);
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task<int> NewTypeAsync()
        => await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}", $"Tur {_uid}"));

    public static TheoryData<string, string> TooLongCases() => new()
    {
        { nameof(SpaceAddressInput.City), "Space.CityTooLong" },
        { nameof(SpaceAddressInput.District), "Space.DistrictTooLong" },
        { nameof(SpaceAddressInput.Neighborhood), "Space.NeighborhoodTooLong" },
        { nameof(SpaceAddressInput.Address), "Space.AddressTooLong" }
    };

    private static int MaxLength(string field) => field switch
    {
        nameof(SpaceAddressInput.City) => SpaceAddressInputRules.CityMaxLength,
        nameof(SpaceAddressInput.District) => SpaceAddressInputRules.DistrictMaxLength,
        nameof(SpaceAddressInput.Neighborhood) => SpaceAddressInputRules.NeighborhoodMaxLength,
        _ => SpaceAddressInputRules.AddressMaxLength
    };

    private static SpaceAddressInput With(string field, int length)
    {
        var value = new string('a', length);
        return field switch
        {
            nameof(SpaceAddressInput.City) => Address with { City = value },
            nameof(SpaceAddressInput.District) => Address with { District = value },
            nameof(SpaceAddressInput.Neighborhood) => Address with { Neighborhood = value },
            _ => Address with { Address = value }
        };
    }

    [Theory]
    [MemberData(nameof(TooLongCases))]
    public async Task Create_RootAddressFieldTooLong_RejectedWithoutWrite(string field, string code)
    {
        var typeId = await NewTypeAsync();
        var before = await _ctx.Spaces.CountAsync();

        var input = Root(typeId, $"Z{_uid}A") with { Address = With(field, MaxLength(field) + 1) };
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Spaces.CreateAsync(input));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(before, await _ctx.Spaces.CountAsync());
    }

    [Theory]
    [MemberData(nameof(TooLongCases))]
    public async Task Create_RootAddressFieldAtLimit_Accepted(string field, string code)
    {
        Assert.NotEmpty(code);
        var typeId = await NewTypeAsync();

        var input = Root(typeId, $"Z{_uid}B") with { Address = With(field, MaxLength(field)) };
        var result = await _svc.Spaces.CreateAsync(input);

        Assert.True(result.Id > 0);
    }

    [Theory]
    [MemberData(nameof(TooLongCases))]
    public async Task Create_ChildOptionalAddressFieldTooLong_Rejected(string field, string code)
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}C"))).Id;
        var before = await _ctx.Spaces.CountAsync();

        var input = Child(root, typeId, $"Z{_uid}D") with { Address = With(field, MaxLength(field) + 1) };
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Spaces.CreateAsync(input));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(before, await _ctx.Spaces.CountAsync());
    }

    [Theory]
    [MemberData(nameof(TooLongCases))]
    public async Task UpdateAddress_FieldTooLong_RejectedAndStoredAddressUnchanged(string field, string code)
    {
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}E"))).Id;

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(
            () => _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(root, With(field, MaxLength(field) + 1))));

        Assert.Equal(code, exception.Code);
        Assert.Equal(field, exception.Field);
        _ctx.ChangeTracker.Clear();
        var stored = await _ctx.Set<SpaceAddress>().AsNoTracking().SingleAsync(a => a.SpaceId == root);
        Assert.Equal(Address.City, stored.City);
        Assert.Equal(Address.Address, stored.Address);
    }

    [Theory]
    [MemberData(nameof(TooLongCases))]
    public async Task UpdateAddress_FieldAtLimit_Saved(string field, string code)
    {
        Assert.NotEmpty(code);
        var typeId = await NewTypeAsync();
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}F"))).Id;

        await _svc.Spaces.UpdateAddressAsync(new UpdateSpaceAddressInput(root, With(field, MaxLength(field))));

        _ctx.ChangeTracker.Clear();
        var stored = await _ctx.Set<SpaceAddress>().AsNoTracking().SingleAsync(a => a.SpaceId == root);
        var length = field switch
        {
            nameof(SpaceAddressInput.City) => stored.City.Length,
            nameof(SpaceAddressInput.District) => stored.District.Length,
            nameof(SpaceAddressInput.Neighborhood) => stored.Neighborhood.Length,
            _ => stored.Address.Length
        };
        Assert.Equal(MaxLength(field), length);
    }

    [Fact]
    public async Task Create_DescriptionBoundary()
    {
        var typeId = await NewTypeAsync();
        var ok = await _svc.Spaces.CreateAsync(
            Root(typeId, $"Z{_uid}Q") with { Description = new string('a', SpaceInputRules.DescriptionMaxLength) });
        Assert.True(ok.Id > 0);

        var before = await _ctx.Spaces.CountAsync();
        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Spaces.CreateAsync(
            Root(typeId, $"Z{_uid}R") with { Description = new string('a', SpaceInputRules.DescriptionMaxLength + 1) }));

        Assert.Equal("Space.DescriptionTooLong", exception.Code);
        Assert.Equal("Description", exception.Field);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(before, await _ctx.Spaces.CountAsync());
    }

    [Fact]
    public async Task Create_DescriptionWithTrailingWhitespaceOverRawLimit_RejectedWithoutWrite()
    {
        var typeId = await NewTypeAsync();
        var before = await _ctx.Spaces.CountAsync();

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Spaces.CreateAsync(
            Root(typeId, $"Z{_uid}T") with { Description = new string('a', SpaceInputRules.DescriptionMaxLength) + " " }));

        Assert.Equal("Space.DescriptionTooLong", exception.Code);
        Assert.Equal("Description", exception.Field);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(before, await _ctx.Spaces.CountAsync());
    }

    [Fact]
    public async Task Update_DescriptionWithTrailingWhitespaceOverRawLimit_RejectedWithoutWrite()
    {
        var typeId = await NewTypeAsync();
        var id = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}U"))).Id;
        var space = await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Spaces.UpdateAsync(
            Update(space) with { Description = "  " + new string('d', SpaceInputRules.DescriptionMaxLength) }));

        Assert.Equal("Space.DescriptionTooLong", exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Null((await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Description);
    }

    [Fact]
    public async Task Update_DescriptionBoundary()
    {
        var typeId = await NewTypeAsync();
        var id = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}S"))).Id;
        var space = await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);

        await _svc.Spaces.UpdateAsync(Update(space) with { Description = new string('b', SpaceInputRules.DescriptionMaxLength) });

        var exception = await Assert.ThrowsAsync<BusinessValidationException>(() => _svc.Spaces.UpdateAsync(
            Update(space) with { Description = new string('c', SpaceInputRules.DescriptionMaxLength + 1) }));

        Assert.Equal("Space.DescriptionTooLong", exception.Code);
        Assert.Equal("Description", exception.Field);
        _ctx.ChangeTracker.Clear();
        var stored = await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);
        Assert.Equal(new string('b', SpaceInputRules.DescriptionMaxLength), stored.Description);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task Create_AreaNotPositive_RejectedWithoutWrite(string area)
    {
        var typeId = await NewTypeAsync();
        var before = await _ctx.Spaces.CountAsync();

        var input = Root(typeId, $"Z{_uid}G", decimal.Parse(area, System.Globalization.CultureInfo.InvariantCulture));
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => _svc.Spaces.CreateAsync(input));

        Assert.Equal("Space.AreaNotPositive", exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(before, await _ctx.Spaces.CountAsync());
    }

    public static TheoryData<string, bool> AreaCases() => new()
    {
        { "0.005", false }, { "0.004", false }, { "0.01", true }, { "12.345", false }, { "12.34", true }
    };

    [Theory]
    [MemberData(nameof(AreaCases))]
    public async Task Create_AreaPrecision(string area, bool accepted)
    {
        var typeId = await NewTypeAsync();
        var before = await _ctx.Spaces.CountAsync();
        var input = Root(typeId, $"Z{_uid}P", decimal.Parse(area, System.Globalization.CultureInfo.InvariantCulture));

        if (accepted)
        {
            var result = await _svc.Spaces.CreateAsync(input);
            _ctx.ChangeTracker.Clear();
            Assert.Equal(input.Area, (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == result.Id)).Area);
            return;
        }
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => _svc.Spaces.CreateAsync(input));
        Assert.Equal("Space.AreaTooManyDecimals", exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(before, await _ctx.Spaces.CountAsync());
    }

    [Theory]
    [MemberData(nameof(AreaCases))]
    public async Task Update_AreaPrecision(string area, bool accepted)
    {
        var typeId = await NewTypeAsync();
        var id = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}U"))).Id;
        var space = await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);
        var input = Update(space) with { Area = decimal.Parse(area, System.Globalization.CultureInfo.InvariantCulture) };

        if (accepted)
        {
            await _svc.Spaces.UpdateAsync(input);
            _ctx.ChangeTracker.Clear();
            Assert.Equal(input.Area, (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Area);
            return;
        }
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(() => _svc.Spaces.UpdateAsync(input));
        Assert.Equal("Space.AreaTooManyDecimals", exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(100m, (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Area);
    }

    [Fact]
    public async Task Create_AreaAtFormMinimum_Accepted()
    {
        var typeId = await NewTypeAsync();

        var result = await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}H", SpaceChangePolicy.AreaStep));

        Assert.True(result.Id > 0);
    }

    [Fact]
    public async Task Create_AreaAtMax_AcceptedAndAboveMaxRejected()
    {
        var typeId = await NewTypeAsync();
        var result = await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}M", SpaceChangePolicy.AreaMax));
        _ctx.ChangeTracker.Clear();
        Assert.Equal(SpaceChangePolicy.AreaMax, (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == result.Id)).Area);

        var before = await _ctx.Spaces.CountAsync();
        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}N", SpaceChangePolicy.AreaMax + SpaceChangePolicy.AreaStep)));
        Assert.Equal("Space.AreaTooLarge", exception.Code);
        Assert.Equal("Area", ((BusinessValidationException)exception).Field);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(before, await _ctx.Spaces.CountAsync());
    }

    [Fact]
    public async Task Update_AreaAtMax_AcceptedAndAboveMaxRejected()
    {
        var typeId = await NewTypeAsync();
        var id = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}V"))).Id;
        var space = await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id);

        var exception = await Assert.ThrowsAnyAsync<BusinessException>(
            () => _svc.Spaces.UpdateAsync(Update(space) with { Area = SpaceChangePolicy.AreaMax + SpaceChangePolicy.AreaStep }));
        Assert.Equal("Space.AreaTooLarge", exception.Code);
        _ctx.ChangeTracker.Clear();
        Assert.Equal(100m, (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Area);

        await _svc.Spaces.UpdateAsync(Update(space) with { Area = SpaceChangePolicy.AreaMax });
        _ctx.ChangeTracker.Clear();
        Assert.Equal(SpaceChangePolicy.AreaMax, (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Area);
    }
}
