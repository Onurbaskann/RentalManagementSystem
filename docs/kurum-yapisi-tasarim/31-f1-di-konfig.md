# F1 ikinci araştırma — DI ve konfigürasyon (rapor)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi, appsettings/.env açılmadı. Değerlendirme `F1-plan.md`'de.
> APP=src/KiraTakip.Application, INF=src/KiraTakip.Infrastructure, WEB=src/KiraTakip.Web, TOOL=tools/KiraTakip.ExcelAktarim, T=tests/KiraTakip.Tests.

## (a) Modülün yeri ve imzası
- Yer: `APP/Institutions/InstitutionModule.cs` (namespace KiraTakip.Institutions). Web'e konamaz: TOOL yalnız Infrastructure projesini referanslıyor ve modülü `ImportServices` de çağıracak.
- İmza: `public static IServiceCollection AddInstitutionModule(this IServiceCollection services, IConfiguration configuration)`
- **APP csproj'da Configuration referansı yok** (`APP/KiraTakip.Application.csproj:9-12`). Geçişli referans derlenerek denenmedi; `Microsoft.Extensions.Configuration.Abstractions` 9.0.* açıkça eklenmeli. APP kodunda bugün IConfiguration kullanımı yok.
- IConfiguration alan modül emsali: `INF/DependencyInjection/InfrastructureModule.cs:27`, `WEB/DependencyInjection/WebModule.cs:20-22`.
- Program.cs sırası: :7 CreateBuilder, :10 Infrastructure, :11 Identity, :12 Repository, :13 Application, :14 Validation, :15 Web, :19 AddTransactionalProxies, :21 Build, :49 SeedAsync, :50 InitializeSystemSettings.
- **Ekleme: :15'ten hemen sonra.**

## (b) Config okuma yolu
- Projede Options (`InfrastructureModule.cs:66-72`, `WebModule.cs:28-34` Bind+Validate+ValidateOnStart) ve doğrudan okuma (`InfrastructureModule.cs:37, :79`, `WEB/Program.cs:25`, `SeedingExtensions.cs:30`) var.
- Öneri: `configuration["Institution:Code"]` + açık `switch`; `default` → `InvalidOperationException` (anahtar, gelen değer, geçerli kodlar); `services.AddSingleton(new InstitutionProfile(code, category))`.
- Options değil, çünkü ValidateOnStart yalnız host başlarken çalışır; TOOL ve testler host kurmuyor.

## (c) Çağrı noktaları
| Nokta | Config bugün | Eklenecek |
|---|---|---|
| `WEB/Program.cs:15` sonrası | builder.Configuration | modül çağrısı |
| `TOOL/ImportServices.cs:50` sonrası (proxy :53) | `DbContextProvider.LoadConfiguration` (:47-63) | `services.AddInstitutionModule(configuration);` |
| `T/Integration/SecurityLifecycle/LifecycleHost.cs` dict :86, modüller :95-101 | in-memory | anahtar + çağrı |
| `T/Architecture/Security/TransactionalProxyResolutionTests.cs` dict :20, modüller :29-35 | in-memory | anahtar + çağrı |
| `T/Unit/ExcelAktarim/ImportServicesTests.cs:21, :68` | in-memory → Build | yalnız anahtar |
| `T/Unit/ExcelAktarim/ServiceInputMapperTests.cs:130` | in-memory → Build | yalnız anahtar |
| `T/Integration/ExcelAktarim/DesisActorBootstrapTests.cs:20` | in-memory → Build | yalnız anahtar |
| `T/Integration/Pipeline/ProductionErrorPipelineTests.cs:130` | UseSetting | `UseSetting("Institution:Code", ...)` |

- TOOL `Program.cs`: DI kuran yollar DesisAsync (:70) ve ApplyAsync (:117). `DryRunAsync` (:77-95) DI'sız.
- Değişmeyenler: `DependencyInjectionArchitectureTests`, `StoreArchitectureTests:82-84`, `PaymentStoreRoutingArchitectureTests:52-53`, `ForwardedAuditContextTests`, `HashIdEncoderTests`, `UserPermissionCacheTests`.
- appsettings dosyaları gitignore'lu (`.gitignore:22-25`); her yerel ve sunucu config'ine `Institution:Code` elle eklenmeli.

## (d) ValidateOnBuild
- `BuildProductionLikeProvider` `TransactionalProxyResolutionTests.cs`'te, yalnız `ValidateScopes = true` (:37). `ValidateOnBuild` tek yerde: `UserPermissionCacheTests.cs:345`.
- Tam modül setinin host'suz ValidateOnBuild'den geçtiği doğrulanmadı (muhtemelen geçmez). Kurum testi yalnız `AddInstitutionModule` ile ValidateOnBuild kullanır.

## (e) Mimari test iskeleti (`T/Architecture/InstitutionArchitectureTests.cs`)
1. Theory (EgeTeknopark, Private), (EgeUniversitesi, Public): profil Code/Category, tek Singleton descriptor.
2. Theory null, "", "  ", "Bilinmeyen": `InvalidOperationException`.
3. Kurum adı taraması: emsal `BusinessTimeArchitectureTests.cs:30-70`; `src` + `tools`; izinli yol `KiraTakip.Application/Institutions/`; regex `EgeTeknopark|EgeUniversitesi`. Bugün eşleşme yok.

## (f) launchSettings planı
- Mevcut: `http` (127.0.0.1:5131), `https` (7398 + 5131), `IIS Express`; env `ASPNETCORE_ENVIRONMENT=Development`; iis 62474/44338.
- TOOL'da launchSettings yok; araç kurum kodunu WEB appsettings veya env'den alır.
- Yeni profiller `EgeTeknoTest`, `EgeKamuTest`: `commandName: Project`, https URL'leri, env `ASPNETCORE_ENVIRONMENT=Development`, `Institution__Code`, `ConnectionStrings__DefaultConnection=Server=<IP>;Database=DBMulkYonetim_Test;User Id=<KULLANICI>;Password=<SIFRE>;TrustServerCertificate=True`.
- Profil verilmezse ilk Project profili (`http`) kullanılır. `dotnet test` profilleri uygulamaz.
- Git: dosya takipli. `.gitignore`'a `**/Properties/launchSettings.json` + `git rm --cached`. Main'e birleşince diğer çalışma kopyalarında dosya silinir; önce yedek.

## (g) Açık sorular
1. Kod karşılaştırması: birebir (ordinal) önerilir.
2. Canlı profiller eklenirse bu dalda guard yüzünden açılmaz.
3. Mevcut `http`/`https`/`IIS Express` profilleri kalacak mı?
4. Repoda `launchSettings.example.json` şablonu tutulsun mu?
5. ExcelAktarim aracının kurum kilidi.
