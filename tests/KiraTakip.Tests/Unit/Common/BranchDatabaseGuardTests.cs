using KiraTakip.Data;

namespace KiraTakip.Tests;

public class BranchDatabaseGuardTests
{
    [Theory]
    [InlineData("Server=x;Database=DBTeknoPark_Test;Trusted_Connection=True")]
    [InlineData("Server=x;Initial Catalog=dbteknopark_test;Trusted_Connection=True")]
    public void DevelopmentDatabase_ShouldPass_OnlyForTestDatabase(string cs)
    {
        BranchDatabaseGuard.EnsureDevelopmentDatabase(cs);
        BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: true);
        BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: false);
        BranchDatabaseGuard.EnsureClearableDatabase(cs);
    }

    [Theory]
    [InlineData("Server=x;Database=DBMulkYonetim_Test;Trusted_Connection=True")]
    [InlineData("Server=x;Initial Catalog=dbmulkyonetim_test;Trusted_Connection=True")]
    public void DesisDatabase_ShouldBeOpenForToolMigrationAndWeb_ButNotClearable(string cs)
    {
        BranchDatabaseGuard.EnsureDevelopmentDatabase(cs);
        BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: false);
        BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: true);
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureClearableDatabase(cs));
    }

    [Theory]
    [InlineData("Server=x;Database=DBTeknoPark;Trusted_Connection=True")]
    [InlineData("Server=x;Initial Catalog=dbteknopark;Trusted_Connection=True")]
    [InlineData("Server=x;Database=DBMulkYonetim;Trusted_Connection=True")]
    [InlineData("Server=x;Initial Catalog=dbmulkyonetim;Trusted_Connection=True")]
    public void LiveDatabase_ShouldBeAllowedOnlyForDeployedApplication(string cs)
    {
        // Migration (EF tasarım zamanı) ve Excel aktarımı canlıya bağlanamaz; geliştirme ortamındaki uygulama da.
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureDevelopmentDatabase(cs));
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: true));
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureClearableDatabase(cs));
        BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: false);
    }

    [Theory]
    [InlineData("Server=x;Database=KiraTakipDb_Test;Trusted_Connection=True")]
    [InlineData("Server=x;Database=KiraTakipDb;Trusted_Connection=True")]
    [InlineData("Server=x;Database=DBTeknoPark_Canli;Trusted_Connection=True")]
    [InlineData("Server=x;Trusted_Connection=True")]
    [InlineData("")]
    [InlineData(null)]
    public void OtherDatabases_ShouldThrowEverywhere(string? cs)
    {
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureDevelopmentDatabase(cs));
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: true));
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureApplicationDatabase(cs, isDevelopment: false));
        Assert.Throws<InvalidOperationException>(() => BranchDatabaseGuard.EnsureClearableDatabase(cs));
    }
}
