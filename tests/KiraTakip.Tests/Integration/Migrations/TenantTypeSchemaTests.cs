using KiraTakip.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public class TenantTypeSchemaTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IDbContextTransaction _transaction;

    public TenantTypeSchemaTests(DatabaseFixture fixture)
    {
        _context = fixture.CreateContext();
        _transaction = _context.Database.BeginTransaction();
    }

    public void Dispose()
    {
        _transaction.Rollback();
        _transaction.Dispose();
        _context.Dispose();
    }

    [Fact]
    public async Task Migration_ShouldCreateNotNullTenantTypeColumn()
    {
        var columns = await _context.Database.SqlQueryRaw<string>(@"
            SELECT IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = 'Kiracilar' AND COLUMN_NAME = 'KiraciTuru'")
            .ToListAsync();
        Assert.Equal("NO", Assert.Single(columns));
    }

    [Fact]
    public async Task Migration_ShouldSetTenantTypeDefaultToTuzel()
    {
        var defaults = await _context.Database.SqlQueryRaw<string>(@"
            SELECT dc.definition AS Value FROM sys.default_constraints dc
            JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
            WHERE dc.parent_object_id = OBJECT_ID('Kiracilar') AND c.name = 'KiraciTuru'")
            .ToListAsync();
        Assert.Equal("((1))", Assert.Single(defaults));
    }

    [Fact]
    public async Task Migration_ShouldCreateNotNullDocumentTypeApplicableTenantTypeColumn()
    {
        var columns = await _context.Database.SqlQueryRaw<string>(@"
            SELECT IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME = 'BelgeTurleri' AND COLUMN_NAME = 'UygulanacakKiraciTuru'")
            .ToListAsync();
        Assert.Equal("NO", Assert.Single(columns));
    }

    [Fact]
    public async Task Migration_ShouldSetDocumentTypeApplicableTenantTypeDefaultToHepsi()
    {
        var defaults = await _context.Database.SqlQueryRaw<string>(@"
            SELECT dc.definition AS Value FROM sys.default_constraints dc
            JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
            WHERE dc.parent_object_id = OBJECT_ID('BelgeTurleri') AND c.name = 'UygulanacakKiraciTuru'")
            .ToListAsync();
        Assert.Equal("((0))", Assert.Single(defaults));
    }
}
