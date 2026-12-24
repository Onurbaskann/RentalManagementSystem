# R5 — Modül aç/kapa mekaniği (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> Kısaltmalar (kök `src\`): W = `KiraTakip.Web`, A = `KiraTakip.Application`.

## (a) Yetki altyapısı
- **Katalog:** `A/Authorization/PermissionCatalog.cs`. `AllModules` :354-390, `TenantAll` :392, `InternalAll` :405. Buradaki "Module" bir izin grubudur (ör. `Internal.Store`), iş modülü değildir. İş modülü kavramı ve kurum profili kodda yok.
- **Policy:** açılışta her izin için üretilir (`W/DependencyInjection/IdentityModule.cs:73-86`); `TenantUser` :88.
- **Değerlendirici:** `W/Authorization/PermissionEvaluator.cs` statik sınıftır, DI almaz (:12-22). Eylem izni modül iznini de ister (:76-79).
- **Süper admin baypası iki yerde:**
  - `W/Authorization/CurrentUserPermissionService.cs:39-43` ve `:70-74` (menü, view, tag helper).
  - `W/Authorization/AdminBypassHandler.cs:8-24` ayrı bir `IAuthorizationHandler`'dır, policy'yi doğrudan `Succeed` eder. Kayıt `IdentityModule.cs:99`.
  - Claim `PermissionClaimsTransformer.cs:37-40`.
- **İzin ağaçları:** `W/Controllers/AdminRoleController.cs:116-123` (`Tenant.` dışındakiler), `TenantRoleController.cs:128-134` (`Tenant.` olanlar), ortak `PermissionTreePickerViewModelFactory`.
- **Rol doğrulama:** `A/Services/Identity/RoleService.cs:181-188`, `:325-331`; `W/Validators/TenantRoleFormViewModelValidator.cs:22`.
- **Seed:** `RoleService.cs:358-385`, Kiracı Yöneticisi `TenantAll`'ın tamamını alır.

## (b) Modül × yüzey

| Modül | Controller / izin | Menü, view, ana sayfa | Arka plan, ayar, yardım |
|---|---|---|---|
| **Online ödeme/mağaza/banka** | `AdminStore`:14, `AdminPaymentStoreRouting`:14, `BankTransaction`:18 (filtre var); `TenantCharge`:133 StartOnline. İzinler `Store`, `PaymentRouting`, `Payment.ImportBankStatement/Match/Unmatch/RemovePaymentMatch`, `Tenant.Payment.StartOnline` | `_Sidebar`:117-119, :212-224; `Home/Index`:324-329, :450, :532, :765-768; `Payment/Details`:181-207; `HomeDashboardService`:169-170; `ReportController`:33 | Ayar `Payment.OnlinePaymentEnabled` (`SystemSettingDefinitions.cs`:34); `BankTransactionService`:33,105,155; `ChargeTypeService`:104,155; yardım `_YonetimFinans` |
| **Rezervasyon** | `Reservation`, `AdminReservationRateRule`, `TenantReservation`. İzinler `Internal.Reservation`, `ReservationRateRule`, `Tenant.Reservation` | `_Sidebar`:97, :233, :282; `_KiraciSidebar`:93; `Space/Tree`:129, :270, :783, :1053-1060; `TenantPanel`:263; `Home/Index`:702-726 (**yalnız ödeme iznine bağlı**), :744; `HomeDashboardService`:174-184, :251 | `ReservationCompletion` hosted service (`WebModule.cs`:78); `Reservation.*` ayarları (:21-27); yardım `yonetim-rezervasyon`, `kiraci-rezervasyon-profil` (`HelpSections.cs`:22,27), `tarife-hiyerarsisi` |
| **Ön tahsis** | `PreAllocation`; izin `Internal.PreAllocation`. Ayrıca `LeaseController`:813 önizleme | `_Sidebar`:76; `Space/Tree`:277; Lease formları (`_PreAllocationReminder`, `GroupForm`, `GroupRestructure`); `Home/Index`:415, :941 | `PreAllocationExpiration` hosted service (`WebModule.cs`:80) |
| **Grup sözleşme** | `LeaseController.Group.cs`:20-385. Ayrı izin kökü yok: `Lease.*Group` eylemleri | `Lease/Index`:11 ve `Space/Tree`:22 (CreateGroup izni); `Lease/Group*.cshtml`; Details/Draft ve `TenantLease/Details` içindeki grup bağlantıları | `LeaseExpiration` ortak, kapanmamalı; yardım `_YonetimSozlesme` içinde olabilir (doğrulanmadı) |
| **Kiracı portalı** | `TenantPanel`, `TenantLease`, `TenantCharge`, `TenantProfile`, `TenantReservation`, `TenantUser`, `TenantRole`; `Tenant.*` izinleri. `TenantPanel` ve `TenantProfile` yalnız `TenantUser` policy'li | `_KiraciSidebar` (`_KiraciLayout`:26); davet `Tenant.InviteInitialRepresentative`, `AdminTenantUserController` | Yardım `HelpAudience.Tenant` |
| **Sektör** | `AdminSector`; izin `Internal.Sector` | `_Sidebar`:36, :198; `Tenant/_Form`:121, `Tenant/Details`, `TenantProfile/Index` (izinsiz) | **Zorunlu alan:** `TenantFormViewModelValidator`:21-22, `TenantService`:103, :166, :272. Entity `int?` (`Tenant.cs`:13) |

