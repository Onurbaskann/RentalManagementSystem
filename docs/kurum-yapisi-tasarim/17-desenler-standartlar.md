# R7 — Mevcut desenler ve standartlar (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> A = `src\KiraTakip.Application`, D = `src\KiraTakip.Domain`, T = `tests\KiraTakip.Tests\Architecture`.

## (a) Mevcut desenler
- **Abstract base:** `D\Models\Entities\BaseEntity.cs:6,19`; `src\KiraTakip.Infrastructure\Persistence\Repositories\Common\Repository.cs:9` (`virtual` metotlar :18-74); `...\RepositoryBase.cs:6,31`; `src\KiraTakip.Web\TagHelpers\Uni\UniTemplateTagHelpers.cs:10`.
- İş kuralında kalıtım zinciri ya da `protected virtual` template method örneği yok. Önerilen zincir projede yeni bir desen olur.
- **IBusinessRules:** işaretleyici arayüz `A\Common\Exceptions\IBusinessRules.cs:11`. `AddBusinessRulesModule` (`A\DependencyInjection\ApplicationModule.cs:127`, çağrı :122) assembly'yi tarar, her arayüz için `types.Single(...)` ile tek somut sınıfı bulur ve Scoped kaydeder. 5 örnek: Payment, OnlinePayment, PaymentStoreRouting, Store, Reservation (ör. `A\Services\Payments\StoreBusinessRules.cs:9`, Domain statiklerini sarar).
- **Kritik:** kurum kural arayüzleri `IBusinessRules`'tan türememeli; iki kurum implementasyonu olunca `Single` açılışta patlar.
- **Constructor'dan alınan dar politika emsali:** `ILeaseApproverPolicy` (`A\Services\Interfaces\Leases\ILeaseApproverPolicy.cs:7`, uygulaması `src\KiraTakip.Web\Authorization\LeaseApproverPolicy.cs:6`).
- **Singleton politika sağlayıcı emsali:** `OperationalPolicyProvider` (`src\KiraTakip.Infrastructure\Settings\OperationalPolicyProvider.cs:9`).

## (b) Statik politikalar ve sarmalama
- Domain'de 48 `*Policy.cs` ve 25 `*Rules.cs` dosyası var (çoğu `*InputRules`, ayrıca `FieldRules`). `*Calculator` yok.
- Klasörleme modül bazlı: `D\{Banking,Charges,Documents,Financial,Identity,Leases,Payments,Pricing,Reporting,Reservations,Spaces,Tenants,Common}`.
- Application'da tek statik var: `A\Services\Identity\SpaceAssignmentPolicy.cs:10`.
- **Sarmalama kuralı:**
  - Kurum kural sınıfı yalnız kararı verir (bayrak ya da izin listesi). Hesabı Domain statiği yapar; kopyalanmaz.
  - Domain statikleri arayüz almaz, değeri parametre olarak alır. Emsal: `BillingSchedule(int Months, bool AnchoredMonthly)` (`D\Charges\BillingSchedule.cs:5`).
  - Domain içinden de birbirlerini çağırıyorlar (`D\Leases\FrozenRateAmountPolicy.cs:65`).
  - Sadece bir statiği aynen ileten arayüz metodu açılmamalı.
