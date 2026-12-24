using Castle.DynamicProxy;
using KiraTakip.Application.DependencyInjection;
using KiraTakip.Infrastructure.DependencyInjection;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Institutions;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Leases;
using KiraTakip.Web.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

public class TransactionalProxyResolutionTests
{
    private static ServiceProvider BuildProductionLikeProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Institution:Code"] = InstitutionCodes.EgeTeknopark,
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=localhost;Database=DBTeknoPark_Test;Integrated Security=True;TrustServerCertificate=True;"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddInfrastructureModule(configuration);
        services.AddIdentityModule();
        services.AddRepositoryModule();
        services.AddApplicationModule();
        services.AddValidationModule();
        services.AddWebModule(configuration);
        services.AddInstitutionModule(configuration);
        services.AddTransactionalProxies();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    public void LeaseService_ResolvedFromProductionModules_IsTransactionalProxy()
    {
        using var provider = BuildProductionLikeProvider();
        using var scope = provider.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<ILeaseService>();

        Assert.True(ProxyUtil.IsProxy(service));
        Assert.IsNotType<LeaseService>(service);
    }

    [Fact]
    public void LeaseService_ProxyTarget_IsConcreteLeaseServiceFromSameScope()
    {
        using var provider = BuildProductionLikeProvider();
        using var scope = provider.CreateScope();

        var proxy = scope.ServiceProvider.GetRequiredService<ILeaseService>();
        var target = ProxyUtil.GetUnproxiedInstance(proxy);

        Assert.IsType<LeaseService>(target);
        Assert.Same(scope.ServiceProvider.GetRequiredService<LeaseService>(), target);
    }
}
