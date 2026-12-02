using System.Globalization;
using KiraTakip.Models.Dtos.AdminUser;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Identity;
using KiraTakip.Tests.Integration.Security;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace KiraTakip.Tests.Integration.SecurityAccess;

// F5 H4b: yetki kapsamı ağaç seçicisinin veri tarafı (aktör kapsamı, ata/torun, korunan atama sayısı, model binding).
[Collection("Database collection")]
public sealed class AdminUserScopeTreeTests(DatabaseFixture fixture) : ScopeTestBase(fixture)
{
    private const string SelectedSpaceIdsField = "SelectedSpaceIds";

    private readonly RecordingInvitationService _invitations = new();

    private AdminUserService Service(PermissionScopeContext scope) => AccessServices.Admin(Ctx, scope, _invitations);

    private Task<Role> InternalRoleAsync() => AccessSeed.AddRoleAsync(Ctx, RoleScope.Internal, null);

    private async Task<List<int>> ScopeIdsAsync(string userId)
        => (await Ctx.KullaniciYetkiKapsamlari.AsNoTracking()
            .Where(scope => scope.UserId == userId)
            .Select(scope => scope.ScopeId)
            .ToListAsync()).Order().ToList();

    [Fact]
    public async Task FormOptions_ContainOnlyActorScope_AndTreeIsBuiltFromPaths()
    {
        var matrix = await SeedAsync();

        var narrow = (await Service(matrix.ScopeA1()).GetFormOptionsAsync()).Spaces;
        Assert.Contains(narrow, space => space.Id == matrix.ChildA1.Id);
        Assert.DoesNotContain(narrow, space => space.Id == matrix.RootA.Id);
        Assert.DoesNotContain(narrow, space => space.Id == matrix.ChildA2.Id);
        Assert.DoesNotContain(narrow, space => space.Id == matrix.RootB.Id);
        var narrowTree = AdminUserController.BuildSpaceTree(narrow, null);
        var narrowNode = Assert.Single(narrowTree, node => node.SpaceId == matrix.ChildA1.Id);
        Assert.Null(narrowNode.ParentId);
        Assert.Equal(0, narrowNode.Depth);

        var wide = (await Service(matrix.ScopeA()).GetFormOptionsAsync()).Spaces;
        Assert.DoesNotContain(wide, space => space.Id == matrix.RootB.Id);
        var tree = AdminUserController.BuildSpaceTree(wide, [matrix.ChildA2.Id]);
        var root = Assert.Single(tree, node => node.SpaceId == matrix.RootA.Id);
        var child = Assert.Single(tree, node => node.SpaceId == matrix.ChildA1.Id);
        Assert.Null(root.ParentId);
        Assert.True(root.HasChildren);
        Assert.Equal(matrix.RootA.Id, child.ParentId);
        Assert.Equal(1, child.Depth);
        Assert.False(child.HasChildren);
        Assert.True(tree.Single(node => node.SpaceId == matrix.ChildA2.Id).Selected);
        Assert.False(child.Selected);
        Assert.True(tree.IndexOf(root) < tree.IndexOf(child));
    }

    [Fact]
    public async Task Update_AncestorAndDescendantSubmittedTogether_StoredAsSubmitted()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var target = await AccessSeed.AddUserAsync(Ctx, null, false, isActive: true, role, [matrix.ChildA1.Id]);

        await Service(matrix.ScopeA()).UpdateAsync(new UpdateAdminUserInput(
            target.Id, "access-actor", "Yeni Ad", role.Id, false, [matrix.RootA.Id, matrix.ChildA1.Id]));

