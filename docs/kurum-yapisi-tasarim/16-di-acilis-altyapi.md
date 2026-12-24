# R6 — DI, açılış, altyapı (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi, appsettings/.env açılmadı. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> APP=`src/KiraTakip.Application`, INF=`Infrastructure`, WEB=`Web`, T=`tests/KiraTakip.Tests`, TOOL=`tools/KiraTakip.ExcelAktarim`.

## (a) DI haritası ve riskler
- Sıra: `WEB/Program.cs:9-14` Infrastructure → Identity → Repository → Application → Validation → Web; `:18` AddTransactionalProxies; `:21` Build; `:49` SeedAsync; `:50` InitializeSystemSettings.
- Öneri: `AddInstitution(builder.Configuration)` `:14` ile `:18` arasında. Aynı çağrı `TOOL/ImportServices.cs:50-53` arasına, `T/Integration/SecurityLifecycle/LifecycleHost.cs:98-101` ve `T/Architecture/Security/TransactionalProxyResolutionTests.cs:32-35` içine de gerekir.
- `APP/DependencyInjection/ApplicationModule.cs:127-143` AddBusinessRulesModule her `IBusinessRules` arayüzü için `types.Single` (`:137`). **Ana risk:** aynı arayüzün ikinci somut sınıfı (kurum alt sınıfı) eklenirse açılışta patlar; abstract taban + iki kurum sınıfı da patlar. Çözüm: kurumla değişen arayüzler `IBusinessRules` taramasının dışında, AddInstitution'da açıkça kaydedilsin.
- `ILeaseApplicationRules` `IBusinessRules` değil, elle kayıtlı (`ApplicationModule.cs:75`).
- `services.Replace`: varsayılan kayıt önceden durursa AddInstitution unutulduğunda uygulama **sessizce varsayılan kuralla** çalışır; fail-closed ile çelişir. Ortak varsayılan kayıt koymayıp yalnız `AddScoped<IX, KurumX>` daha güvenli.
- Proxy: `INF/Transactions/ServiceCollectionExtensions.cs:23-28` yalnız `ImplementationType` dolu ve (`ITransactionalService` veya `[Transactional]` metotlu) kayıtları sarıyor. Factory kayıt sarılmıyor. Proxy'den sonra yapılan Replace proxy'yi ezer.
- Kural sınıfları **düz** olmalı (bugün hiçbir `*Rules` `ITransactionalService` değil; çağıran servisin transaction'ında çalışıyorlar).
- `WEB/DependencyInjection/ValidationModule.cs:18-26` tüm `IValidator<T>` sınıflarını tarıyor; aynı `T` için kurum validator'ı eklenirse son kayıt kazanır (sıra belirsiz). Kurum validator'ı bu taramaya bırakılmamalı.

## (b) Ömür: Scoped
- `IOperationalPolicyProvider` ve `IReservationPolicyProvider` singleton (`INF/DependencyInjection/InfrastructureModule.cs:59-60`), kendi scope'unu açıyor (`OperationalPolicyProvider.cs:27`), captive sorunu yok.
- `LeaseApplicationRules` scoped bağımlılıklar alıyor (`:28-42`); singleton yapılırsa captive dependency.
- Kural sınıfları Scoped (mevcut kalıp `ApplicationModule.cs:140`). Durumsuz kurum profili singleton olabilir.

## (c) Konfigürasyon giriş noktaları
| Yer | Bugün | Kurum nasıl verilmeli |
|---|---|---|
| Web `Program.cs:7` | builder.Configuration | `Institution__Code`; AddInstitution içinde fail-closed |
| `INF/Persistence/ApplicationDbContextFactory.cs:36-45` | appsettings + env + BranchDatabaseGuard | **Gerekmez**: model ve migration ortak |
| `TOOL/DbContextProvider.cs:47-63` | Web appsettings + env | Aynı anahtar |
| `TOOL/ImportServices.cs:26-55` | dışarıdan IConfiguration | AddInstitution çağrısı; imza değişmez |
| `TOOL/Program.cs:69-70, 84, 106-117` | LoadConfiguration/Build/Create | Dry-run DI'sız çalışıyor; damga kontrolü ayrıca çağrılmalı |
| `TOOL/DesisToolSetup.cs:20-34` | DB'ye yazıyor | Damga kontrolü ilk yazmadan önce |
| `T/Infrastructure/DatabaseFixture.cs:22-38` | appsettings.json | Repository testleri kurum istemez; DI kuran testler açıkça verir |
| `T/.../LifecycleHost.cs:91-101`, `TransactionalProxyResolutionTests.cs:17-35` | in-memory config | `["Institution:Code"]` + AddInstitution |
| `T/Unit/ExcelAktarim/ImportServicesTests.cs:25,36,49`, `ServiceInputMapperTests.cs:134`, `T/Integration/ExcelAktarim/DesisActorBootstrapTests.cs:18-24` | in-memory → ImportServices.Build | Anahtar eklenmeli, yoksa fail-closed kırar |
| `T/Integration/Pipeline/ProductionErrorPipelineTests.cs:122-131` | `UseSetting(connection)` | `builder.UseSetting("Institution:Code", ...)` |
| `T/Architecture/DependencyInjectionArchitectureTests.cs:97-230` | modül modül, config'siz | AddInstitution ayrı kalırsa bozulmaz |

## (d) DB damgası
**Yerleşim:** `WEB/Hosting/SeedingExtensions.cs:22-23` guard'ından sonra, `:27-28` IdentitySeedService'ten **önce**. `InitializeSystemSettingsAsync` seed'den sonra çalıştığı için geç kalır. `BranchDatabaseGuard`'a eklenmemeli (main'e birleşirken kaldırılacak geçici sınıf, `:5`). Ayrı küçük sınıf; web ve araç ikisi de çağırmalı.

**Dikkat:** guard yalnız `DBTeknoPark_Test`, `DBTeknoPark`, `DBMulkYonetim_Test` kabul ediyor (`:11-19`).

**Seçenek 1, SistemAyarlari satırı:** artı migration yok; bilinmeyen anahtar silinmiyor (`SystemSettingDefaults.cs:13-27`), UI gizliyor (`SystemSettingService.cs:172-175`), güncellemeyi reddediyor (`:88-90`). Eksi: `T/Integration/Settings/SystemSettingTests.cs:50` aktif satır sayısını tanım sayısına eşitliyor → kırılır; soft delete'li tabloda değişmez kimlik; damga yoksa "yaz" silinmiş damgayı sessizce yeniden yazar.

**Seçenek 2, ayrı tek satırlık tablo:** artı ayarlardan ayrık, niyeti açık, UI ve testlere dokunmaz. Eksi: entity + configuration + migration. **Ajan önerisi: 2.**

## (e) Test etkisi
- `new *Service/*BusinessRules/*ApplicationRules/*Resolver(...)` içeren **89 test dosyası** (üst sınır).
- Etki kural arayüzünün eklendiği constructor'a bağlı: RateResolverService 16, PaymentBusinessRules 11, ChargeService 10, PaymentService 9, ReservationService 5, ChargeGenerationService 4, ReservationBusinessRules 4, TenantService 3, ReportService 3, StoreService 3, LeaseService 2, OnlinePaymentService 2, LeaseApplicationRules/LeaseGroupService/LeaseRateFreezeService/SpaceRateService 1.
- Genel ortak fabrika yok; kısmi: `T/Support/Reservations/ReservationBusinessRulesTestFactory.cs:8-17`, `LeaseServiceTestHarness.cs:161,292`, `SpaceTestSupport.cs:30`, `LifecycleHost`. Constructor'ı değişecek sınıf için önce küçük test fabrikası.

## (f) Mimari testler
Mevcut: kayıt/ömür theory'leri (`DependencyInjectionArchitectureTests.cs:97-148`), captive kontrolü (`:185-204`), kural kayıtları (`:208-219`, `BusinessRulesArchitectureTests.cs:14`), proxy çözümleme (`TransactionalProxyResolutionTests.cs:40-63`). `ValidateOnBuild` yalnız `T/Unit/Identity/UserPermissionCacheTests.cs:345`.

Eklenecekler:
1. **Her kurum kurulur:** theory (EgeTeknopark, EgeUniversitesi), `ValidateOnBuild=true, ValidateScopes=true`; her kural arayüzü çözülüp beklenen tip doğrulanır.
2. **Fail-closed:** boş ve bilinmeyen kodda exception.
3. **Tip kaydı:** kurum arayüzlerinde tek descriptor, `ImplementationType != null`, `ImplementationFactory == null`, Scoped.
4. **Kurum adı yalnız izinli klasörde:** `src/**/*.cs` ve `.cshtml` taranır (bin/obj/Migrations hariç). Şu an `src` ve `tools` `.cs` dosyalarında bu kurum adları geçmiyor.
5. **Host'lar AddInstitution çağırıyor.**

## (g) Açık sorular
1. Damgasız mevcut DB'de ilk açılışta otomatik yazılsın mı? Yanlış env değişkeniyle canlı DB yanlış damgalanabilir; elle SQL daha güvenli olabilir.
2. Ortak test DB'si (`DBTeknoPark_Test`) hangi kurumla damgalanacak? Kamu için ayrı test DB gerekir mi?
3. Kamu DB adı ne olacak? BranchDatabaseGuard listesi buna göre.
4. ExcelAktarim/DESİS hangi kuruma ait? Araç diğer kodu reddetsin.
5. "Kurum adı yalnız DI klasöründe" kuralı kural sınıflarının adını ve klasörünü kapsıyor mu?
6. Tam modül setiyle `ValidateOnBuild` host olmadan geçiyor mu? Doğrulanmadı.
