using KiraTakip.Data;
using KiraTakip.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class InstitutionStampGuardTests : IDisposable
{
    private readonly ApplicationDbContext _ctx;
    private readonly IDbContextTransaction _tx;

    public InstitutionStampGuardTests(DatabaseFixture fixture)
    {
        _ctx = fixture.CreateContext();
        _tx = _ctx.Database.BeginTransaction();
        _ctx.InstitutionStamps.ExecuteDelete();
    }

    public void Dispose()
    {
        _tx.Rollback();
        _tx.Dispose();
        _ctx.Dispose();
    }

    private async Task StampAsync(string code)
    {
        _ctx.InstitutionStamps.Add(new InstitutionStamp { Id = 1, InstitutionCode = code });
        await _ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Damga_yoksa_hata_verir()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => InstitutionStampGuard.EnsureAsync(_ctx, "EgeTeknopark"));

        Assert.Contains("EgeTeknopark", error.Message);
        Assert.False(await _ctx.InstitutionStamps.AnyAsync());
    }

    [Fact]
    public async Task Damga_farkli_kodda_ise_hata_verir()
    {
        await StampAsync("EgeUniversitesi");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => InstitutionStampGuard.EnsureAsync(_ctx, "EgeTeknopark"));

        Assert.Contains("EgeUniversitesi", error.Message);
        Assert.Contains("EgeTeknopark", error.Message);
    }

    [Fact]
    public async Task Damga_eslesiyorsa_gecer()
    {
        await StampAsync("EgeTeknopark");

        await InstitutionStampGuard.EnsureAsync(_ctx, "EgeTeknopark");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Config_bos_ise_hata_verir(string? configuredCode)
    {
        await StampAsync("EgeTeknopark");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => InstitutionStampGuard.EnsureAsync(_ctx, configuredCode));
    }
}
