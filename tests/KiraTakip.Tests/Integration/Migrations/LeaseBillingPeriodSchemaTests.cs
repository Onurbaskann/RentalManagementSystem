using KiraTakip.Data;
using Microsoft.EntityFrameworkCore;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class LeaseBillingPeriodSchemaTests : IDisposable
{
    private readonly ApplicationDbContext _context;

    public LeaseBillingPeriodSchemaTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
    }

    public void Dispose() => _context.Dispose();

    [Theory]
    [InlineData("FaturalamaDonemi", "NO", "int", "((1))")]
    [InlineData("TufeArtisiAcikMi", "NO", "bit", "(CONVERT([bit],(0)))")]
    [InlineData("KesinTeminatTutari", "YES", "decimal", null)]
    public async Task Migration_ShouldCreateLeaseColumns(
        string column, string nullable, string dataType, string? defaultValue)
    {
        var nullables = await _context.Database.SqlQueryRaw<string>($@"
            SELECT IS_NULLABLE AS Value FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = 'Sozlesmeler' AND COLUMN_NAME = '{column}'").ToListAsync();
        Assert.Equal(nullable, Assert.Single(nullables));

        var types = await _context.Database.SqlQueryRaw<string>($@"
            SELECT DATA_TYPE AS Value FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = 'Sozlesmeler' AND COLUMN_NAME = '{column}'").ToListAsync();
        Assert.Equal(dataType, Assert.Single(types));

        var defaults = await _context.Database.SqlQueryRaw<string>($@"
            SELECT ISNULL(COLUMN_DEFAULT, '') AS Value FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = 'Sozlesmeler' AND COLUMN_NAME = '{column}'").ToListAsync();
        Assert.Equal(defaultValue ?? string.Empty, Assert.Single(defaults));
    }

    [Fact]
    public async Task Migration_ShouldCreatePerformanceBondPrecision()
    {
        var precisions = await _context.Database.SqlQueryRaw<string>(@"
            SELECT CONCAT(NUMERIC_PRECISION, ',', NUMERIC_SCALE) AS Value FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = 'Sozlesmeler' AND COLUMN_NAME = 'KesinTeminatTutari'").ToListAsync();
        Assert.Equal("18,2", Assert.Single(precisions));
    }

    [Fact]
    public async Task Migration_ShouldCreateBillingPeriodCheckConstraint()
    {
        var definitions = await _context.Database.SqlQueryRaw<string>(@"
            SELECT definition AS Value FROM sys.check_constraints
            WHERE name = 'CK_Sozlesmeler_FaturalamaDonemi'").ToListAsync();
        var definition = Assert.Single(definitions);
        Assert.Contains("FaturalamaDonemi", definition);
        var compact = definition.Replace(" ", string.Empty);
        Assert.Contains("[FaturalamaDonemi]=(1)", compact);
        Assert.Contains("[FaturalamaDonemi]=(3)", compact);
        Assert.Contains("[FaturalamaDonemi]=(12)", compact);
    }

    [Fact]
    public async Task Migration_ShouldKeepTariffValidityMonthStartCheck()
    {
        var counts = await _context.Database.SqlQueryRaw<int>(@"
            SELECT COUNT(*) AS Value FROM sys.check_constraints
            WHERE name = 'CK_SozlesmeTarifeler_GecerlilikAyBasi'").ToListAsync();
        Assert.Equal(1, Assert.Single(counts));
    }
}
