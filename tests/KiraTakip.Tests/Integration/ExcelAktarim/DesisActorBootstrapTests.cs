using KiraTakip.Data;
using KiraTakip.ExcelAktarim;
using KiraTakip.Institutions;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests;

[Collection("Database collection")]
public sealed class DesisActorBootstrapTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task EnsureAsync_CreatesUserWithActorIdThenReusesIt_AndRollsBack()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Institution:Code"] = InstitutionCodes.EgeTeknopark,
                ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString
            })
            .Build();

        using var provider = ImportServices.Build(configuration);
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;
        var context = sp.GetRequiredService<ApplicationDbContext>();
        var actor = provider.GetRequiredService<ToolActor>();

        await using var transaction = await context.Database.BeginTransactionAsync();

        var firstId = await sp.GetRequiredService<DesisActorBootstrap>().EnsureAsync();
        Assert.Equal(firstId, actor.Id);

        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByNameAsync(DesisActorConstants.UserName);
        Assert.NotNull(user);
        Assert.Equal(firstId, user!.Id);
        Assert.Equal(UserType.Internal, user.UserType);
        Assert.True(user.IsActive);
        Assert.True(user.HasAccessToAllSpaces);

        var secondId = await sp.GetRequiredService<DesisActorBootstrap>().EnsureAsync();
        Assert.Equal(firstId, secondId);

        await transaction.RollbackAsync();
    }
}
