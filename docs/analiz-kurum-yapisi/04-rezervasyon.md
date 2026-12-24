# 04 — Rezervasyon

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; testler çalıştırılmadı. Sentez: [00-sentez.md](00-sentez.md).
> Kısaltmalar: RS = `src/KiraTakip.Application/Services/Reservations/ReservationService.cs`; BR = aynı klasörde `ReservationBusinessRules.cs`; D = `src/KiraTakip.Domain/Reservations`; W = `src/KiraTakip.Web`; A = `src/KiraTakip.Application`; I = `src/KiraTakip.Infrastructure`.

## 1. Harita
- RS (972 satır) tek sınıfta: liste/takvim (89-285), hesap (289-351), oluşturma (354-460), iptal (463-508, 694-721), onay/ret (510-567), güncelleme (569-692), tahakkuka aktarma (777-838), tarife CRUD (842-971). DI: A/DependencyInjection/ApplicationModule.cs:82-83.
- BR: zaman, içerik, alan, kapsam, iptal ve değişiklik kuralları. `ReservationCompletionService.cs`: otomatik tamamlama. `ReservationLocking.cs:10`: kök + alan kilidi (internal static).
- D: 8 statik policy (Lifecycle, Pricing, Schedule, Space, Number, InputRules, Attendee).
- Repo: I/Persistence/Repositories/Reservations/.
- Ayarlar: A/Settings/SystemSettingDefinitions.cs:19-28, 67-87, 220; I/Settings/ReservationPolicyProvider.cs (singleton, InfrastructureModule.cs:59).
- Web: ReservationController, TenantReservationController, AdminReservationRateRuleController (/Admin/ReservationRateOverride), HostedServices/ReservationCompletionBackgroundService.cs.

## 2. Kural envanteri (sınıflar öneri)
| Kural | Nerede | Sınıf | Gerekçe |
|---|---|---|---|
| Bitiş > başlangıç | BR:27-31 | ORTAK | |
| Min/maks süre, min/maks ileri tarih | BR:33-69; Definitions:67-78 | AYAR | |
| Değişiklik/iptal sınırı, yetkiyle istisna + gerekçe | BR:183-217; RS:86-87 | AYAR (süre) / KATEGORİ ADAYI (istisna akışı) | |
| Kiracı iptalinde istisna yok | RS:503-505 | KURUM ADAYI | Sabit false |
| Tamamlama bekleme süresi | Definitions:82-84; CompletionService.cs:64-68 | AYAR | |
| Maks katılımcı | BR:103-109 | AYAR | |
| Tek sahip, tekil e-posta, talep eden sahiptir | BR:110-137; RS:359-366 | ORTAK | |
| Başlık 200, açıklama 500, not 2000 | BR:83-102 | ORTAK | |
| İptal/ret nedeni zorunlu, 450 | RS:466-470, 546-549 | ORTAK | |
| Durum geçişleri | D/ReservationLifecycle.cs:5-15 | ORTAK; ara onay gerekirse KATEGORİ ADAYI | |
| Yalnız Confirmed çakışır, aynı SpaceId, tampon yok | Lifecycle.cs:30-31; ReservationRepository.cs:372-384 | KURUM ADAYI | Onay bekleyen bloklamıyor |
| Aktif ve Reservable alan | D/ReservationSpacePolicy.cs:8 | ORTAK | |
| Kiracı zorunlu, aktif, kapsamda | RS:387-392, 612-619 | KATEGORİ ADAYI | Kamuda iç birim/kişi talebi olabilir |
| CreateAndApprove | RS:394-405, 436-447; ReservationController.cs:181 | KURUM ADAYI | Onay akışı |
| Ücret: ücretsiz dakika düşülür, periyot yukarı yuvarlanır, × birim ücret | D/ReservationPricingPolicy.cs:17-27 | KURUM ADAYI (ana hook) | Günlük/yarım gün/mesai dışı/muafiyet yok |
| KDV hesabı | Pricing.cs:23; VatPolicy | ORTAK | |
| Tarife: alan → en yakın ata; alan başına tek kural | RS:309-318, 918-922; RateOverrideRepository.cs:48-60 | ORTAK / KATEGORİ ADAYI (kiracı tipine göre ücret yok) | |
| Güncellemede ücret güncel tarifeden yeniden hesaplanır | RS:650-681 | KURUM ADAYI | Fiyat sabitleme politikası |
| Tarife sınırları, borç tipi ReservationSpecific | D/ReservationInputRules.cs:7-14; RS:867-928 | ORTAK | |
| Numara RZV-000001, ilk boş sıra | D/ReservationNumberPolicy.cs:5-20; RS:746-758 | KURUM ADAYI | Tüm numaralar belleğe çekiliyor |
| Tahakkuk: elle, yalnız Confirmed, ücret > 0, tek kez | RS:780-797 | KATEGORİ ADAYI | |
| Tahakkuk: vade = bitiş günü, dönem = rezervasyon aralığı, tek kalem, Fixed | RS:799-832 | KURUM ADAYI | |
| Onaylı ödeme varsa iptal yok, aksi halde tahakkuk iptal | RS:700-712 | ORTAK; cezalı iptal KURUM ADAYI | |
| Kilit, RowVersion, kapsam, kiracı sahipliği | RS:40-53, 723-730, 760-773; BR:164-168, 220-224 | ORTAK (override edilmemeli) | |
| Haftalık, pazartesi başlayan takvim | RS:279-285 | ORTAK / KURUM ADAYI | |

