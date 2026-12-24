# 10 — Altyapı: DI, açılış, veri modeli, araçlar, test

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; kod ve test çalıştırılmadı. Sentez: [00-sentez.md](00-sentez.md).
> Kısaltmalar: App = `src/KiraTakip.Application`, Infra = `src/KiraTakip.Infrastructure`, Web = `src/KiraTakip.Web`, Tool = `tools/KiraTakip.ExcelAktarim`, Test = `tests/KiraTakip.Tests`.

## 1. DI ve açılış haritası
- Modüller `Web/Program.cs:10-15` sırasıyla: Infrastructure, Identity, Repository, Application, Validation, Web. Ardından `AddTransactionalProxies()` (`:19`), `Build` (`:21`), `SeedAsync` (`:49`), `InitializeSystemSettingsAsync` (`:50`).
- Kayıt satırları: ApplicationModule 56, Infrastructure 24, Repository 41, Identity 9, Validation 1 (reflection), Web 5 (+3 HostedService, `Web/DependencyInjection/WebModule.cs:78-80`).
- Yaşam süresi: servis ve repository'ler Scoped; cache, policy provider, clock, Hashids, parser Singleton (`Infra/DependencyInjection/InfrastructureModule.cs:59,89-90`). `AddHttpClient` tipli istemci (`:73`).
- Decorator: tek mekanizma Castle transaction proxy (`Infra/Transactions/ServiceCollectionExtensions.cs:19-55`). Autofac ve keyed kayıt yok.
- İş kuralı sınıfları reflection ile kaydedilir, arayüz başına **tek** somut sınıf zorunlu (`types.Single`, `App/DependencyInjection/ApplicationModule.cs:127-142`).
- `SeedAsync` (`Web/Hosting/SeedingExtensions.cs:20-93`): DB guard, IdentitySeed, yalnız Development'ta eksik ayarlar ve deneme seed'i. Policy'ler açılışta yenilenir (`SystemSettingInitializationExtensions.cs`).

