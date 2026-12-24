# 08 — Sistem ayarları, raporlar, ana sayfa, belgeler, arka plan işleri

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma. Sentez: [00-sentez.md](00-sentez.md).
> Kök `src\`. Kısaltmalar: App=KiraTakip.Application, Inf=KiraTakip.Infrastructure, Web=KiraTakip.Web, Dom=KiraTakip.Domain.

## 1. Harita
- **Ayar tanımı ve yazma:** `App/Settings/SystemSettingDefinitions.cs:65-121`, `App/Services/Settings/SystemSettingService.cs`, `Web/Controllers/AdminSystemSettingController.cs`.
- **Ayar okuma:** iki singleton provider (`Inf/DependencyInjection/InfrastructureModule.cs:59-60`, `Inf/Settings/OperationalPolicyProvider.cs:25-43`, `ReservationPolicyProvider.cs`), saat `Inf/Settings/BusinessClock.cs:14-32`.
- **Rapor:** tek rapor, aylık tahsilat (`App/Services/Reporting/ReportService.cs:19`). Excel/PDF paketi ve dışa aktarım yok.
- **Ana sayfa:** `App/Services/Home/HomeDashboardService.cs`, `Web/Views/Home/Index.cshtml`.
- **Belge:** `App/Services/Documents/*`, `Dom/Documents/*`, `Web/Authorization/DocumentAccessPolicy.cs`.
- **Arka plan:** 3 servis (`Web/DependencyInjection/WebModule.cs:78-80`).
- **E-posta:** 3 şablon (`Web/Views/Shared/EmailTemplates/`), `Inf/Notifications/SmtpMailService.cs`.

## 2. Ayar envanteri
"Kategori/Kurum" önerisi: değer profilden gelir, kurum profili kategori varsayılanını ezebilir.

| Anahtar | Tür / Varsayılan | Kullanan | Öneri | Gerekçe |
|---|---|---|---|---|
| Lease.AnchoredMonthlyPeriods | bool / false (`Definitions:106-108`) | `ChargeGenerationService:197`, `LeaseApplicationRules:159,419`, `LeaseGroupService:409`, `LeaseService:62,67,541,814`, `LeaseTufeIncreaseService:60-64,218`, `LeaseRateFreezeService:399`, `StatisticsService:111` | **KATEGORİ** (kurum ezebilir) | Tahakkuk kuralı; DESİS aracı zorla true yapıyor (`tools/KiraTakip.ExcelAktarim/DesisToolSetup.cs:57-77`). Kullanıcı tercihi değil |
| Payment.OnlinePaymentEnabled | bool / true (`:94-96`) | `OnlinePaymentFeature:12-16`; Store, Routing, Bank, OnlinePayment servisleri; `PaymentService:301,334`; `LeaseRateFreezeService:262`; `RequireOnlinePaymentEnabledAttribute:14`; Home, Report, Sidebar, Payment view'ları | **KATEGORİ** (kurum ezebilir) | Modül varlığı; DESİS aracı false yapıyor. Özel kurum POS'u geçici kapatmak isterse iki katman: profil "modül var" + ayar "açık" |
| General.BusinessTimeZoneId | text / `BusinessTimeZone.DefaultIanaId` (`:118-120`) | `BusinessClock:21` | **Dağıtım sabiti** (ayardan çıkar veya kilitle) | Çalışırken değişirse iş saatiyle yazılmış eski kayıtların anlamı kayar |
| Lease.ExpiringSoonStatusDays | int / 30 | `LeaseService:848,861`, `LeaseController:100`, `StatisticsService:192` | KULLANICI | Görünüm eşiği |
| Dashboard.ExpiringLeaseLookaheadDays | int / 60 | `HomeDashboardService:137` | KULLANICI | |
| Payment.ReminderDaysBefore / CooldownDays | int / 5, 7 | `ChargeReminderService:39,61-62` | KULLANICI | |
| Invitation.ValidityDays / ResendCooldownMinutes | int / 7, 60 | `InvitationService:276,327` | KULLANICI | |
| BankMatching.AmountTolerancePercent / DateToleranceDays | int / 2, 15 | `BankTransactionService:219-220` | KULLANICI | Yalnız online ödeme/banka modülü açıkken anlamlı |
| Reservation.* (7 ayar) | int / 15, 1440, 0, 365, 120, 15, 100 (`:67-87`) | `ReservationBusinessRules:39-210`, `ReservationCompletionService:67` | KULLANICI | Kurum profili yalnız ilk varsayılanı verebilir; modülün varlığı ayrı bayrak |

**Kilit ne demek:**
- Yalnız AnchoredMonthly kilitli. Silinmemiş herhangi bir aylık sözleşme varsa (taslak ve bitmiş dahil) değiştirilemez (`LeaseRepository.cs:915-917`, `SystemSettingService:68-76,130-136`).
- Sebep: dönem hesabı kayıtta saklanmıyor, her okumada güncel ayardan üretiliyor (`ChargeGenerationService:197`). Ayar değişirse mevcut sözleşmelerin takvimi değişir.
- Yani fiilen **"veriyle birlikte donan kimlik"**; kurum profiline taşınmaya en güçlü aday.
- OnlinePaymentEnabled'da kilit yok; açılırken yalnız uyarı (`SystemSettingService:139-146`), kapatılınca banka/mağaza verisi erişilemez (404).

## 3. Kural envanteri
**ORTAK:** doluluk, boş alan, sözleşme dağılımı (`HomeDashboardService:67-147`); aylık tahsilat raporu iskeleti, yıl 2000-2100 (`Dom/Reporting/ReportInputRules.cs:5-8`), kapsam `ReportService:27-29`; `RevenueSharePolicy`; belge boyut/uzantı/kiracı türü denetimi (`DocumentService:216-237`), tür sınırı 1-100 MB (`Dom/Documents/DocumentTypeInputRules.cs:12-13`), sistem türü koruması; davet ve şifre sıfırlama.

**AYAR:** hatırlatma süreleri, dashboard eşikleri, rezervasyon süreleri. Belge türleri DB'de ve ekrandan yönetiliyor (`DocumentTypeService:25-52`).

**KATEGORİ ADAYI:**
- Dashboard TÜFE bekleyen sayacı (`HomeDashboardService:64`, `Index.cshtml:277-280`).
- Dashboard blokları: Mağaza (`Index.cshtml:324,450-454,765`), rezervasyon ve manuel borç (`:704-730`), aktarılmamış rezervasyon (`HomeDashboardService:179-183`), banka eşleşmeyen (`:170`), "Onay bekleyen ödeme" (`:168`).
- Rapor mağaza filtresi (`ReportController:33`, `Report/Index.cshtml:9,46`).
- Gelir tanımı: `ProjectedAnnualRevenue = aylık*12 + 3 aylık*4 + yıllık` (`HomeDashboardService:43-63`), tahsilat oranı "son 30 gün vade" (`:257-268`). Kamu muhasebesi farklı isteyebilir.

**KURUM ADAYI:**
- Belge türü seti: tek sistem türü `ODEME_DEKONT` (`Inf/Persistence/Seeding/SystemSeedData.cs:50-66`, HasData `DocumentTypeConfiguration.cs:28`). KVKK, kimlik, imzalı sözleşme, teminat vb. yalnız geliştirme seed'inde (`SeedDataService.cs:602-699`). Kurum bazlı kalıcı başlangıç seti yok.
- Marka "UniMulkTakip", e-posta konuları, yardım metinleri "teknopark".

**Arka plan işleri (ORTAK):**
- Sözleşme sona erdirme (60 dk/100), ön tahsis dolumu (5 dk/100), rezervasyon tamamlama (5 dk/50); aç/kapa ve aralık appsettings sınıflarından.
- Gecikme durumu güncellemesi arka planda değil, GET sırasında (`HomeDashboardService:154`, `ChargeController:20`, `LeaseController:115`; `ChargeService:106`). Gecikme faizi gelirse sorun olur.
- Borç hatırlatma elle tetikleniyor (`ChargeReminderController:20`).
- Saklama/retention kuralı yok.

## 4. Kurum parametresi ve açılış
**Mevcut sıra** (`Web/Program.cs`): DI modülleri (10-19) → `AddTransactionalProxies` (en son olmak zorunda) → `Build` → pipeline → `SeedAsync` → `InitializeSystemSettingsAsync` → `Run`.

**Öneri:**
1. Parametre konfigürasyondan (`Institution:Code`; ortam değişkeni `Institution__Code`), `Program.cs`'te modül kayıtlarından önce. DB'den okunamaz çünkü DI kaydı `Build`'den önce.
2. `IInstitutionProfile { Code; Category; AnchoredMonthlyPeriods; HasOnlinePayment; ...; Branding }` singleton. `services.AddInstitutionModule(configuration)` uygulama modülünden sonra, proxy'den önce.
3. Eksik/bilinmeyen kod açılışı durdurur (varsayılan kurum yok).
4. DB damgası: DB'ye kurum kodu yazılır, `SeedAsync` başında `BranchDatabaseGuard` yanında karşılaştırılır.
5. Profile taşınan anahtarlar `Definitions`'tan ve ayar ekranından çıkarılır (veya `IsEditable=false`). `OperationalPolicyProvider` değeri profilden doldurursa ~30 tüketim noktası değişmez: en küçük geçiş.
6. `EnsureMissingAsync` yalnız Development'ta; canlıda satırlar migration'dan geliyor.
7. `DesisToolSetup` ayarları servisle yazıyor; taşıma yapılırsa araç da kurum profilini almalı.

## 5. Base servis ve hook önerileri
Yalnız davranış farkı kanıtlandıkça; bugün çoğu fark bayrak düzeyinde.
- **Dashboard:** `GetDashboardAsync` tek 325 satırlık metot (`:33-347`); bloklara bölünür: `BuildOccupancy/BuildLeaseSummary/BuildCollectionMetrics/BuildOnlinePaymentMetrics/BuildReservationMetrics`, `CalculateProjectedAnnualRevenue`.
- **Rapor:** ayrı `IReportDefinition` listesi (Id, başlık, izin, partial); kamu raporları ayrı sınıf.
- **Belge:** `IDocumentTypeCatalog.SystemTypes` (profil başına), açılışta idempotent ekleme, `IsSystem=true`. `HasData`'ya kurum bazlı tür konamaz. Zorunluluk farkı için `virtual ValidateRequiredDocuments`.
- **Bildirim:** `IMailBranding` (ad, konu, imza) ve şablon çözümleyici: `EmailTemplates/{Kurum}/{Ad}` yoksa ortak şablon.
- **Ayar:** `IInstitutionSettingDefaults.Override(definitions)` kurum başına varsayılan ve gizli anahtar listesi.
- Her yeni rapor veya write endpoint'e ayrı izin.

## 6. Ön yüz değişim noktaları
- Marka "UniMulkTakip": `_Layout.cshtml:6`, `_Sidebar.cshtml:47-54`, `_KiraciSidebar.cshtml:51-58`, `Views/Account/*`, `Error.cshtml:12`, 3 e-posta şablonu, `_BrandHead.cshtml`, `wwwroot/images`, `favicon.ico`.
- `Views/_ViewImports.cshtml:47` `OperationalPolicy` enjekte ediyor; aynı yere `IInstitutionProfile`.
- Dönem metni: `Lease/_LeaseForm.cshtml:121`, `GroupForm.cshtml:101`.
- Yardım: `Web/Help/HelpSections.cs:11-28` statik liste.
- Menü: `_Sidebar.cshtml`. Razor'da `if (kurum == "X")` yazılmamalı.
- Yetki: Rapor `Payment.Module` altında (`ReportController:14`); ayar `Parameter.Module/Edit`; `HomeController:31`.

## 7. Riskler ve açık sorular
Riskler:
- Kurum/DB eşleşmesi doğrulanmazsa sessiz yanlış dönem hesabı.
- Ayarı profile taşırken DB değeri profille çelişirse hangisi kazanacak? Açılışta çelişkiyi hata saymak güvenli.
- Tek migration zinciri tüm kurumlara uygulanır; kurum verisi `HasData`'ya girmemeli.
- Her profil için DI çözümleme testi gerekir.
- Base'deki `protected virtual` hook'ların proxy ve `ITransactionalService` ile davranışı doğrulanmalı.

Açık sorular:
1. Her kurum ayrı dağıtım ve ayrı DB mi?
2. AnchoredMonthly tüm kamu kurumları için mi sabit? Teknopark her zaman false mu?
3. Kamuda online ödeme/banka eşleştirme ve rezervasyon modülleri hiç olmayacak mı, sonradan açılabilir mi?
4. Marka adı kuruma göre değişecek mi?
5. Belge türlerini kurum kullanıcısı mı yönetecek, zorunlu set kodla mı gelecek?
6. Kamu için ek rapor, Excel/PDF çıktısı veya resmi yazı formatı isteniyor mu?

İncelenmeyen: migration içerikleri, appsettings, `TenantPanel` ana sayfası, `DocumentController`/`AdminDocumentTypeController` gövdeleri, yardım partial'larının tam metni.