## 3. Gömülü kurum/kategori izleri
- Ege/teknopark/kurum dalı yok.
- Salon varsayımları: tahakkuk açıklaması "Toplantı salonu:" (RS:799); "Salon rezervasyonu" (W/Views/TenantPanel/Index.cshtml:268); yardım "Konferans salonları..." (W/Views/Help/Sections/_YonetimRezervasyon.cshtml:5, 28).
- Kiracı formu varsayılanı yarın 09:00-10:00 (TenantReservationController.cs:39-40). "RZV-" öneki.
- Kamuda rezervasyon kullanımı: kanıt yok. `docs/plan-desis-genisletme.md:198` yalnız kilit performansı notu; :495 rezervasyon ayarlarının migration ile her DB'ye geldiğini söylüyor.

## 4. Base servis, hook ve modül aç/kapa
Öneri: ReservationService önce üçe bölünsün (Query/Calendar, Command, RateRule), sonra yalnız Command ve hesap tarafı türetilebilir yapılsın. `ReservationCommandServiceBase` hook adayları: `CalculatePriceAsync` (RS:332), `ResolveRateRuleAsync` (RS:310), `ResolveInitialStatus` (RS:436), `ValidateRequesterAsync` (RS:387), `ValidateAdditionalRulesAsync`, `HasConflictAsync` (RS:398, 529, 640), `EnsureCancellationAllowed` / `OnCancellingAsync` (RS:700-712), `BuildCharge`, `GetDueDate`, `BuildChargeDescription` (RS:799-832), `FormatReservationNo` (RS:751).
BR metotları interface arkasında; protected virtual yapılabilir. Statik D policy'leri override edilemez. Kilit, kapsam ve RowVersion base'de sabit kalmalı.

