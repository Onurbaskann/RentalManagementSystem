using KiraTakip.Data;
using KiraTakip.Domain.Identity;
using KiraTakip.Domain.Tenants;
using KiraTakip.Models.Entities;
using KiraTakip.Web.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace KiraTakip.Tests;

public class TenantIdentityInputRulesArchitectureTests
{
    private static ApplicationDbContext ModelOnlyContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=ModelOnly;Trusted_Connection=True")
            .Options;
        return new ApplicationDbContext(
            options,
            new DummyHttpContextAccessor(),
            new DummyCurrentUserContext(),
            TestBusinessClock.Create());
    }

    private static int? MaxLength<TEntity>(ApplicationDbContext context, string property)
        => context.Model.FindEntityType(typeof(TEntity))!.FindProperty(property)!.GetMaxLength();

    [Fact]
    public void TenantColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(TenantInputRules.TenantNoMaxLength, MaxLength<Tenant>(context, nameof(Tenant.TenantNo)));
        Assert.Equal(TenantInputRules.NameMaxLength, MaxLength<Tenant>(context, nameof(Tenant.Name)));
        Assert.Equal(TenantInputRules.PhoneMaxLength, MaxLength<Tenant>(context, nameof(Tenant.Phone)));
        Assert.Equal(TenantInputRules.EmailMaxLength, MaxLength<Tenant>(context, nameof(Tenant.Email)));
        Assert.True(MaxLength<Tenant>(context, nameof(Tenant.TaxNo)) >= TenantInputRules.TaxNoLength);
        Assert.True(MaxLength<Tenant>(context, nameof(Tenant.TaxNo)) >= TenantInputRules.TcknLength);
    }

    [Fact]
    public void InvitationColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(InvitationInputRules.EmailMaxLength, MaxLength<Invitation>(context, nameof(Invitation.Email)));
        Assert.Equal(InvitationInputRules.FullNameMaxLength, MaxLength<Invitation>(context, nameof(Invitation.FullName)));
    }

    [Fact]
    public void RoleColumns_UseInputRulesLengths()
    {
        using var context = ModelOnlyContext();
        Assert.Equal(RoleInputRules.NameMaxLength, MaxLength<Role>(context, nameof(Role.Name)));
        Assert.Equal(RoleInputRules.DescriptionMaxLength, MaxLength<Role>(context, nameof(Role.Description)));
    }

    [Fact]
    public void IdentityPasswordOptions_ComeFromPasswordInputRules()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityModule();
        using var provider = services.BuildServiceProvider();

        var password = provider.GetRequiredService<IOptions<IdentityOptions>>().Value.Password;

        Assert.Equal(PasswordInputRules.RequiredLength, password.RequiredLength);
        Assert.Equal(PasswordInputRules.RequireDigit, password.RequireDigit);
        Assert.Equal(PasswordInputRules.RequireUppercase, password.RequireUppercase);
        Assert.Equal(PasswordInputRules.RequireLowercase, password.RequireLowercase);
        Assert.Equal(PasswordInputRules.RequireNonAlphanumeric, password.RequireNonAlphanumeric);
    }
}
