using System.Security.Claims;
using KiraTakip.Application.DependencyInjection;
using KiraTakip.Auditing;
using KiraTakip.Infrastructure.DependencyInjection;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Models.Dtos.Document;
using KiraTakip.Models.Enums;
using KiraTakip.Services.Interfaces.Documents;
using KiraTakip.Services.Interfaces.Identity;
using Microsoft.AspNetCore.Http;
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

        services.AddSingleton<IHttpContextAccessor>(new FixedHttpContextAccessor());
        services.AddScoped<ICurrentUserContext, ToolCurrentUser>();
        services.AddScoped<IAuditContext, ToolAuditContext>();
        services.AddScoped<IDocumentAccessPolicy, ToolDocumentAccessPolicy>();
        services.AddScoped<ICurrentUserPermissions, ToolCurrentUserPermissions>();

        services.AddInfrastructureModule(configuration);
        services.AddRepositoryModule();
        services.AddApplicationModule();

        // Bu çağrı tüm kayıtlardan SONRA olmalıdır (Web Program.cs ile aynı kural).
        services.AddTransactionalProxies();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private sealed class FixedHttpContextAccessor : IHttpContextAccessor
    {
        private readonly HttpContext _context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, ImportConstants.AuditUser)],
                ImportConstants.AuditUser))
        };

        public HttpContext? HttpContext
        {
            get => _context;
            set { }
        }
    }

    private sealed class ToolCurrentUser : ICurrentUserContext
    {
        public string? UserId => ImportConstants.AuditUser;
        public UserType? UserType => null;
        public int? TenantId => null;
        public bool IsKiraciUser => false;
    }

    private sealed class ToolAuditContext : IAuditContext
    {
        public string? UserId => ImportConstants.AuditUser;
        public UserType? UserType => null;
        public int? TenantId => null;
        public string? IpAddress => null;
        public string? UserAgent => null;
    }

    private sealed class ToolDocumentAccessPolicy : IDocumentAccessPolicy
    {
        public Task<DocumentAccessContext> GetAsync(DocumentOperation operation, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("Aktarım aracı belge erişimi kullanmaz.");
    }

    private sealed class ToolCurrentUserPermissions : ICurrentUserPermissions
    {
        public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }
}