## 2. Kurum parametresi için somut nokta
- **Okuma:** `Web/Program.cs:8` civarı (modüllerden önce), ör. `Kurum:Kod`, ortam değişkeni `Kurum__Kod`. Enum'a bir kez çevrilip `AddApplicationModule(kurum)`'a verilmeli, ayrıca `KurumBilgisi` singleton kaydedilmeli.
- **Doğrulama:** boş, bilinmeyen veya sayısal değer `builder.Build()`'den önce `InvalidOperationException`. `Enum.TryParse` sayıları da kabul eder; `Enum.IsDefined` veya açık sözlük gerekir. EbysProxy'deki "varsayılan = base" yerine açılış hatası: yanlış kurumla sessizce çalışmak mali veri üretir. Base'i kullanan kurum da switch'te açıkça yazılmalı.
- **Kurum ve DB eşleşmesi:** bugün yalnız DB adı denetleniyor (`Infra/Persistence/BranchDatabaseGuard.cs:11-13,29-49`). DB'de kurum damgası tutulup açılışta karşılaştırılmalı.
- **Testler:** `DatabaseFixture` kendi `appsettings.json`'ını okuyor, host kurmuyor; kurum test koduna parametre. Host testi `builder.UseSetting(...)` (`Test/Integration/Pipeline/ProductionErrorPipelineTests.cs:129-130`).
- Parametresiz `AddApplicationModule()` çağıran DI testleri (`Test/Architecture/DependencyInjectionArchitectureTests.cs:97-106,151-219`) güncellenmeli.
- **DESİS aracı:** `Tool/DbContextProvider.cs:47-62` Web'in appsettings'ini ve ortam değişkenlerini okuyor. Kurum `Tool/ImportServices.cs:44-53`'teki modül çağrılarına geçirilmeli (çağıranlar `Tool/Program.cs:70,117` ve testler `ImportServicesTests.cs:25,36,49`, `ServiceInputMapperTests.cs:134`, `DesisActorBootstrapTests.cs:24`). Araç beklenen kurumu doğrulamalı.
- DesisToolSetup kurum kararlarını kod içinde veriyor (online ödemeyi kapatma, `AnchoredMonthlyPeriods`'u açma); "kurum profili"ne taşınmaya aday.

## 3. Servis kalıbı ve kalıtım engelleri
- Kalıp: arayüz başına tek `public class` + primary constructor. `sealed/partial/abstract` servis ve `virtual/protected` üye yok. Dil düzeyinde engel yok, ama hook da yok.
- **Büyük sınıflar:** LeaseService 1151 satır / 21 bağımlılık (`App/Services/Leases/LeaseService.cs:38-59`), ReservationService 972 / 12, ChargeGenerationService 811 / 12, LeaseGroupService 808, LeaseApplicationRules 708 / 14, LeaseRateFreezeService 695. Türetilen sınıf bu listeyi `: base(...)` ile tekrarlar; base'e bağımlılık eklemek tüm kurum sınıflarını ve `new` yapan testleri kırar (PaymentService 9, ReservationService 6, ChargeGenerationService 6, LeaseService 2 yer).
- Primary ctor parametreleri private; türetilen sınıf erişemez. Aynı parametreyi hem base'e geçirip hem kullanmak CS9107 verir.
- Services altında 65 `private static` üye; kurumca değişecek olanlar `protected virtual` olmalı. Akış adımlara bölünmeden hook noktası çıkmaz.
- **Asıl engel static policy'ler:** Domain+Application'da 49 `static class *Policy|*Calculator` (ör. `ChargeProrationPolicy`, `ChargeDueDatePolicy`, `TufeIncreasePolicy`, `LeaseRatePolicy`, `PaymentRoutingPolicy`). Override edilemez; Application, Domain ve bir Web validator'ında (`Web/Validators/LeaseGroupViewModelValidators.cs`) doğrudan çağrılıyor. Kurumca değişen kural servis hook'unun arkasına ya da `IXPolicy` arayüzüne alınmalı; validator tarafındaki çağrılar kurum farkını atlar.
- **Transaction proxy tuzakları:** yalnız `ImplementationType != null` kayıtları sarar (`ServiceCollectionExtensions.cs:24-27`); `AddScoped<IX>(sp => ...)` transaction'ı **sessizce** kaybettirir. `AddScoped<IX, KurumX>` sorunsuz. Kurum kayıtları `Program.cs:19`'dan önce olmalı.

## 4. Kayıt seçenekleri
- **(a) switch ile `AddScoped<IX, KurumX>`:** basit, proxy uyumlu; switch onlarca servise dağılır. Uygun yer Application modülü.
- **(b) keyed services:** açılışta tek seçim için gereksiz; `AddTransactionalProxies` keyed descriptor'da `ImplementationType` okurken istisna atabilir (doğrulanmadı). **Önerilmiyor.**
- **(c) kurum başına extension (`AddEgeUniversitesi()`):** kurumun tüm farkları tek dosyada, araç da aynısını kullanır; ortak kayıttan sonra `services.Replace(...)`. Unutulan override base'e sessizce düşer (mimari testle kapatılır). `AddScoped` ile ikinci kayıt `Single()` kullanan DI testlerini bozar; `Replace` kullanılmalı.
- **(d) BaseX → KamuX → EgeUniversitesiX:** kategori ortakları tek yerde; derin kalıtım, kırılgan base, boş ara sınıflar.
- **Öneri:** kayıt için (c) + içeride kategori extension'ı (`AddKamu()` → `AddEgeUniversitesi()`). Sınıflar ihtiyaç doğdukça türetilsin; ara katman yalnız gerçek ortak davranış varsa. Küçük farklar için strateji arayüzü veya SystemSettings. Kural: **"değer farkı = ayar, algoritma farkı = sınıf"**.
- Reflection kayıtları uyarlanmalı: kuruma özel `*BusinessRules` `types.Single`'ı açılışta patlatır (`ApplicationModule.cs:137`); kuruma özel `IValidator<T>` `Web/DependencyInjection/ValidationModule.cs`'de ikinci kayıt olur, sonuncu sessizce kazanır.

## 5. Veri modeli
- Tek `ApplicationDbContext`; konfigürasyonlar assembly'den (`Infra/Persistence/ApplicationDbContext.cs:164`), tek migration zinciri. Query filter'lar soft-delete ve kiracı izolasyonu (`:166-209`); kurum filtresi yok.
- **Tek şema + nullable kolon:** az ve genel alanlar için.
- **1:1 uzantı tablosu** (ör. `LeaseKamuBilgisi`): tipli, FK ve CHECK korunur; tablo her DB'de oluşur, yalnız ilgili kurum doldurur. Kalıcı kurum farkları için öneri.
- **EAV:** mevcut örnek `SpaceAttributeDefinition`/`SpaceAttributeValue`/`SpaceTypeDefaultAttribute`. Bilgi amaçlı alanlara uygun; hesaba giren alanlara değil.
- **Kuruma göre opsiyonel şema:** `IModelCacheKeyFactory` ve ayrı migration seti gerektirir. Önerilmiyor.
- **Seed:** `SystemSettingDefaults.EnsureMissingAsync` (`Infra/Settings/SystemSettingDefaults.cs:11-28`) tek varsayılan kümesi; kurum bazlı varsayılan için `DefaultValue` kurum profilinden ezilmeli. `SeedDataService` 3231 satır; `SpaceSeedData` Ege/Teknokent verisine sabit. Sistem tanımları (borç tipi, kategori, sektör) ile kurum demo verisi ayrılmalı.

## 6. Test stratejisi
- **Mevcut mimari testler:** DI kayıt tipi ve ömrü; iş kuralı kayıtları; sistem saati yasağı; servis girdi imzaları; InputRules/kolon uzunlukları; kaynak kodlaması; sidebar ve SpaceTreeSelect view kuralları. Test dosyası: Unit 148, Integration 135, Architecture 41, Support 11.
- **Harness:** `LeaseServiceTestHarness` (343 satır) `AnchoredMonthly`/`FreezePolicy` varyantı veriyor; kurum parametresi ve tek servis fabrikası eklenmeli. Ortak senaryolar abstract test sınıfında, kurum başına türetilmiş sınıfla koşulmalı.
- **Eklenecek testler:** her enum değeri için gerçek modüllerle kurulum + `ValidateOnBuild`/`ValidateScopes`; kurum başına "arayüz → somut tip" tablosu; kurum sınıfı `ITransactionalService` ise proxy ile sarılmış mı; her `<Kurum><Servis>` kayıtlı mı ve doğru base'den mi; kaynak taraması: kurum kodu yalnız `DependencyInjection/`, açılış ve araçta; `if/switch (kurum ...)` ortak serviste ve view'da yasak (`BusinessTimeArchitectureTests` kalıbı).
- DI testlerindeki `InlineData` listesi kuruma göre parametrelenmeli (`DependencyInjectionArchitectureTests.cs:48-106`).

## 7. Riskler ve açık sorular
Riskler:
- Hook'suz büyük servislerde refaktör davranış bozabilir; önce karakterizasyon testi.
- Entegrasyon testleri tek paylaşılan DB'ye bağlı; DB ayarı kurumlar arasında farklıysa testler birbirini etkiler.
- Help bölümlerinde kurum adı/terimi (6 dosya).

Açık sorular:
1. Her kurum ayrı deploy + ayrı DB mi? (Varsayıldı.)
2. DESİS verisi ve `DBMulkYonetim_Test` Ege Üniversitesi'ne mi ait?
3. Mevcut Ege Teknopark davranışı base mi olacak, yoksa base nötr olup Teknopark da türetilmiş mi?
4. SystemSettings ile yönetilen farklar sınıfa mı taşınacak, ayar mı kalacak?
5. Dış entegrasyonlar (Paratika, Akbank parser, SMTP kimliği, gönderen adı) kuruma göre değişecek mi?
