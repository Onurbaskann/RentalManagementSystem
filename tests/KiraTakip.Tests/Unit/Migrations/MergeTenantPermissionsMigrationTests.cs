using KiraTakip.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace KiraTakip.Tests.Unit.Migrations;

public sealed class MergeTenantPermissionsMigrationTests
{
    private const string Create = "Internal.Tenant.Create";
    private const string Edit = "Internal.Tenant.Edit";
    private const string Save = "Internal.Tenant.Save";

    private static string[] Sql(IReadOnlyList<MigrationOperation> operations)
        => operations.OfType<SqlOperation>().Select(operation => operation.Sql).ToArray();

    [Fact]
    public void Up_GrantsSaveToCreateOrEditHoldersAndRemovesOldRows()
    {
        var sql = string.Join("\n", Sql(new MergeTenantCreateEditPermissionsToSave().UpOperations));

        Assert.Contains($"INSERT INTO RolYetkileri (RolId, Permission)", sql);
        Assert.Contains($"INSERT INTO KullaniciYetkileri", sql);
        Assert.Contains($"WHERE r.Permission IN (N'{Create}', N'{Edit}')", sql);
        Assert.Contains($"WHERE k.Permission IN (N'{Create}', N'{Edit}')", sql);
        Assert.Contains($"x.Permission = N'{Save}'", sql);
        Assert.Contains($"DELETE FROM RolYetkileri WHERE Permission IN (N'{Create}', N'{Edit}')", sql);
        Assert.Contains($"DELETE FROM KullaniciYetkileri WHERE Permission IN (N'{Create}', N'{Edit}')", sql);
        Assert.Contains("AT TIME ZONE 'Turkey Standard Time'", sql);
        Assert.DoesNotContain("SYSUTCDATETIME", sql);
    }

    [Fact]
    public void Down_GrantsCreateAndEditToSaveHoldersAndRemovesSave()
    {
        var sql = string.Join("\n", Sql(new MergeTenantCreateEditPermissionsToSave().DownOperations));

        Assert.Contains($"WHERE r.Permission IN (N'{Save}')", sql);
        Assert.Contains($"x.Permission = N'{Create}'", sql);
        Assert.Contains($"x.Permission = N'{Edit}'", sql);
        Assert.Contains($"DELETE FROM RolYetkileri WHERE Permission IN (N'{Save}')", sql);
        Assert.Contains($"DELETE FROM KullaniciYetkileri WHERE Permission IN (N'{Save}')", sql);
    }
}
