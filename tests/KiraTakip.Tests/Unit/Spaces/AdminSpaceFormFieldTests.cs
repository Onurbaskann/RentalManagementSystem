using System.Reflection;
using KiraTakip.Infrastructure.Exceptions;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Spaces;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace KiraTakip.Tests.Unit.Spaces;

public class AdminSpaceFormFieldTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdminSpaceType_WithBindingError_DoesNotWrite(bool edit)
    {
        var calls = new List<string>();
        var controller = new AdminSpaceTypeController(
            SpaceControllerTabRedirectTests.StubService<ISpaceTypeService>.Create(calls: calls),
            SpaceControllerTabRedirectTests.StubService<ISpaceAttributeService>.Create());
        var form = new SpaceTypeFormViewModel { Name = "Gönderilen ad" };
        controller.ModelState.AddModelError(nameof(form.SortOrder), "Geçersiz sıra.");

        var result = edit ? await controller.Edit(3, form) : await controller.Create(form);

        Assert.Same(form, Assert.IsType<ViewResult>(result).Model);
        Assert.Empty(calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdminSpaceAttribute_WithBindingError_DoesNotWrite(bool edit)
    {
        var calls = new List<string>();
        var controller = new AdminSpaceAttributeController(
            SpaceControllerTabRedirectTests.StubService<ISpaceAttributeService>.Create(calls: calls));
        var form = new SpaceAttributeFormViewModel { Name = "Gönderilen ad" };
        controller.ModelState.AddModelError(nameof(form.DataType), "Geçersiz veri tipi.");

        var result = edit ? await controller.Edit(3, form) : await controller.Create(form);

        Assert.Same(form, Assert.IsType<ViewResult>(result).Model);
        Assert.Empty(calls);
    }

    private static string[] FieldConstants(Type service)
        => service.GetFields(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.Name.EndsWith("Field", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToArray();

    [Fact]
    public void SpaceTypeService_FieldNames_MatchFormViewModelProperties()
    {
        var properties = typeof(SpaceTypeFormViewModel).GetProperties().Select(p => p.Name).ToHashSet();
        Assert.All(FieldConstants(typeof(SpaceTypeService)), field => Assert.Contains(field, properties));
    }

    [Fact]
    public void SpaceAttributeService_FieldNames_MatchFormViewModelProperties()
    {
        var properties = typeof(SpaceAttributeFormViewModel).GetProperties()
            .Concat(typeof(SpaceAttributesFormViewModel).GetProperties())
            .Select(p => p.Name).ToHashSet();
        Assert.All(FieldConstants(typeof(SpaceAttributeService)), field => Assert.Contains(field, properties));
    }

    [Theory]
    [InlineData(nameof(SpaceTypeFormViewModel.Code))]
    [InlineData(nameof(SpaceTypeFormViewModel.DefaultAttributeIds))]
    public async Task AdminSpaceType_Create_ServiceFieldError_LandsOnMatchingModelStateKey(string field)
    {
        var controller = new AdminSpaceTypeController(
            SpaceControllerTabRedirectTests.StubService<ISpaceTypeService>.Create(
                nameof(ISpaceTypeService.CreateAsync), new BusinessValidationException(field, "Hata.")),
            SpaceControllerTabRedirectTests.StubService<ISpaceAttributeService>.Create());

        var result = await controller.Create(new SpaceTypeFormViewModel());

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(field));
    }

    [Theory]
    [InlineData(nameof(SpaceAttributeFormViewModel.Code))]
    [InlineData(nameof(SpaceAttributeFormViewModel.Options))]
    public async Task AdminSpaceAttribute_Create_ServiceFieldError_LandsOnMatchingModelStateKey(string field)
    {
        var controller = new AdminSpaceAttributeController(
            SpaceControllerTabRedirectTests.StubService<ISpaceAttributeService>.Create(
                nameof(ISpaceAttributeService.CreateAsync), new BusinessValidationException(field, "Hata.")));

        var result = await controller.Create(new SpaceAttributeFormViewModel());

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey(field));
    }
}
