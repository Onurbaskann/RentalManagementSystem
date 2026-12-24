using System.Collections.Concurrent;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using KiraTakip.Models.Dtos;
using KiraTakip.Models.Settings;
using KiraTakip.Services.Identity;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Payments;
using KiraTakip.Services.Interfaces.Reservations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using KiraTakip.Data;
using KiraTakip.Institutions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KiraTakip.Tests;

public sealed class PipelineProbeException : Exception
{
    public PipelineProbeException() : base("pipeline probe hatasi") { }
}

[Authorize]
[Route("__pipeline")]
public sealed class PipelineProbeController : Controller
{
    [HttpGet("ok")]
    public IActionResult Success() => Content("ok");

    [HttpGet("throw")]
    public IActionResult ThrowGet() => throw new PipelineProbeException();

    [HttpPost("throw")]
    public IActionResult ThrowPost() => throw new PipelineProbeException();
}

public sealed class PipelineScopeCache : IPermissionScopeCache
{
    private readonly ConcurrentDictionary<string, int> _calls = new();
    private readonly ConcurrentDictionary<string, UserScopeDto> _dtos = new();
    private readonly ConcurrentDictionary<string, Exception> _failures = new();

    public int Calls(string userId) => _calls.GetValueOrDefault(userId);

    public void Returns(string userId, UserScopeDto dto) => _dtos[userId] = dto;

    public void Fails(string userId, Exception exception) => _failures[userId] = exception;

    public Task<UserScopeDto> GetAsync(string userId)
    {
        _calls.AddOrUpdate(userId, 1, (_, count) => count + 1);
        if (_failures.TryGetValue(userId, out var failure))
            return Task.FromException<UserScopeDto>(failure);
        return Task.FromResult(_dtos.GetValueOrDefault(userId)
            ?? new UserScopeDto { GlobalAccess = false, SpaceRootPaths = ["/1/"] });
    }

    public void Invalidate(string userId) { }
    public void InvalidateMany(IEnumerable<string> userIds) { }
    public void InvalidateAll() { }
}

public sealed record PipelineScopeSnapshot(string? InitializedUserId, bool? GlobalAccess, string[]? RootPaths, bool? Includes2);

public sealed class PipelineScopeProbe
{
    private readonly ConcurrentDictionary<string, PipelineScopeSnapshot> _snapshots = new();

    public PipelineScopeSnapshot? Get(string userId) => _snapshots.GetValueOrDefault(userId);

    public void Capture(string userId, PermissionScopeContext context)
    {
        if (context.InitializedUserId == null)
        {
            _snapshots[userId] = new PipelineScopeSnapshot(null, null, null, null);
            return;
        }

        _snapshots[userId] = new PipelineScopeSnapshot(
            context.InitializedUserId,
            context.GlobalAccess,
            context.SpaceScope.RootPaths.ToArray(),
            context.IsSpaceInScope("/2/"));
    }
}

public sealed class PipelineTestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Scheme = "PipelineTest";
    public const string UserHeader = "X-Test-User";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserHeader, out var userId) || string.IsNullOrEmpty(userId))
            return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Name, userId.ToString())],
            Scheme);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