İzinlerde iş modülü seviyesi yoktur: Grup sözleşme ve Online ödeme, `Lease` ve `Payment` köklerinin **içindeki eylemler**. Eşleme kök önekiyle değil izin bazında yapılmalı.

## (c) Öneri
**Mevcut filtre:** `RequireOnlinePaymentEnabledAttribute` (:12-23) 404 döner, ama action filter olduğu için yetkiden **sonra** çalışır. Kapalı modülün izni reddedilirse kullanıcı 404 yerine 403 alır. Global action filter de aynı sorunu yaşar.

**Tek kaynak tasarımı:**
1. `enum AppFeature { OnlinePayment, Reservation, PreAllocation, GroupLease, TenantPortal, Sector }`. "Module" adı katalogla çakışır.
2. Singleton `IInstitutionProfile.IsEnabled(AppFeature)`, açılışta yapılandırmadan okunur. DB tablosu ve cache gerekmez.
3. `PermissionCatalog` yanında tek eşleme, `FeatureOf(permission) -> AppFeature?`.
4. `OnlinePayment` = profil **ve** mevcut ayar. Birleşim `A/Services/Payments/OnlinePaymentFeature.cs:12-13`'te kalır.

**Okuyan noktalar:**
1. `[RequireFeature(X)]` attribute'u ve küçük bir middleware (`Program.cs:40-41` arasında, `UseAuthorization`'dan önce, endpoint metadata okur). Süper admin dahil herkese 404. Eski filtrenin yerini alır.
2. `CurrentUserPermissionService`: süper admin dalından **önce** kontrol. Sidebar, `asp-permission`, `HasPermissionAsync` kullanan view'lar kendiliğinden gizlenir.
3. `AdminBypassHandler`: aynı kontrol. Attribute unutulursa 403 güvencesi olur.
4. İki `PopulatePermissions`: ağaçtan süzme.
5. Hosted service kaydı (`WebModule.cs:78-80`).
6. İzne bağlı olmayan yerler elle: `Home/Index` blokları ve `HomeDashboardService`, sektör alanı ve doğrulaması, `HelpSections` (kayda `AppFeature?` alanı).

**Menü:** Razor'da sabit, öğe başına izin kontrolü var. En az değişiklik 2. noktadır. `hasAnyParamAccess` (`_Sidebar`:31-42) izinden türediği için kendiliğinden düzelir. Menüyü veri tanımına çevirmek gerekmez.

**Policy kaydı süzülmemeli:** kayıtsız policy adı `[Authorize(Policy=...)]` isteğinde `InvalidOperationException` verir (500; ASP.NET davranışı, denenmedi). Policy'ler tam kalsın, ret değerlendirmede yapılsın. `InternalAll`, `TenantAll` ve seed de süzülmesin; modül açılınca izin geri gelir.

## (d) Riskler
- **Süper admin:** yalnız servise kontrol koymak yetmez, `AdminBypassHandler` policy'yi yine geçirir.
- **İzin kaybı:** rol kaydı izinleri gönderilen listeyle tamamen değiştirir (`RoleService.cs:190-197`; kiracı rolleri :249, :287 → :333). Ağaçtan gizlenen izinler ilk "Kaydet"te silinir. Kapalı modüllerin mevcut izinleri korunmalı.
- **Cache:** profil açılışta sabitse ve süzme değerlendirmede yapılırsa izin cache'i etkilenmez. Değişiklik yeniden başlatma ister.
- **Geçmiş veri:** "adres 404" ile "okunabilir" çelişebilir (rezervasyon detayı, `Lease/Group/{id}`, banka eşleşmeleri). Gelir raporu ve tahakkuklar süzülmemeli.
- **Aktif kayıtlar:** kapatılınca ön tahsisler alanı bloke etmeye devam eder ve süresi dolmaz; onaylı rezervasyonlar tamamlanmaz; grup sözleşmeler uzatılamaz veya feshedilemez.
- **Online ödeme dönüşü:** `TenantCharge` `OnlinePaymentReturn` (~:163) bugün filtresiz. Yoldaki ödemeler için açık kalmalı.
- **Ayarlar:** `Reservation.*` değerleri zorunlu doğrulanıyor (`SystemSettingDefinitions.cs`:225-228). Yalnız ekranda gizlenmeli, silinmemeli; form gönderimi ayrıca kontrol edilmeli.

## (e) Açık sorular
1. Kapalı modülün geçmiş kayıtları hangi ekrandan okunacak: salt okunur detay sayfaları açık mı kalacak, yoksa yalnız raporlar ve tahakkuklar mı yeterli?
2. Açık kaydı olan bir modül kapatılabilir mi, yoksa kurulumda bir kez seçilip değişmeyecek mi?
3. Kiracı portalı kapalıyken kiracı girişi ve davet tamamen engellensin mi?
4. Sektör kapalıyken alan gizlenip zorunluluk kalkacak, değil mi?
5. Profil kaynağı yapılandırma dosyası mı olacak, kurulum başına DB kaydı mı?
6. Rezervasyon kapalıyken `Reservable` kullanımlı alanlar ve alan formundaki rezervasyon alanları ne olacak? (Alan formu taranmadı.)