Modül kapatma noktaları (hepsi gerekli):
- Yetki: PermissionCatalog.cs:212-239, 323-324, 363, 376, 387, 397.
- Controller: ReservationController, TenantReservationController (15-18), AdminReservationRateRuleController (13-14); URL ve JSON uçları (Availability, Calculate) da kapanmalı. Tek feature filter/convention yeterli.
- Arka plan: WebModule.cs:78; Enabled bayrağı var (BackgroundService.cs:18-22; InfrastructureModule.cs:68).
- Ayarlar: SystemSettingInitializationExtensions.cs:13; eksik ayar exception (Definitions.cs:227-228); SystemSettingService.cs:115, 150; ayar ekranındaki "Rezervasyon" grubu.
- Menü: W/Views/Shared/_Sidebar.cshtml:41, 97-104, 233-237, 259-285; _KiraciSidebar.cshtml:93-99; TenantPanel/Index.cshtml:263-268.
- Alan: SpaceUsage.Reservable (Views/Space/_SpaceFields.cshtml:11; AdminSpaceType/_Form.cshtml:36), Tree.cshtml:27, 62, 1089-1097, SpaceViewModels.cs:231; SpaceService.cs:291, 356; SpaceChangePolicy.cs:128-133.
- Borç tipi: ReservationSpecific (ChargeTypeService.cs:90, 148).
- Tahakkuk/rapor: ChargeSourceType.Reservation (Charge/Index.cshtml:189-195; TenantCharge/Index.cshtml:157-163; ChargeRepository.cs:138, 269; HomeDashboardService.cs:176, 251; RevenueShareReportQueries.cs:127). Geçmiş kayıt varsa okuma açık kalmalı.
- Yardım: HelpSections.cs:51, 55, 58. Seed: SeedDataService.cs:451, 2135-2274, 2775.

Tahakkuk sınırı: tahakkuku rezervasyon servisi kendisi kuruyor (RS:816-835), numara da orada (RS:732-744). Kurum bazlı tahakkuk için ortak charge factory düşünülmeli. ChargeGenerationService yalnız Lease kaynağıyla çalışıyor (:78).

## 5. Ön yüz değişim noktaları
- Views/Reservation: Create (form 23-178, hesap JS 185+), Edit (ayrı kopya JS 173+, istisna alanı 139), Details (eylemler 6-10, 33-53), Index (Ücretsiz kolonu 77, 112), Calendar.
- Views/TenantReservation: Create, Details, Index, Calendar. Kiracıda ücret ön izlemesi yok.
- AdminReservationRateRule: ücret modeli değişirse form, ViewModel, validator ve entity birlikte değişir.
- Takvim sunucu tarafında Razor; JS satır içi Alpine.
- Öneri: tam view kopyası yerine partial/ViewComponent yuvaları ve feature bayrakları; önce Create/Edit'teki yinelenen fiyat paneli tek partial'a alınmalı.

## 6. Riskler (ilk üçü mevcut davranış, koddan okundu)
1. **Gelir kaçağı:** tahakkuka yalnız Confirmed aktarılıyor (Lifecycle.cs:36-37), otomatik tamamlama bitiş + 15 dk sonra Completed yapıyor; aktarılmadan tamamlanan ücretli rezervasyon bir daha aktarılamaz.
2. UpdateAsync (RS:569-692) mevcut tahakkuku kontrol etmiyor; aktarılmış rezervasyon değişebilir, tahakkuk eski kalır.
3. TransferToChargeAsync alan kilidi almıyor; iptal yalnız Approved ödemeyi kontrol ediyor (RS:701-706).
4. Kilit sırası (ReservationLocking.cs:10-23) hook'larla bozulursa deadlock/çifte rezervasyon. Hook'lar kilit sonrası çağrılmalı, kendileri kilit almamalı.
5. Tek sınıfta 12 bağımlılık; türetme her kurum sınıfında kurucuyu tekrarlatır. ITransactionalService işareti test edilmeli.
6. Kurum kararı `if (kurum)` olarak view/repository'ye yayılabilir.

## 7. Açık sorular
1. Kamu rezervasyon kullanacak mı? Talep eden kim (kiracı, birim, dış kişi)?
2. Kamuda onay zinciri veya ön ödeme gerekiyor mu?
3. Ücret modeli farklı mı (günlük, mesai dışı, muafiyet, kiracı tipine göre)?
4. Completed rezervasyonun tahakkuka aktarılamaması bilinçli mi? Aktarım otomatik mi olmalı?
5. Tahakkuk oluşmuş rezervasyon güncellenebilmeli mi?
6. Her kurum ayrı DB/kurulum mu?
7. "Kategori" ara base sınıf mı olacak? Rezervasyonda kategori farkı kanıtı yok; fark çıkmadan ara katman açmamak daha güvenli.
