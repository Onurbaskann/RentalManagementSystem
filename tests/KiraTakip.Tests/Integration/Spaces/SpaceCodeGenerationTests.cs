using KiraTakip.Data;
using KiraTakip.Domain.Common;
using KiraTakip.Domain.Spaces;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static KiraTakip.Tests.Integration.Spaces.SpaceTestData;

namespace KiraTakip.Tests.Integration.Spaces;

[Collection("Database collection")]
public sealed class SpaceCodeGenerationTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;
    private readonly SpaceTestServices _svc;
    private readonly string _uid = NewUid();

    public SpaceCodeGenerationTests(DatabaseFixture fixture)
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

    private async Task<(int TypeId, int RootId)> NewRootAsync()
    {
        var typeId = await _svc.Types.CreateAsync(TypeInput($"ZT{_uid}", $"Tur {_uid}"));
        var root = (await _svc.Spaces.CreateAsync(Root(typeId, $"Z{_uid}R"))).Id;
        return (typeId, root);
    }

    private async Task<int> CreateChildAsync(int rootId, int typeId, string? code, string name)
        => (await _svc.Spaces.CreateAsync(Child(rootId, typeId, code!) with { Code = code!, Name = name })).Id;

    private async Task<string> CodeOfAsync(int id)
        => (await _ctx.Spaces.AsNoTracking().SingleAsync(s => s.Id == id)).Code;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankCode_GeneratedFromName(string? blank)
    {
        var (typeId, root) = await NewRootAsync();

        var id = await CreateChildAsync(root, typeId, blank, $"Çalışma Odası {_uid}");

        Assert.Equal($"CALISMA_ODASI_{_uid.ToUpperInvariant()}", await CodeOfAsync(id));
    }

    [Fact]
    public async Task Create_GivenCode_IsKept()
    {
        var (typeId, root) = await NewRootAsync();

        var id = await CreateChildAsync(root, typeId, $"Manuel-{_uid}", $"Başka Ad {_uid}");

        Assert.Equal($"Manuel-{_uid}", await CodeOfAsync(id));
    }

    [Fact]
    public async Task Create_GeneratedCodeConflictsWithSibling_FailsOnNameField()
    {
        var (typeId, root) = await NewRootAsync();
        await CreateChildAsync(root, typeId, $"KAT_{_uid.ToUpperInvariant()}", "Ilk");

        var ex = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateChildAsync(root, typeId, "", $"Kat {_uid}"));

        Assert.Equal("Space.NameProducesExistingCode", ex.Code);
        Assert.Equal(nameof(CreateSpaceInput.Name), ex.Field);
        Assert.Equal(FieldRules.NameProducesExistingCodeMessage, ex.Message);
    }

    [Fact]
    public async Task Create_NameWithoutLettersOrDigits_FailsOnNameField()
    {
        var (typeId, root) = await NewRootAsync();

        var ex = await Assert.ThrowsAsync<BusinessValidationException>(() => CreateChildAsync(root, typeId, "", "---"));

        Assert.Equal("Space.NameProducesEmptyCode", ex.Code);
        Assert.Equal(nameof(CreateSpaceInput.Name), ex.Field);
    }

    [Fact]
    public async Task Create_LongName_CodeIsTruncated()
    {
        var (typeId, root) = await NewRootAsync();
        var name = $"{_uid} " + string.Join(' ', Enumerable.Repeat("uzunad", 9));
        Assert.True(name.Length <= SpaceInputRules.NameMaxLength);

        var id = await CreateChildAsync(root, typeId, "", name);

        var code = await CodeOfAsync(id);
        Assert.True(code.Length <= SpaceInputRules.CodeMaxLength);
        Assert.StartsWith(_uid.ToUpperInvariant(), code);
        Assert.False(code.EndsWith('_'));
    }

    [Fact]
    public async Task Create_GivenCodeConflict_FailsOnCodeField()
    {
        var (typeId, root) = await NewRootAsync();
        await CreateChildAsync(root, typeId, $"AYNI{_uid}", "Birinci");

        var ex = await Assert.ThrowsAsync<BusinessValidationException>(
            () => CreateChildAsync(root, typeId, $"AYNI{_uid}", "Ikinci"));

        Assert.Equal("Space.CodeExists", ex.Code);
        Assert.Equal(nameof(CreateSpaceInput.Code), ex.Field);
    }
}
