using KiraTakip.Data;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Tests.Integration.Spaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class SpaceAttributeNormalizeTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly SpaceTestServices _svc;
    private readonly string _uid = Guid.NewGuid().ToString("N")[..6];

    public SpaceAttributeNormalizeTests(DatabaseFixture fixture)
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

    private async Task<(int RootId, int NumberId)> SetupAsync()
    {
        var typeId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}"));
        var rootId = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}R"))).Id;
        var numberId = await _svc.Attributes.CreateAsync(
            new SpaceAttributeInput($"ZA{_uid}n", "Ozellik n", AttributeDataType.Number, null));
        return (rootId, numberId);
    }

    [Theory]
    [InlineData("12,5", "12.5")]
    [InlineData("12.5", "12.5")]
    [InlineData("1.234,56", "1234.56")]
    [InlineData("1,234.56", "1234.56")]
    public async Task Number_IsStoredInvariant(string input, string expected)
    {
        var (rootId, numberId) = await SetupAsync();

        await _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId, [new(numberId, input)]));

        var saved = await _svc.Attributes.GetValuesAsync(new GetSpaceAttributeValuesInput(rootId));
        Assert.Equal(expected, saved.Single().Value);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("12,3a")]
    public async Task Number_InvalidText_IsRejected(string input)
    {
        var (rootId, numberId) = await SetupAsync();

        await Assert.ThrowsAnyAsync<Exception>(
            () => _svc.Attributes.SaveValuesAsync(new SaveSpaceAttributeValuesInput(rootId, [new(numberId, input)])));
    }
}
