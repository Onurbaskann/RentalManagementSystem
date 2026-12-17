using System.Net;
using System.Net.Http.Json;
using HashidsNet;
using KiraTakip.Authorization;
using KiraTakip.Models.Dtos.Space;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Charges;
using KiraTakip.Services.Interfaces.Leases;
using KiraTakip.Services.Interfaces.Pricing;
using KiraTakip.Services.Interfaces.Reservations;
using KiraTakip.Services.Interfaces.Spaces;
using KiraTakip.Services.Interfaces.Tenants;
using KiraTakip.Web.Authorization;
using KiraTakip.Web.Controllers;
using KiraTakip.Web.Filters;
using KiraTakip.Web.ModelBinding;
using KiraTakip.Web.Models.ViewModels;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.Tests.Unit.Spaces;

public class SpaceRateBindingTests
{
    [Fact]
    public async Task EditRate_InvalidMethodDoesNotSave_ValidMethodReachesService()
    {
        var rates = new RecordingRates();
        await using var app = CreateHost(rates);
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("https://localhost");
        client.DefaultRequestHeaders.Add(PipelineTestAuthHandler.UserHeader, "space-test");
        using var tokenResponse = await client.GetAsync("/test-antiforgery");
        tokenResponse.EnsureSuccessStatusCode();
        var token = (await tokenResponse.Content.ReadFromJsonAsync<FormToken>())!;
        client.DefaultRequestHeaders.Add("Cookie", Assert.Single(tokenResponse.Headers.GetValues("Set-Cookie")).Split(';')[0]);

        using var invalid = await PostRateAsync(client, token, "invalid-method");

        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        var validation = (await invalid.Content.ReadFromJsonAsync<RateValidation>())!;
        Assert.Contains(nameof(SpaceRateFormViewModel.CalculationMethod), validation.Fields);
        Assert.Equal("invalid-method", validation.AttemptedMethod);
        Assert.Empty(rates.Saved);

        using var valid = await PostRateAsync(client, token, nameof(CalculationMethod.M2));

        Assert.Equal(HttpStatusCode.Redirect, valid.StatusCode);
        var saved = Assert.Single(rates.Saved);
        Assert.Equal(CalculationMethod.M2, saved.CalculationMethod);
    }

    private static WebApplication CreateHost(RecordingRates rates)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IHashids>(new Hashids("space-rate-test"));
        builder.Services.AddAntiforgery();
        builder.Services.AddAuthentication(PipelineTestAuthHandler.Scheme)
            .AddScheme<AuthenticationSchemeOptions, PipelineTestAuthHandler>(PipelineTestAuthHandler.Scheme, _ => { });
        builder.Services.AddAuthorization(options =>
            options.AddPolicy(PermissionCatalog.Space.EditRate, policy => policy.RequireAuthenticatedUser()));
        builder.Services.AddControllersWithViews(options =>
            {
                options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
                options.ModelBinderProviders.Insert(0, new HashidsModelBinderProvider());
                options.Filters.Add<ValidationActionFilter>();
                options.Filters.Add<InspectRateView>();
            })
            .AddApplicationPart(typeof(SpaceController).Assembly);
        builder.Services.AddSingleton<ISpaceRateService>(rates);
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<ISpaceService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<ISpaceTypeService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<ISpaceAttributeService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<ITenantCategoryService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<IChargeTypeService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<IRateHierarchyService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<ILeaseService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<IReservationService>.Create());
        builder.Services.AddSingleton(SpaceControllerTabRedirectTests.StubService<ICurrentUserPermissionService>.Create());

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapGet("/test-antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return new FormToken(tokens.FormFieldName, tokens.RequestToken!);
        }).RequireAuthorization();
        return app;
    }

    private static async Task<HttpResponseMessage> PostRateAsync(HttpClient client, FormToken token, string calculationMethod)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            [token.Name] = token.Value,
            [nameof(SpaceRateFormViewModel.RootId)] = "7",
            [nameof(SpaceRateFormViewModel.Operation)] = SpaceRateOperations.Save,
            [nameof(SpaceRateFormViewModel.TenantCategoryId)] = "5",
            [nameof(SpaceRateFormViewModel.ChargeTypeId)] = "6",
            [nameof(SpaceRateFormViewModel.CalculationMethod)] = calculationMethod,
            [nameof(SpaceRateFormViewModel.UnitValue)] = "10",
            [nameof(SpaceRateFormViewModel.KdvRate)] = "20"
        });
        return await client.PostAsync("/Space/EditRate/9", form);
    }

    public sealed class InspectRateView : IResultFilter
    {
        public void OnResultExecuting(ResultExecutingContext context)
        {
            if (context.Result is ViewResult { Model: SpaceTreeViewModel { ActiveTab: SpaceTabs.Rates } })
            {
                var field = nameof(SpaceRateFormViewModel.CalculationMethod);
                context.Result = new JsonResult(new RateValidation(
                    context.ModelState.Keys.Where(key => context.ModelState[key]!.Errors.Count > 0).ToArray(),
                    context.ModelState[field]?.AttemptedValue));
            }
        }

        public void OnResultExecuted(ResultExecutedContext context)
        {
        }
    }

    private sealed record FormToken(string Name, string Value);
    private sealed record RateValidation(string[] Fields, string? AttemptedMethod);

    private sealed class RecordingRates : ISpaceRateService
    {
        public List<SpaceRateInput> Saved { get; } = [];

        public Task<List<SpaceRateDto>> GetListAsync(GetSpaceRatesInput input) => Task.FromResult<List<SpaceRateDto>>([]);
        public Task<List<SpaceDescendantRateDto>> GetDescendantRatesAsync(GetSpaceDescendantRatesInput input)
            => Task.FromResult<List<SpaceDescendantRateDto>>([]);

        public Task<decimal?> GetDefaultKdvRateAsync() => Task.FromResult<decimal?>(null);

        public Task<int> SaveAsync(SpaceRateInput input)
        {
            Saved.Add(input);
            return Task.FromResult(1);
        }

        public Task DeleteAsync(DeleteSpaceRateInput input)
            => throw new InvalidOperationException("Kaydetme isteğinde silme çağrılmamalı.");
    }
}