public sealed class PipelineWebApplicationFactory : WebApplicationFactory<Program>
{
    public PipelineScopeCache Cache { get; } = new();
    public PipelineScopeProbe Probe { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Production);
        builder.UseSetting("ConnectionStrings:DefaultConnection", TestConnectionString().ConnectionString);
        builder.UseSetting("Institution:Code", InstitutionCodes.EgeTeknopark);
        builder.ConfigureTestServices(services =>
        {
            AssertEffectiveConnectionIsTestDatabase(services);

            services.RemoveAll<IHostedService>();

            services.RemoveAll<IPermissionScopeCache>();
            services.AddSingleton<IPermissionScopeCache>(Cache);

            services.RemoveAll<IReservationPolicyProvider>();
            services.AddSingleton<IReservationPolicyProvider, FakeReservationPolicyProvider>();
            services.RemoveAll<IOperationalPolicyProvider>();
            services.AddSingleton<IOperationalPolicyProvider, FakeOperationalPolicyProvider>();

            services.AddAuthentication(options =>
                {
                    options.DefaultScheme = PipelineTestAuthHandler.Scheme;
                    options.DefaultAuthenticateScheme = PipelineTestAuthHandler.Scheme;
                    options.DefaultChallengeScheme = PipelineTestAuthHandler.Scheme;
                    options.DefaultForbidScheme = PipelineTestAuthHandler.Scheme;
                })
                .AddScheme<AuthenticationSchemeOptions, PipelineTestAuthHandler>(PipelineTestAuthHandler.Scheme, _ => { });

            services.AddMvcCore().ConfigureApplicationPartManager(manager =>
                manager.ApplicationParts.Add(new AssemblyPart(typeof(PipelineProbeController).Assembly)));

            services.AddSingleton(Probe);
            services.AddSingleton<IStartupFilter, ProbeStartupFilter>();
        });
    }

    private static SqlConnectionStringBuilder TestConnectionString()
    {
        var config = new ConfigurationBuilder().AddJsonFile("appsettings.json").Build();
        var builder = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection")!);
        if (!string.Equals(builder.InitialCatalog, "DBTeknoPark_Test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Pipeline testleri yalnızca DBTeknoPark_Test ile çalışır: {builder.InitialCatalog}");
        builder.Encrypt = false;
        return builder;
    }

    private static void AssertEffectiveConnectionIsTestDatabase(IServiceCollection services)
    {
        var descriptor = services.LastOrDefault(d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
        if (descriptor?.ImplementationFactory == null)
            throw new InvalidOperationException("DbContextOptions<ApplicationDbContext> kaydı bulunamadı; bağlantı doğrulanamadı.");

        var original = descriptor.ImplementationFactory;
        services.Remove(descriptor);
        services.Add(new ServiceDescriptor(
            descriptor.ServiceType,
            serviceProvider =>
            {
                var options = (DbContextOptions<ApplicationDbContext>)original(serviceProvider);
                var connectionString = RelationalOptionsExtension.Extract(options).ConnectionString;
                if (string.IsNullOrWhiteSpace(connectionString))
                    throw new InvalidOperationException("Etkin bağlantı dizesi okunamadı; bağlantı doğrulanamadı.");

                var effective = new SqlConnectionStringBuilder(connectionString);
                var expected = TestConnectionString();
                if (!string.Equals(effective.DataSource, expected.DataSource, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(effective.InitialCatalog, expected.InitialCatalog, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"Etkin bağlantı test DB'si değil: {effective.DataSource}/{effective.InitialCatalog}");
                return options;
            },
            descriptor.Lifetime));
    }

    public HttpClient CreateSecureClient()
        => CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    private sealed class FakeReservationPolicyProvider : IReservationPolicyProvider
    {
        public ReservationPolicySettings Current { get; } = new();
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeOperationalPolicyProvider : IOperationalPolicyProvider
    {
        public OperationalPolicySettings Current { get; } = new();

        public bool TryGetCurrent(out OperationalPolicySettings settings)
        {
            settings = Current;
            return true;
        }

        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ProbeStartupFilter(PipelineScopeProbe probe) : IStartupFilter
    {
        public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(
            Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next)
            => app =>
            {
                app.Use(async (context, pipeline) =>
                {
                    try
                    {
                        await pipeline();
                    }
                    finally
                    {
                        var userId = context.Request.Headers[PipelineTestAuthHandler.UserHeader].ToString();
                        if (!string.IsNullOrEmpty(userId))
                            probe.Capture(userId, context.RequestServices.GetRequiredService<PermissionScopeContext>());
                    }
                });
                next(app);
            };
    }
}

[Collection("Database collection")]
public class ProductionErrorPipelineTests(PipelineWebApplicationFactory factory)
    : IClassFixture<PipelineWebApplicationFactory>
{
    private const string ErrorPageMarker = "Beklenmeyen Bir Hata Oluştu";

    private static string NewUser() => $"pipeline-{Guid.NewGuid():N}";

    private static HttpRequestMessage Request(HttpMethod method, string path, string userId)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(PipelineTestAuthHandler.UserHeader, userId);
        return request;
    }

    [Fact]
    public async Task Get_ActionThrows_RendersRealErrorPageWith500AndInitializesScopeOnce()
    {
        var userId = NewUser();
        using var client = factory.CreateSecureClient();

        var response = await client.SendAsync(Request(HttpMethod.Get, "/__pipeline/throw", userId));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(ErrorPageMarker, body);
        Assert.Equal(1, factory.Cache.Calls(userId));
        Assert.Equal(userId, factory.Probe.Get(userId)?.InitializedUserId);
    }

    [Fact]
    public async Task Post_ActionThrows_RendersRealErrorPageWith500AndInitializesScopeOnce()
    {
        var userId = NewUser();
        using var client = factory.CreateSecureClient();

        var response = await client.SendAsync(Request(HttpMethod.Post, "/__pipeline/throw", userId));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(ErrorPageMarker, body);
        Assert.Equal(1, factory.Cache.Calls(userId));
        Assert.Equal(userId, factory.Probe.Get(userId)?.InitializedUserId);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task ErrorReExecution_DoesNotWidenScopeOrChangeInitializedUser(string method)
    {
        var userId = NewUser();
        factory.Cache.Returns(userId, new UserScopeDto { GlobalAccess = false, SpaceRootPaths = ["/1/"] });
        using var client = factory.CreateSecureClient();

        var response = await client.SendAsync(Request(new HttpMethod(method), "/__pipeline/throw", userId));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var snapshot = factory.Probe.Get(userId);
        Assert.NotNull(snapshot);
        Assert.Equal(userId, snapshot.InitializedUserId);
        Assert.False(snapshot.GlobalAccess);
        Assert.Equal(["/1/"], snapshot.RootPaths);
        Assert.False(snapshot.Includes2);
        Assert.Equal(1, factory.Cache.Calls(userId));
    }

    [Fact]
    public async Task Get_ScopeInitializationFails_ErrorPageStillRendersAndCacheIsNotReloaded()
    {
        var userId = NewUser();
        factory.Cache.Fails(userId, new PipelineProbeException());
        using var client = factory.CreateSecureClient();

        var response = await client.SendAsync(Request(HttpMethod.Get, "/__pipeline/throw", userId));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(ErrorPageMarker, body);
        Assert.Equal(1, factory.Cache.Calls(userId));
        Assert.Null(factory.Probe.Get(userId)?.InitializedUserId);
    }

    [Fact]
    public async Task Post_ScopeInitializationFails_ErrorPageStillRendersAndCacheIsNotReloaded()
    {
        var userId = NewUser();
        factory.Cache.Fails(userId, new PipelineProbeException());
        using var client = factory.CreateSecureClient();

        var response = await client.SendAsync(Request(HttpMethod.Post, "/__pipeline/throw", userId));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(ErrorPageMarker, body);
        Assert.Equal(1, factory.Cache.Calls(userId));
        Assert.Null(factory.Probe.Get(userId)?.InitializedUserId);
    }

    [Fact]
    public async Task Get_ActionSucceeds_InitializesScopeOncePerRequest()
    {
        var userId = NewUser();
        using var client = factory.CreateSecureClient();

        var first = await client.SendAsync(Request(HttpMethod.Get, "/__pipeline/ok", userId));
        var second = await client.SendAsync(Request(HttpMethod.Get, "/__pipeline/ok", userId));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(2, factory.Cache.Calls(userId));
        Assert.Equal(userId, factory.Probe.Get(userId)?.InitializedUserId);
    }
}
