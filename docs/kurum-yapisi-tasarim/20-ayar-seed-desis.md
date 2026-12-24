# R10 — Ayarlar, seed, DESİS aracı (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> App=src\KiraTakip.Application, Inf=src\KiraTakip.Infrastructure, Web=src\KiraTakip.Web, Tool=tools\KiraTakip.ExcelAktarim.

## Önce: karardaki çakışma
`Inf\Persistence\Migrations\20261224070903_AddAnchoredMonthlyPeriodsSetting.cs:13-17` her DB'ye `'false'` satırı ekliyor. Yeni kurulan boş Kamu DB'si de `false` alır. "Eski değer kurumla çelişirse açılış durur" kuralı düz uygulanırsa Kamu hiç açılmaz; bugün `true` yapan tek yer DESİS aracı.

Öneri: yalnız **değer profille çelişiyorsa VE aylık sözleşme varsa** dur. Aksi halde satırı yok say.

## (a) Ayar altyapısı ve AnchoredMonthly
**Altyapı**
- Tanımlar: `App\Settings\SystemSettingDefinitions.cs:65-121`. `AnchoredMonthlyPeriods` :106-108 (`false`), `OnlinePaymentEnabled` :94-96 (`true`).
- Policy üretimi: aynı dosya :254-274 (:267 `ParseRequiredBool(AnchoredMonthlyPeriods)`).
- Yükleme: `Inf\Settings\OperationalPolicyProvider.cs:25-43` ve `ReservationPolicyProvider`; açılışta `Web\Hosting\SystemSettingInitializationExtensions.cs:8-18`.
- Eksik satır ekleme: `Inf\Settings\SystemSettingDefaults.cs:11-27`. Web'de yalnız Development (`Web\Hosting\SeedingExtensions.cs:36-37`); canlıda satırlar migration'dan.
- Güncelleme: `App\Services\Settings\SystemSettingService.cs:78-152`.

