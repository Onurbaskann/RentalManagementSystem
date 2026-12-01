using KiraTakip.Application.DependencyInjection;
using KiraTakip.Infrastructure.DependencyInjection;
using KiraTakip.Infrastructure.Transactions;
using KiraTakip.Services.Interfaces.Settings;
using KiraTakip.Web.DependencyInjection;
using KiraTakip.Web.Helpers;
using KiraTakip.Web.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Register Dependency Modules
builder.Services.AddInfrastructureModule(builder.Configuration);
builder.Services.AddIdentityModule();
builder.Services.AddRepositoryModule();
builder.Services.AddApplicationModule();
builder.Services.AddValidationModule();
builder.Services.AddWebModule(builder.Configuration);

// ITransactionalService implement eden tüm servisleri otomatik transaction proxy ile sar.
// Bu çağrı TÜM AddScoped/AddTransient/AddSingleton register'larından SONRA olmalıdır.
builder.Services.AddTransactionalProxies();

var app = builder.Build();

HashidsExtensions.Configure(app.Services);

if (app.Configuration.GetValue<bool>($"{ReverseProxySettings.SectionName}:Enabled"))
    app.UseForwardedHeaders();

app.UseTurkishCulture();

// Production: teknik detaylar gizlenir, kullanıcı dostu hata sayfası gösterilir.
// Development: hata ayıklama için detaylı developer exception page açılır.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.SeedAsync();
await app.InitializeSystemSettingsAsync();
FormatHelpers.Configure(app.Services.GetRequiredService<IBusinessClock>());

app.Run();

public partial class Program;
