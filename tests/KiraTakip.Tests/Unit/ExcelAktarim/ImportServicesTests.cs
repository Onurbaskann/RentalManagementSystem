using KiraTakip.Authorization;
using KiraTakip.ExcelAktarim;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

public class ImportServicesTests
{
    [Fact]
    public async Task Build_ResolvesTenantServiceAndDeniesEveryPermission()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=(local);Database=DBTeknoPark_Test;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();

        using var provider = ImportServices.Build(configuration);
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITenantService>());
        var permissions = scope.ServiceProvider.GetRequiredService<ICurrentUserPermissions>();
        Assert.False(await permissions.HasPermissionAsync(PermissionCatalog.Tenant.InviteInitialRepresentative));
    }
}
