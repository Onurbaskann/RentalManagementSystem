using System.Security.Claims;
using KiraTakip.Application.DependencyInjection;
using KiraTakip.Auditing;
using KiraTakip.Data;
using KiraTakip.Infrastructure.DependencyInjection;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Institutions;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Entities;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using KiraTakip.Services.Interfaces.Leases;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KiraTakip.ExcelAktarim;

/// <summary>
/// Uygulamanın kendi DI modülleriyle (Web katmanı olmadan) servis sağlayıcısı kurar.
/// Web'e ait tek eksik parçalar (geçerli kullanıcı, denetim bağlamı, belge erişim politikası, izin okuma) araç içinde karşılanır.
/// </summary>
public static class ImportServices
{
    public static ServiceProvider Build(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddLogging();

        var actor = new ToolActor();
        services.AddSingleton(actor);
        services.AddSingleton<IHttpContextAccessor>(new FixedHttpContextAccessor(actor));
        services.AddScoped<ICurrentUserContext, ToolCurrentUser>();
        services.AddScoped<IAuditContext, ToolAuditContext>();
        services.AddScoped<IDocumentAccessPolicy, ToolDocumentAccessPolicy>();
        services.AddScoped<ICurrentUserPermissions, ToolCurrentUserPermissions>();
        services.AddScoped<ILeaseApproverPolicy, ToolLeaseApproverPolicy>();

        services.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<ApplicationDbContext>();
        services.AddScoped<DesisActorBootstrap>();

        services.AddInfrastructureModule(configuration);
        services.ConfigureDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"),
                sql => sql.CommandTimeout(DesisToolSetup.CommandTimeoutSeconds)));
        services.AddRepositoryModule();
        services.AddApplicationModule();
        services.AddInstitutionModule(configuration);

        // Bu çağrı tüm kayıtlardan SONRA olmalıdır (Web Program.cs ile aynı kural).
        services.AddTransactionalProxies();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private sealed class FixedHttpContextAccessor(ToolActor actor) : IHttpContextAccessor
    {
        private HttpContext? _context;

        public HttpContext? HttpContext
        {
            get => _context ??= new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, actor.Id)],
                    ImportConstants.AuditUser))
            };
            set { }
        }
    }

    private sealed class ToolCurrentUser(ToolActor actor) : ICurrentUserContext
    {
        public string? UserId => actor.Id;
        public UserType? UserType => null;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
    }

    private sealed class ToolLeaseApproverPolicy : ILeaseApproverPolicy
    {
        public Task<bool> CanApproveLeaseAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> CanApproveGroupAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> CanEditBilledAreaAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class ToolAuditContext(ToolActor actor) : IAuditContext
    {
        public string? UserId => actor.Id;
        public UserType? UserType => null;
        public int? TenantId => null;
        public string? IpAddress => null;
        public string? UserAgent => null;
    }

    private sealed class ToolDocumentAccessPolicy : IDocumentAccessPolicy
    {
        // Araç yalnız kendi oluşturduğu sözleşme taslağına belge ekler (aynı türde ikinci ve sonraki dosyalar).
        public Task<DocumentAccessContext> GetAsync(DocumentOperation operation, CancellationToken cancellationToken = default)
            => operation == DocumentOperation.UploadLeaseDraft
                ? Task.FromResult(new DocumentAccessContext([DocumentOwnerType.Lease]))
                : throw new NotSupportedException("Aktarım aracı yalnız sözleşme taslağına belge yükler.");
    }

    private sealed class ToolCurrentUserPermissions : ICurrentUserPermissions
    {
        public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }
}
