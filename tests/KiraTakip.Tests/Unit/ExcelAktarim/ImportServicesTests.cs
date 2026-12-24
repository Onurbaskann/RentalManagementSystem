using KiraTakip.Authorization;
using KiraTakip.ExcelAktarim;
using KiraTakip.Institutions;
using KiraTakip.Models.Entities;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Tenants;
using Microsoft.AspNetCore.Identity;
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
                ["Institution:Code"] = InstitutionCodes.EgeTeknopark,
                ["ConnectionStrings:DefaultConnection"] = "Server=(local);Database=DBTeknoPark_Test;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();

        using var provider = ImportServices.Build(configuration);
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITenantService>());
        var permissions = scope.ServiceProvider.GetRequiredService<ICurrentUserPermissions>();
        Assert.False(await permissions.HasPermissionAsync(PermissionCatalog.Tenant.InviteInitialRepresentative));
    }

    [Fact]
    public async Task Build_ResolvesApproverPolicyAndIdentityRegistrations()
    {
        using var provider = ImportServices.Build(CreateConfiguration());
        using var scope = provider.CreateScope();

        var policy = scope.ServiceProvider.GetRequiredService<ILeaseApproverPolicy>();
        Assert.True(await policy.CanApproveLeaseAsync());
        Assert.True(await policy.CanApproveGroupAsync());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<DesisActorBootstrap>());
    }

    [Fact]
    public void ToolActor_ThrowsWhenReadBeforeSet_AndReturnsIdAfterSet()
    {
        using var provider = ImportServices.Build(CreateConfiguration());
        using var scope = provider.CreateScope();
        var actor = provider.GetRequiredService<ToolActor>();
        var user = scope.ServiceProvider.GetRequiredService<ICurrentUserContext>();

        Assert.False(actor.IsSet);
        Assert.Throws<InvalidOperationException>(() => actor.Id);
        Assert.Throws<InvalidOperationException>(() => user.UserId);

        actor.Set("actor-1");

        Assert.Equal("actor-1", user.UserId);
        Assert.Throws<InvalidOperationException>(() => actor.Set("actor-2"));
    }

    private static IConfiguration CreateConfiguration()
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Institution:Code"] = InstitutionCodes.EgeTeknopark,
                ["ConnectionStrings:DefaultConnection"] = "Server=(local);Database=DBTeknoPark_Test;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();
}