- **S3 etkisi:** `operationalPolicyProvider.Current.AnchoredMonthlyPeriods` okunan yerler (hepsi `IBillingRules`'a geçer): `ChargeGenerationService.cs:197`; `LeaseApplicationRules.cs:400`; `LeaseGroupService.cs:409`; `LeaseService.cs:62,67,541,814`; `LeaseTufeIncreaseService.cs:60,64,218`; `LeaseRateFreezeService.cs:394`; `StatisticsService.cs:111`. Ayar tanımı: `SystemSettingDefinitions.cs:46,106,267`; koruma: `SystemSettingService.cs:76`.

## (c) Katman, klasör, namespace
- Katman **Application**: yalnız Domain'e bağlı, MVC paketi yok (`A\KiraTakip.Application.csproj:10-15`); `CLAUDE.md` API/React için MVC'den bağımsızlık istiyor.
- Domain'e yeni tip gerekmiyor; Domain statikleri değerleri parametreyle alıyor.
- Klasör `src\KiraTakip.Application\Institutions\`, namespace `KiraTakip.Institutions` (Application'da mevcut kullanım `KiraTakip.Services.*`, `KiraTakip.Models.*`).
- **Kayıt:** ayrı `AddInstitutionModule(string code)`, içinde açık `switch`; reflection yok. `AddApplicationModule()` imzası değişmesin. Kodu `src\KiraTakip.Web\Program.cs:10-13` ve `tools\KiraTakip.ExcelAktarim\ImportServices.cs:44-55` geçirir (ikincisi `ValidateScopes` ile kuruyor). Kod boş ya da bilinmiyorsa açılış dursun.

## (d) Adlandırma
- Kod İngilizce, DB tablo ve kolonları Türkçe (`docs\refactor-turkish-to-english-migration.md:8`; `[Table("Sozlesmeler")]` `D\Models\Entities\Lease.cs:7`). İstisnalar: `IBankaHareketiParser`, `BorcTipiConsts`.
- `Ozel`, `Kamu`, `PublicSector`, `PrivateSector` için kod geleneği yok.
- Öneri: `InstitutionCategory { Private, Public }`; `BillingRulesBase` → `PrivateBillingRules` / `PublicBillingRules` → `EgeTeknoparkBillingRules` / `EgeUniversitesiBillingRules`. Kurum adları özel isim, çevrilmez. Onur "Ozel/Kamu" diyor; onay gerekir.

## (e) Etkilenen testler
- `T\BusinessRulesArchitectureTests.cs:14` ve `T\DependencyInjectionArchitectureTests.cs:208`: `IBusinessRules`'tan türetilmezse etkilenmez.
- `T\ServiceInputArchitectureTests.cs:9,47-66`: `KiraTakip.Services.Interfaces.*` altındaki her arayüz "tek DTO" kuralına tabi. Kural arayüzleri `KiraTakip.Institutions`'ta durursa kapsam dışı; başka yere konursa `TechnicalContracts` listesine (:28-41) eklenmeli.
- `AddApplicationModule` kullanan ve kurum kaydı gerekebilecekler (tek tek incelenmedi): `T\DependencyInjectionArchitectureTests.cs`, `T\Payments\PaymentStoreRoutingArchitectureTests.cs`, `T\Security\TransactionalProxyResolutionTests.cs`, `T\Stores\StoreArchitectureTests.cs`, `tests\KiraTakip.Tests\Integration\SecurityLifecycle\LifecycleHost.cs`.
- Constructor değişince elle `new` yapan testler kırılır: `ChargeGenerationService` 6, `SystemSettingService` 7, `StatisticsService` 4, `LeaseService` 2, `LeaseTufeIncreaseService` 2, `LeaseRateFreezeService`, `LeaseGroupService` ve `LeaseApplicationRules` birer yer.
- `T\BusinessTimeArchitectureTests.cs` sistem saatini, `T\SourceEncodingArchitectureTests.cs` bozuk Türkçe kodlamayı yasaklar; yeni dosyalar da kapsamda.
- Katman referansını denetleyen ayrı bir test görülmedi.

## Standartlar
- Ayrı bir kod standardı belgesi yerine `CLAUDE.md` mimari sabitleri ve `docs\refactor-kod-standardi-uygulama-plani.md`.
- İlgili kurallar: servis girdisi tek DTO; controller yalnız iletir, istek bağlamı DTO'ya konmaz; `IBusinessClock`; yeni write endpoint yeni izin ister; magic string yok (kurum kodları sabit olmalı).

## (f) Over-engineering sınırları
- Projede generic repository **var** (`Repository.cs:9`, `IRepository.cs:5`). MediatR ve strategy factory yok; eklenmemeli.
- **Asıl risk:** zincir her arayüz için 5 sınıf demek (base, 2 kategori, 2 kurum). 5 arayüz 25 sınıf eder, çoğu boş kalır.
- **En sade başlangıç, ~9 tip, hepsi Application'da:** `InstitutionCategory`; `InstitutionProfile` (Code, Category, yetenekler; singleton record); `IBillingRules` (S3, S4); 5 kural sınıfı; kayıt extension'ı (kod sabitleri yanında).
- Kategori/sektör gizleme (S6) ve modül kapatma (S12) için profildeki yetenek bayrağı yeterli; ayrı arayüz açılmasın. S5 ortak kural, kurum sınıfına girmez.
- Yeni arayüz yalnız kanıtlı bir davranış farkı gelince açılsın.
- Factory, resolver, plugin taraması, DB'de kurum tablosu ve servislerde `if (Category == ...)` olmasın.

## (g) Açık sorular
1. Sınıf adları İngilizce (`Private`/`Public`) mi, `Ozel`/`Kamu` mu?
2. Yeni arayüz için de 5 sınıflık zincir zorunlu mu? Alternatif: fark olmayan seviyeyi atlamak; bu onaylı zincirden sapar.
3. Kurum kodu yapılandırmada mı duracak, DB ile eşleşmesi açılışta doğrulanacak mı?
4. DESİS aracı DI'ı ayrıca kuruyor (`ImportServices`); S3'teki ayar açma kodu faz planında ayrıca ele alınmalı.