        Assert.Equal(new[] { matrix.RootA.Id, matrix.ChildA1.Id }.Order().ToList(), await ScopeIdsAsync(target.Id));
    }

    [Fact]
    public async Task SendInvitation_AncestorAndDescendantSubmittedTogether_BothReachInvitationService()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();

        await Service(matrix.ScopeA()).SendInvitationAsync(new SendAdminUserInvitationInput(
            $"davet-{Guid.NewGuid():N}@test.local", "Davetli", role.Id, "access-actor", false,
            [matrix.RootA.Id, matrix.ChildA1.Id]));

        var sent = Assert.Single(_invitations.Sent);
        Assert.Equal(new[] { matrix.RootA.Id, matrix.ChildA1.Id }.Order(), sent.SpaceIds!.Order());
    }

    [Fact]
    public async Task GetEditData_PreservedAssignmentCount_CountsOutOfScopeAssignmentsWithoutNames()
    {
        var matrix = await SeedAsync();
        var role = await InternalRoleAsync();
        var deleted = await SpaceTestSeed.AddChildAsync(Ctx, matrix.RootB, "Silinmiş Alan");
        await Ctx.Spaces.IgnoreQueryFilters().Where(space => space.Id == deleted.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(space => space.IsDeleted, true));
        var withPreserved = await AccessSeed.AddUserAsync(
            Ctx, null, false, isActive: true, role, [matrix.ChildA1.Id, deleted.Id]);
        var withoutPreserved = await AccessSeed.AddUserAsync(
            Ctx, null, false, isActive: true, role, [matrix.ChildA1.Id]);
        var narrow = Service(matrix.ScopeA1());

        var data = await narrow.GetEditDataAsync(new GetAdminUserEditDataInput(withPreserved.Id, "access-actor"));
        Assert.Equal(1, data!.PreservedAssignmentCount);
        Assert.DoesNotContain(data.Options.Spaces, space => space.Id == deleted.Id);

        var clean = await narrow.GetEditDataAsync(new GetAdminUserEditDataInput(withoutPreserved.Id, "access-actor"));
        Assert.Equal(0, clean!.PreservedAssignmentCount);

        var global = await Service(matrix.ScopeGlobal())
            .GetEditDataAsync(new GetAdminUserEditDataInput(withPreserved.Id, "access-actor"));
        Assert.Equal(0, global!.PreservedAssignmentCount);
    }

    [Fact]
    public async Task ModelBinding_InviteAndEdit_BindSelectedSpaceIdsFromRepeatedFormField()
    {
        var form = new Dictionary<string, StringValues>
        {
            [SelectedSpaceIdsField] = new[] { "5", "9" },
            ["RoleId"] = "3"
        };

        var invite = await BindAsync<AdminUserInviteViewModel>(form);
        var edit = await BindAsync<AdminUserEditViewModel>(form);

        Assert.Equal([5, 9], invite.SelectedSpaceIds);
        Assert.Equal([5, 9], edit.SelectedSpaceIds);
        Assert.Equal(3, invite.RoleId);
        Assert.Equal(3, edit.RoleId);
    }

    [Fact]
    public void SpaceScopeTreeConfig_IsValidJson_AndSafeAsHtmlAttributeValue()
    {
        var spaces = new List<AdminUserSpaceOptionViewModel>
        {
            new() { SpaceId = 1, Name = "Kök \"A\"", NamePath = "Kök \"A\"", Selected = true },
            new() { SpaceId = 2, Name = "Çocuk", NamePath = "Kök \"A\" / Çocuk", ParentId = 1, Depth = 1 }
        };

        var json = new SpaceScopeTreeViewModel(spaces, 1).ConfigJson;
        var encoded = System.Text.Encodings.Web.HtmlEncoder.Default.Encode(json);

        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(2, document.RootElement.GetProperty("nodes").GetArrayLength());
        Assert.Equal(1, document.RootElement.GetProperty("selected")[0].GetInt32());
        Assert.Equal(1, document.RootElement.GetProperty("nodes")[1].GetProperty("parentId").GetInt32());
        Assert.DoesNotContain('"', encoded);
        using var roundTrip = System.Text.Json.JsonDocument.Parse(System.Net.WebUtility.HtmlDecode(encoded));
        Assert.Equal(json, roundTrip.RootElement.GetRawText());
    }

    private static async Task<T> BindAsync<T>(Dictionary<string, StringValues> form) where T : class, new()
    {
        using var provider = new ServiceCollection().AddLogging().AddControllersWithViews().Services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = provider };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ControllerActionDescriptor());
        var metadataProvider = provider.GetRequiredService<IModelMetadataProvider>();
        var metadata = metadataProvider.GetMetadataForType(typeof(T));
        var binder = provider.GetRequiredService<IModelBinderFactory>()
            .CreateBinder(new ModelBinderFactoryContext { Metadata = metadata, CacheToken = metadata });
        var valueProvider = new FormValueProvider(BindingSource.Form, new FormCollection(form), CultureInfo.InvariantCulture);

        var result = await provider.GetRequiredService<ParameterBinder>().BindModelAsync(
            actionContext,
            binder,
            valueProvider,
            new ParameterDescriptor { Name = "model", ParameterType = typeof(T) },
            metadata,
            null);

        Assert.True(result.IsModelSet);
        return (T)result.Model!;
    }
}