**Taşımanın en küçük yolu**
- `OperationalPolicySettings.AnchoredMonthlyPeriods` (`App\Models\Settings\OperationalPolicySettings.cs:14`) kalsın; değeri provider profilden doldursun (`with { ... }`). Tüketiciler, ViewModel'ler, `_LeaseForm.cshtml:121`, `GroupForm.cshtml:101` ve test harness'i değişmez.
- `OnlinePaymentEnabled = profil.ModulVar && ayar`, aynı noktada.
- Silinecekler: tanım :46, :106-108, :267; kilit `SystemSettingService` :25 (`leaseRepository`), :27, :67-76, :130-136; `ILeaseRepository.cs:13` ve `LeaseRepository.cs:915-917` (`AnyMonthlyAsync`'in başka kullanıcısı yok; açılış kontrolü için kullanılacaksa kalsın); `IsLocked/LockReason` (`SystemSettingDtos.cs:17-18`, `AdminSystemSettingController.cs:95-96`, `Views\AdminSystemSetting\Edit.cshtml:40-60`, `Index.cshtml:45-49`) ve `SystemSettingErrorCodes.cs:5`. Tek kilitli ayar buydu.
- Ekran: tanımı olmayan satır listede görünmez (`ToListItem`, `SystemSettingService.cs:177-193`).
- Migration: eski migration'a dokunma. Satırı silen yeni migration açılış kontrolünü imkânsız kılar; satır kalsın.
- Testler (`tests\KiraTakip.Tests\Integration\Settings\SystemSettingTests.cs`): kilit testleri ve yardımcıları :303-373 kalkar; `Migration_ShouldSeedAllDefinedSystemSettings` :44-51 sayı eşitliği bekliyor, yetim satırla kırılır, uyarlanmalı.
- Modül yoksa `OnlinePaymentEnabled` ayarı gizlenmeli veya güncellemesi reddedilmeli.

## (b) Kuruma göre varsayılan adayları
| Ayar | Kanıt |
|---|---|
| AnchoredMonthlyPeriods | Var: karar ve `Tool\DesisToolSetup.cs:56-70`. Ayar olmaktan çıkar |
| OnlinePaymentEnabled | Var: `DesisToolSetup.cs:42-54` kapatıyor |
| BusinessTimeZoneId | Kurum farkı kanıtı yok |
| Hatırlatma, davet, sözleşme/dashboard eşikleri, banka toleransı, Reservation.* | Kanıt yok; bugünkü varsayılanlar kalsın |

Ayrı bir "kurum varsayılanı ezme" mekanizması şimdilik gerekmiyor (`08-ayar-rapor-belge.md`'deki `IInstitutionSettingDefaults` fazla; o dosyadaki bazı satır numaraları eskimiş).

## (c) Seed ayrımı
**Mevcut durum**
- HasData'da kurum verisi yok. Yalnız KIRA/DEPOZITO/DIGER (`ChargeTypeConfiguration.cs:18`) ve `ODEME_DEKONT` (`DocumentTypeConfiguration.cs:28`); ikisi de `Inf\Persistence\Seeding\SystemSeedData.cs:7-67`.
- Roller: `IdentitySeedService.cs:22-29`, her ortamda, kurumdan bağımsız.
- Geri kalan her şey `SeedingExtensions.cs:42-91` içinde, yalnız Development'ta ve Ege/demo: `SeedDataService.cs` ORTAK/PORTAL/TOPLANTI vb. :66-93, mağazalar :100, kategoriler :465-485, sektörler :487-503, tarifeler :505; `SpaceSeedData.cs:125-176` Teknokent blokları.
- Sonuç: **canlıda bugün kategori veya ek borç tipi seed'i yok.**

**Öneri**
1. Development bloğunun dışında (:37 sonrası) tek bir idempotent kurum seed'i. Profil yalnız liste verir (borç tipleri, belge türleri, kategoriler); "koda göre yoksa ekle". Silinmiş kaydı diriltmemek için `IgnoreQueryFilters` (mevcut :467 kullanmıyor).
2. Kamu listesi: tek kategori `KIRACI`/"Kiracı", sektör yok. Kod DESİS ile aynı olmalı (`Tool\Desis\DesisPlanModels.cs:38-39`), araç mevcut kaydı kullanır.
3. Demo bloğu (:42) yalnız Özel profilde çalışsın. **Mevcut tuzak:** Development'ta boş `DBMulkYonetim_Test` ile web açılırsa `isDbEmpty` bloğa girer ve :52-54 hata fırlatır. Bu koşul onu da çözer.
4. `SeedDataService`'i bölmeye gerek yok; demo verisi olarak kalsın.

## (d) DESİS aracı noktaları
- Parametre: `Tool\DbContextProvider.cs:47-64` Web appsettings ve ortam değişkenlerini okuyor; `Institution:Code` buradan gelir, yeni CLI argümanı gerekmez.
- Profil kaydı: `Tool\ImportServices.cs:44-50` (modül çağrıları).
- Kurum kilidi: `Tool\Program.cs:59-72` `DesisAsync` içinde, `ImportServices.Build`'den önce "kurum != EgeUniversitesi ise dur". `DesisImporter.RunAsync`'e (`Desis\DesisImporter.cs:144`) doğrudan giren testler de korunsun istenirse kontrol orada olmalı.
- DB: `BranchDatabaseGuard.EnsureDevelopmentDatabase` DESİS komutuna `DBTeknoPark_Test`'i de açıyor (`Inf\Persistence\BranchDatabaseGuard.cs:15-16`). `desis` için DB adı da `DBMulkYonetim_Test` olmalı.
- `DesisToolSetup.cs:33` ve :56-70 kalkar. `DisableOnlinePaymentAsync` (:32, :42-54), Kamu profilinde modül yoksa o da kalkar.
- `DesisImporter.cs:834` policy'den okuyor; provider çözümü ile değişmez.
- Sektör: `Desis\DesisCatalogPlanner.cs:16-17` ve `DesisImporter.cs:335-336` sektör oluşturuyor. "Kamuda sektör yok" kararıyla çelişiyor; kaldırılmalı (`Tenant.SectorId` nullable, `Tenant.cs:13`). Servis doğrulamalarında sektör zorunluluğu incelenmedi.
- Excel `dry-run/apply/validate` teknopark aktarımı: `apply` yalnız `DBTeknoPark_Test` (`Program.cs:107`, guard :21-22). Özel/EgeTeknopark kilidi konmalı. `dry-run` salt okuma (:77-96).
- `ToolPolicyProvider` (`DbContextProvider.cs:72-81`) yalnız saat için kullanılıyor; `AnchoredMonthly=false` döndürmesi bugün etkisiz.

## (e) Dokunulmayacaklar
`Domain\Charges\BillingSchedule.cs` ve dönem/kıst politikaları; `OnlinePaymentFeature`, `RequireOnlinePaymentEnabledAttribute` ve view koşulları; diğer ayarlar ve `ReservationPolicyProvider`; HasData sistem kayıtları ve `IdentitySeedService`; eski migration'lar; `SpaceSeedData` içeriği; `ClearDomainDataAsync` (:2865-2953; yalnız test DB).

## (f) Açık sorular
1. Açılış durdurma koşulu "çelişki + aylık sözleşme var" olarak kabul mü?
2. Kamu'da sanal POS modülü hiç mi yok, yoksa var ama varsayılan kapalı mı?
3. "Sözleşme ve Ekleri" belge türü Kamu başlangıç seed'ine mi girsin, DESİS aracında mı kalsın?
4. Kurumların başlangıç borç tipleri neler? ORTAK, PORTAL, TOPLANTI vb. Özel kurumun gerçek verisi mi, yalnız demo mu?
5. Mevcut DESİS test DB'sinde sektör kaydı varsa temizlenecek mi, yeniden mi aktarılacak?
