# Uygulama planı: ödeme ek süresi (P1) ve başlangıç gününe bağlı aylık dönem (P2)

> Durum: **plan, onay bekliyor** (2026-12-22). Kararlar: `docs/plan-aylik-baslangic-gunu.md` Bölüm 5.1.
> Satır numaraları `92b8d62` tabanına göredir. Kaynak: 3 okuma ajanının envanteri; kritik satırlar ana oturumda yeniden okundu (✔ işaretli).
> Sıra: **P1 → P2 → P3 (DESİS 101)**. Her paket ayrı commit ve ayrı migration olarak ilerler. Paketler bitince Opus denetiminden geçer.

## 0. Ortak kurallar

- **Veritabanı:** Geliştirme ve testler yalnız `DBTeknoPark_Test` üzerinde çalışır. DESİS işleri `DBMulkYonetim_Test` üzerinde yapılır; bağlantı yalnız ortam değişkeniyle verilir.
- **Canlı:** Canlı için SQL `dotnet ef migrations script <önceki> <yeni>` ile üretilir. Onur kendisi çalıştırır.
- **Yetki:** Yeni yazma endpoint'i açılmaz. Vade güncelleme ekranı mevcut endpoint'i ve iznini kullanmaya devam eder; yalnız içeriği değişir.
- **Testler:** Yalnız ilgili testler çalıştırılır (`-c Release`). Testler kendi oluşturdukları kayıtları siler.
- **Dosya düzenleme:** Türkçe içerikli dosyalar yalnız Edit/Write ile değiştirilir.

## P1 — Vade kuralı yerine "ödeme ek süresi"

**Hedef:** Vade = **borcun başladığı gün** + N gün; N 0 ile 30 arası, varsayılan 0. Bu kural bütün dönem türlerinde (1, 3 ve 12 ay) aynı şekilde uygulanır. "Her ayın X'i" ve "dönemin X. günü" kuralları kalkar.

> **Borcun başladığı gün = `max(PeriodStart, lease.StartDate)`.** Takvim aylıkta ilk borcun `PeriodStart` değeri ayın 1'idir (`ChargePeriodPolicy.cs:9`). Örneğin 18.10'da başlayan sözleşmenin ilk borcu 01.10 dönem başıyla kaydedilir. Yalnız dönem başı alınsaydı vade yine sözleşme başlangıcından önceye düşerdi. Onur'un kuralına göre ("vade, borcun başladığı tarih") taban, sözleşme başlangıcıyla dönem başından hangisi geç ise odur. Sonraki dönemlerde bu değer zaten dönem başıdır.

> **Plan varsayımı (onayda teyit edilecek):** Bugün 3 aylık ve yıllık sözleşmelerde vade dönem başına kilitli (`LeaseInputRules.cs:51-53`). Kararda ek süre "tüm dönem türleri" için verildiğinden bu kilit kalkar; 3/12 aylık sözleşmede de 0–30 gün ek süre girilebilir.

### P1.1 Veri modeli ve migration

| Yer | Değişiklik |
|---|---|
| `Domain/Models/Enums/Enums.cs:139` | `DueDateRuleType` silinir. |
| `Domain/Models/Entities/Lease.cs:29,32` | `DueDateRuleType` ve `DueDay` yerine `[Column("OdemeEkSuresiGun")] int PaymentGraceDays` (varsayılan 0) gelir. |
| `Infrastructure/.../LeaseConfiguration.cs:33` | `CK_Sozlesmeler_VadeGunu` (1–31) yerine `CK_Sozlesmeler_OdemeEkSuresiGun` gelir: `BETWEEN 0 AND 30`. |
| Yeni migration `ReplaceDueDateRuleWithPaymentGrace` | Aşağıdaki sıra izlenir. |

Migration adımları:
1. `OdemeEkSuresiGun` kolonu eklenir: `int NOT NULL DEFAULT 0`.
2. Mevcut veri dönüştürülür: `UPDATE Sozlesmeler SET OdemeEkSuresiGun = CASE WHEN VadeGunu - 1 > 30 THEN 30 WHEN VadeGunu < 1 THEN 0 ELSE VadeGunu - 1 END`. Kural tipine bakılmaz: "her ayın X'i" de "dönemin X. günü" de N = X−1 olur. Silinmiş kayıtlar dahil tüm satırlar dönüştürülür.
3. Check constraint eklenir. Eski check constraint, `VadeKuraliTipi` ve `VadeGunu` kolonları düşürülür.
4. `Down`: eski kolonlar geri eklenir (`VadeKuraliTipi = 2`, `VadeGunu = OdemeEkSuresiGun + 1`).

Kabul ölçütleri:
- `Tahakkuklar.VadeTarihi` değerlerine dokunulmaz (karar 2A).
- Takvim aylık bir sözleşmede "her ayın 5'i" 4 gün ek süreye dönüşür. Tam aylarda vade yine ayın 5'i olur. Kısmi ilk ayda vade sözleşme başlangıcı + 4 gün olur; artık başlangıçtan önceye düşmez.
- **X = 29–31 istisnası:** Bugün "her ayın 31'i" kısa aylarda ayın son gününe kısılıyor. N = 30 ile vade Şubat'ta 03.03'e, 30 günlük aylarda ertesi ayın 1'ine düşer.
  - P1'in ilk adımında `DBTeknoPark_Test` (canlının kopyası) üzerinde `VadeGunu > 28` olan sözleşmeler sayılır.
  - Kayıt varsa migration yazılmadan önce Onur'a sorulur. Kayıt yoksa bu madde kapanır.

### P1.2 Domain

- **`Domain/Charges/ChargeDueDatePolicy.cs`** ✔: `Calculate(DateTime periodStart, DateTime leaseStart, int graceDays) => (periodStart > leaseStart ? periodStart : leaseStart).AddDays(graceDays)`.
- **`Domain/Leases/LeaseInputRules.cs`**:
  - Silinir: `IsValidDueDateRuleType` (:45), `IsDueDateRuleAllowedForPeriod` (:51-53), `IsValidDueDay` (:58).
  - Eklenir: `IsValidPaymentGraceDays(int) => 0..30`.
- **`Domain/Leases/LeaseSchedulePolicy.cs:10`**: `IsValidDueDay` silinir; kullanan yer kalırsa yenisine bağlanır.

### P1.3 Application

**ChargeGenerationService.cs:**
- :131-134, :368-369 ve :610-613 çağrıları `Calculate(periodStart, lease.StartDate, lease.PaymentGraceDays)` olur.
- `RecalculatePendingDueDatesAsync` (:590-623) kalır ve yalnız ek süre güncellenince çağrılır. Bugünkü davranış korunur: kullanıcı aktif sözleşmede ek süreyi değiştirirse açık borçların vadesi yeni kurala göre yeniden hesaplanır. Ödenmiş borçlar değişmez. Karar 2A, migration dönüşümünde oluşmuş vadelere dokunulmamasıdır; kullanıcının bilinçli güncellemesi bu kararın kapsamında değildir. **Onay sırasında teyit edilecek.**

**Diğer servisler ve kurallar:**
- `LeaseApplicationRules.cs`:
  - :64-67 gün doğrulaması 0–30 kuralıyla değişir.
  - :183-186 `BillingPeriodDueRuleLocked` kontrolü silinir.
  - :555 revizyon aktarımı yeni alanı taşır.
- `LeaseInputGuards.cs:72-77` silinir. `LeaseErrorCodes.cs:34,46,56`: kodlar silinir ya da yeni `InvalidPaymentGraceDays` koduna taşınır.
- `LeaseService.cs`:
  - :615-665 `UpdateDueDate`: girdi `PaymentGraceDays` olur ve :641-643'teki dönem kilidi kalkar (yukarıdaki plan varsayımı).
  - :658 log metni: "Ödeme ek süresi güncellendi: N → M gün".
  - :245-280, :355-356, :398-399 ve :914-984 atamaları güncellenir.
- `LeaseGroupService.cs`: :52-53, :90-91, :118-119, :163-164, :177-178, :489-501, :631-637 ve :711-735. `LeaseGroupRepository.cs:141-142` (grup vadesi ilk sözleşmeden okunur).
- `ILeaseApplicationRules.cs:11-13`: `LeaseBillingTerms` kaydındaki `DueDateRuleType` / `DueDay` alanları `PaymentGraceDays` olur.

**DTO'lar** (`DueDateRuleType` + `DueDay` çifti tek `PaymentGraceDays` alanına iner):
- `LeaseDetailDto.cs:28-29`
- `Lease/LeaseGroupDtos.cs:25-26, 38-39, 96-97, 133-134`
- `Lease/LeaseReviewDtos.cs:34-35, 72-73, 93-94, 112-113`
- `Lease/LeaseQueryDtos.cs:122-123`: `UpdateLeaseDueDateInput(int LeaseId, int PaymentGraceDays)`; adı aynı kalır.

**Repository projeksiyonları:** `LeaseRepository.cs:206-207, 824-825` ve `LeaseGroupRepository.cs:90-91`.

### P1.4 Web

**ViewModel ve validator:**
- ViewModel'ler: `CreateLeaseViewModel.cs:20-21`, `LeaseActionViewModels.cs:7-8`, `LeaseGroupViewModels.cs:40-41, 131-132, 157-158` ve `LeaseReviewViewModels.cs:14-15, 57-58, 96-97`.
- Validator'lar: `LeaseInputValidationRules.cs:48-78`, tek kural (0–30). Çağıranlar: `CreateLeaseViewModelValidator.cs:22-26`, `LeaseGroupViewModelValidators.cs:23-25, 150-152`, `LeaseReviewViewModelValidators.cs:18-22` ve `UpdateLeaseDueDateViewModelValidator.cs:12-13`.

**Controller:** `LeaseController.cs:206-207, 258-259, 318-319, 344-345, 535-536` ve `LeaseController.Group.cs:68-69, 148-149, 184-185, 342-343, 378-379`. Burada yalnız eşleme değişir.

**View'lar:**
- `_LeaseForm.cshtml:138-154`: kural seçimi kalkar. Yerine "Ödeme ek süresi (gün)" sayı kutusu gelir (0–30, varsayılan 0). Altındaki açıklama: "Borç dönem başında oluşur. Ek süre verirseniz kiracı bu süre boyunca gecikmeye düşmeden ödeyebilir." 3/12 kilit ikonu ve metni kalkar.
- `_LeaseFormScripts.cshtml`: :30 ve :41 adım doğrulaması, :59-60 özet ("Vade: dönem başı" / "Vade: dönem başı + N gün"), :67-68 ve :112-120 (3/12 kilidi kalkar).
- `GroupForm.cshtml:102-112`, `GroupRestructure.cshtml:94-104` ve `_LeaseGroupFormScripts.cshtml:39,48,55-56,61-62`: form ile aynı değişiklik.
- `Details.cshtml`: :96-97 Alpine state, :302-316 gösterim ("Ödeme ek süresi: yok" / "N gün"), :1275-1299 modal ("Ödeme Ek Süresini Güncelle"). Düzenleme düğmesi bütün dönem türlerinde görünür.
- `Lease/Group.cshtml:71` ve `TenantLease/Details.cshtml:222-230`: aynı gösterim.
- `Help/Sections/_YonetimSozlesme.cshtml:107`: metin güncellenir.
- Bugünkü "Dönem başı + DueDay" / "+ (DueDay−1)" tutarsızlığı tek alanla kendiliğinden kalkar.

### P1.5 Seed ve araçlar

- `SeedDataService.cs:836-1159`: 12 çağrı yeni alana geçer (her ayın 1/5/10/15'i → 0/4/9/14; :938'deki offset 5 → 4). Yardımcı :2807-2808 ve :2825-2826.
- `tools/.../Desis/DesisLeasePlanner.cs:191-192`, `DesisPlanModels.cs:220-221` ve `DesisImporter.cs:717-718`: `PaymentGraceDays = 0`.
- Teknopark Excel aracında vade alanı geçmiyor (grep). Derleme hatası çıkarsa orası da güncellenir.

### P1.6 Testler

- `Unit/Charges/ChargeDueDatePolicyTests` yeniden yazılır: N=0 → dönem başı; N=5 → +5 gün; 21.10 + 15 → 05.11; ay geçişi.
- `Unit/Leases/LeaseInputRulesTests`, `LeaseInputRulesWebTests`, `LeaseValidatorParityTests` ve `LeaseBillingTermsWebTests`: 0–30 sınırı (−1, 0, 30, 31). 3/12 aylıkta ek süre artık kabul edilir.
- Envanterdeki yaklaşık 39 test dosyasında (~160 geçiş) `DueDateRuleType` / `DueDay` kullanımları mekanik olarak `PaymentGraceDays` alanına çevrilir. N = eski X−1.
- Yeni entegrasyon testleri:
  - Aktif sözleşmede ek süre 0'dan 5'e çıkınca açık borçların vadesi +5 gün kayar, ödenmiş borçlar değişmez.
  - 3/12 aylık sözleşmede ek süre güncellenebilir.
  - 18.10 başlangıçlı takvim aylık sözleşmede ilk borcun vadesi 18.10 + N olur, 01.10 olmaz.
- Çalıştırılacak testler (denetimde 43 dosya, 156 geçiş sayıldı):
  - Unit: `Unit.Charges`, `Unit.Leases`, `Unit.Tenants`, `Unit.ExcelAktarim`.
  - Integration: `Integration.Leases`, `Integration.Charges`, `Integration.Concurrency`, `Integration.PreAllocations`, `Integration.Reporting`, `Integration.Security`, `Integration.SecurityLifecycle`.
  - `Architecture`.

### P1.7 Yayın sırası

Migration eski kolonları düşürür. Bu yüzden canlı SQL ve yeni sürümün yayını **aynı bakım penceresinde** yapılır: önce uygulama durdurulur, SQL çalıştırılır, ardından yeni sürüm açılır. Aksi halde eski uygulama kolon bulamaz ve hata verir.

### P1.8 Canlı SQL

`dotnet ef migrations script 20261217144008_MergeTenantCreateEditPermissionsToSave ReplaceDueDateRuleWithPaymentGrace` ile SQL üretilir. SQL scratchpad'e yazılır, Onur çalıştırır. Test DB'leri (`DBTeknoPark_Test`, `DBMulkYonetim_Test`) `dotnet ef database update` ile güncellenir.

## P2 — Başlangıç gününe bağlı aylık dönem (sistem ayarı)

**Hedef:**
- Ayar açıkken bütün aylık sözleşmeler 3/12 yolunu 1 ay ile kullanır: dönemler `BillingPeriodPolicy` üzerinden çapaya bağlı hesaplanır, kısmi dönem ÷ dönemin gün sayısı ile oranlanır, uzatma dönem sonuna bağlanır, TÜFE dönem başından itibaren uygulanır.
- Ayar kapalıyken davranış birebir bugünkü gibi kalır.

### P2.1 Kavram: `BillingSchedule`

- **Domain'e yeni tip** `Domain/Charges/BillingSchedule.cs`: `readonly record struct BillingSchedule(int Months, bool AnchoredMonthly)` ve `IsCalendarMonthly => Months <= 1 && !AnchoredMonthly`. Fabrika: `From(BillingPeriod period, bool anchoredMonthlySetting)`; çapa bayrağı yalnız Monthly için true olabilir.
- **Kural:** Domain'deki her `periodMonths <= 1` → `schedule.IsCalendarMonthly`, her `periodMonths > 1` → `!schedule.IsCalendarMonthly` olur. `BillingPeriodPolicy` çağrılarına `schedule.Months` geçer. `BillingPeriodPolicy`'nin kendisi değişmez; 1 ay ile çalıştığı ajan raporunda kodla doğrulandı (`AddMonths(index*months)`, çapadan türetme). P2 testleriyle ayrıca kanıtlanır.
- **Application tarafı:** Yeni servis ya da arayüz açılmaz; böylece `ServiceInputArchitectureTests` etkilenmez. Bayrağı kullanan servisler `IOperationalPolicyProvider` (singleton; `OnlinePaymentFeature.cs:12-16` örneği) alır ve `BillingSchedule.From(lease.BillingPeriod, policyProvider.Current.AnchoredMonthlyPeriods)` çağırır.
- **Elle kurulan servisler:** Testlerde bu servisleri elle oluşturan yerler yeni ctor parametresiyle güncellenir: `LeaseServiceTestHarness`, `LeaseApprovalServiceTests`, `SystemSettingTests` (6 yer), `ChargeArchitectureTests:61`, `PricingArchitectureTests:53` ve `StatisticsServiceScheduleTests`. Bunlar `TestOperationalPolicyProvider` kullanır.

### P2.2 Domain değişiklikleri (`int periodMonths` → `BillingSchedule schedule`)

| Dosya:satır | Bugün | Yeni |
|---|---|---|
| `Charges/ChargePeriodPolicy.cs:25-44` ✔ | `<=1` → takvim | `IsCalendarMonthly` → takvim, değilse `BillingPeriodPolicy(Months)` |
| `Charges/ChargeProrationPolicy.cs:23-30` ✔ | `<=1` → ÷30 | `IsCalendarMonthly` → ÷30, değilse ÷ dönem günü (K2) |
| `Leases/LeaseRateSelectionPolicy.cs:41,80-91,105,138-146` ✔ | `>1` → dönem başının ayı | `!IsCalendarMonthly` → aynı dal (K9: 21.11 dönemi Kasım tarifesini alır) |
| `Leases/TufeIncreasePolicy.cs:11-34` ✔ | `<=1` → sonraki ayın 1'i | `IsCalendarMonthly` → aynı; değilse yıldönümünü içeren dönem başı (K10) |
| `Leases/FrozenRateAmountPolicy.cs:46-68` ✔ | `>1` → dönem içi tarih | `!IsCalendarMonthly` |
| `Charges/BillingPeriodLabel.cs:9-11` ✔ | `>1` → aralık, değilse "MMMM yyyy" | **Bayrak almaz** (K11). Kural `periodMonths` değerine göre üç dala ayrılır:<br>• `<= 0` (sözleşme dışı borç: manuel, rezervasyon) → her zaman "MMMM yyyy", yani bugünkü gibi. Manuel borçta `PeriodEnd = DueDate + 1` (`ManualChargeService.cs:188`); ay geçen rezervasyon da var (`ReservationService.cs:822-823`). Bu yüzden bu borçlara tarih kuralı uygulanmaz.<br>• `== 1` (aylık sözleşme borcu) → başlangıç ile bitiş aynı ay/yıldaysa "MMMM yyyy", değilse "dd.MM.yyyy – dd.MM.yyyy".<br>• `> 1` → aralık, bugünkü gibi. |
| Projeksiyonlar | Sözleşme dışı borçlarda `PeriodMonths = 1` | `... ? (int)t.Lease.BillingPeriod : 0` olur. Değişecek yerler: `ChargeRepository.cs:47,188,311,419,678,753,913`, `PaymentAllocationRepository.cs:54,131,178,306` ve `ChargeReminderService.cs:111`. `PeriodMonths` DTO'larda yalnız etiket için kullanılıyor (grep ✔: `ChargeDetailDto:29`, `ChargeListItemDto:20`, `RegenerationDtos:20`, `PaymentCandidateDto:16`, `PaymentDetailDto:32`, `PaymentListItemDto:25`, `TenantDebtReminderEmailViewModel:20`). `:913` kiracı panelindeki yaklaşan borçları besler; etiketi `TenantPanelService.cs:122` üretir. `:678` sözleşmeye bağlı manuel borcu da döndürür; etiketi `ChargeInputs.cs:33` üretir. Takvim aylıkta sonuç bugünküyle aynıdır, çünkü kısmi ay da aynı ay içinde kalır. |
| `BillingPeriodLabel.AmountCaption` | — | Değişmez: çapalı aylık da "Aylık" gösterilir. |

`int periodMonths` alan public imzalar overload olarak tutulmaz. **Varsayılan değerler (`int periodMonths = 1`) de kaldırılır** ve schedule parametresi zorunlu olur. Bu değerler `LeaseRateSelectionPolicy.cs:41,80,105` ve `FrozenRateAmountPolicy.cs:46`'da; aksi halde parametre vermeyen çağıranlar sessizce takvim aylık kalır (`LeaseRateFreezeService.cs:248,457`).

Derleyicinin göstereceği ek çağıranlar: `LeaseService.cs:538` ve `LeaseGroupService.cs:410`. Testlerde `periodMonths: 3` → `new BillingSchedule(3, false)`.

### P2.3 Application değişiklikleri (bayrağın okunduğu yerler)

**ChargeGenerationService.cs** ✔ (`(int)lease.BillingPeriod` yerine `BillingSchedule.From(lease.BillingPeriod, policyProvider.Current.AnchoredMonthlyPeriods)`):

| Satır | Değişiklik |
|---|---|
| :62-69 | Dönem listesi |
| :72 | `if (IsCalendarMonthly)` "varsa atla"; değilse stale/fark yolu (K7). Çapalı aylıkta kısa kalmış son dönem uzatılınca U8 farkı oluşur. |
| :196-214 | Kalem ve oran |
| :254-278 | Tarife farkı dönem sonu |
| :424-503 | Regeneration pencereleri |
| :580-585 | `RegenerationStart`: takvim → `MonthStart`; değilse tarih bir dönem başı olmalı |
| :632-641 | Fesih: takvim → sonraki ayın 1'i; değilse sonraki dönem başı (K8, bugünkü 3/12 gibi) |

**LeaseApplicationRules.cs:**
- :157 (K5): kira dışı kalem yasağı `BillingPeriod != Monthly || anchored` olur.
  - Grup akışı `billingTerms` vermiyor (`LeaseGroupService.cs:691-700`), bu yüzden kontrol orada hiç çalışmıyor.
  - Düzeltme: ayar açıkken kontrol `isGroupFlow` için de çalışır; bayrak policy provider'dan okunur.
  - Test: ayar açıkken grup üyesine kira dışı kalem eklenmesi reddedilir.
- :421-424 (K7): uzatma bitişinin dönem sonu olması şartı `!IsCalendarMonthly` olunca da uygulanır.
- :178 grup kontrolü değişmez; grup aylık kalır ve ayara uyar (K6).

**LeaseRateFreezeService.cs:**
- :83 ve :648 (K5): `!= Monthly` koşuluna `|| anchored` eklenir.
- :398-409 `ContainingPeriodMonth` ve `ExtensionMonths`: `!IsCalendarMonthly`.
- :243+ mağaza uyuşmazlığı döngüsü: `SelectForMonth` çağrısına schedule geçer. Uygulamada satır satır kontrol edilir (bkz. Bölüm 5).

**Diğer servisler:**
- `LeaseTufeIncreaseService.cs:213-247`: schedule geçer.
- `StatisticsService.cs:78-113, 197-210, 243`: `FrozenRateAmountPolicy` çağrıları schedule alır; `:109, :111` dalları `!IsCalendarMonthly` olur.

**Ayın 1'ine yuvarlama yapan yerler:**
- `LeaseApplicationRules.cs:595`, `LeaseService.cs:715` ve `LeaseRateFreezeService.cs:356`: tarife `EffectiveFrom` değerleridir (DB check: ayın 1'i). **Değişmez.**
- `LeaseService.cs:720` regeneration başlangıcı: uygulamada okunur. Takvim aylıkta ayın 1'i gönderiyorsa çapalı aylıkta dönem başı gönderilmesi gerekir; 3/12 nasıl yapıyorsa öyle yapılır.

**LeaseRepository.cs:393-401** ✔ `PendingTufeIncrease` (EF sorgusu):
- Yeni `bool anchoredMonthly` parametresi alır.
- `BillingPeriod != Monthly || anchoredMonthly || ...`.
- Çapalı aylıkta yıldönümü her zaman bir dönem başıdır; bekleme koşulu yıldönümü ≤ bitiş olur.
- Çağıran servis bayrağı resolver'dan verir.

**Değişmeyenler:**
- Rapor ve ana sayfa (K12, ✔ ajan raporu): `HomeDashboardService.cs:157, 208` ve `RevenueShareReportQueries.cs:99, 173` `PeriodStart.Month` kullanıyor. 3/12'deki davranış zaten bu.
- `HomeDashboardService.cs:46` aylık gelir toplamı, `BillingPeriod` enum'u aynı kaldığı için değişmez.

### P2.4 Sistem ayarı ve kilit

| Yer | Değişiklik |
|---|---|
| `Application/Settings/SystemSettingDefinitions.cs:43-46` | `Lease.AnchoredMonthlyPeriods = "Lease.AnchoredMonthlyPeriods"` |
| aynı dosya, `All` | `new(20, Lease.AnchoredMonthlyPeriods, "Aylık dönemler başlangıç gününe bağlı", "Sözleşme", "Açıkken aylık sözleşmelerde dönemler başlangıç gününden başlar (ör. 21.10 – 20.11). Aylık sözleşme varken değiştirilemez.", BooleanFalse, SystemSettingInputKind.Boolean, true)`. SeedId 20'nin boş olduğu uygulamada doğrulanır (17 boş, en büyüğü 19). |
| aynı dosya, `CreateOperationalPolicy` (~:262) | `AnchoredMonthlyPeriods = ParseRequiredBool(...)` |
| `Application/Models/Settings/OperationalPolicySettings.cs:13` | `public bool AnchoredMonthlyPeriods { get; init; }` |
| `Application/Services/Settings/SystemSettingService.cs:78-83` yanı | **Kilit:** key bu ayarsa ve değer değişiyorsa `await leaseRepository.AnyMonthlyAsync()` true olduğunda `Guard.InvalidField(..., "Aylık sözleşme bulunduğu için bu ayar değiştirilemez.", "SYSTEM_SETTING_LOCKED")` çalışır. Kontrol transaction içinde, kayıttan hemen önce yapılır. |
| `ILeaseRepository` + `LeaseRepository` | `AnyMonthlyAsync()`: `Leases.IgnoreQueryFilters().AnyAsync(l => !l.IsDeleted && l.BillingPeriod == Monthly)`. Kiracı filtresinden etkilenmemesi için `IgnoreQueryFilters` kullanılır; taslaklar dahildir. |
| `SystemSettingListItemDto` + `GetById/GetList` | `IsLocked` ve `LockReason` alanları; yalnız bu ayar için hesaplanır. |
| `AdminSystemSettingController.cs:84-95` `ToViewModel` + `SystemSettingEditViewModel` | `IsLocked` ve `LockReason` taşınır. |
| `Views/AdminSystemSetting/Index.cshtml:45` | Kilitliyse "Düzenle" yerine kilit ikonu ve neden gösterilir. |
| `Views/AdminSystemSetting/Edit.cshtml:38-41` | Kilitliyse select `disabled`, kaydet gizli, neden yazısı görünür. Kontrol serviste de var. |
| Yeni migration `AddAnchoredMonthlyPeriodsSetting` | `20261207105655_AddOnlinePaymentEnabledSetting.cs:21-25` kalıbı: `IF NOT EXISTS ... INSERT INTO SistemAyarlari (... Anahtar, Deger='false')`. Development'ta ayrıca `SystemSettingDefaults.EnsureMissingAsync` ekler. |

**Neden kilit veri tabanlı:** Dönemler her işlemde yeniden hesaplanıyor; ayar değişirse mevcut borçlarla örtüşmeyen dönemler oluşur (analiz Bölüm 5.1).

### P2.5 Form

- `_LeaseForm.cshtml:115-128` ✔: Ayar açıksa `billingPeriod == 1` iken bilgi yazısı görünür: "Dönemler başlangıç gününe göre oluşur (ör. 21.10 – 20.11)."
  - Ayar değeri ViewModel'e controller'dan girmez. Form verisini dolduran servis/DTO'dan gelir (`CreateLease` sayfa verisi). Uygulamada sayfa verisini sağlayan sorgu bulunup alana eklenir.
- `GroupForm.cshtml`: aynı bilgi yazısı.
- K5 hatası: çapalı aylıkta kira dışı kalem seçilirse hata görünür. 3/12'deki form davranışı neyse aynısı uygulanır (`_LeaseFormScripts.cshtml` kira dışı kalem kilidi `billingPeriod > 1` koşuluna bakıyorsa koşul genişletilir).

### P2.6 Testler

**Unit:**
- `BillingPeriodPolicyTests`: 1 ay ile 21.10 çapası (21.10–20.11, ...); 31.01 çapası (31.01, 28.02 (artık yılda 29.02), 31.03); çapanın ayın 1'i olduğu durumda dönemler takvim ayıyla aynı.
- `ChargePeriodPolicyTests` ve `ChargeProrationPolicyTests`: takvim aylık sonuçları değişmez. Çapalı: son kısmi dönem 21.09–10.10 → 20 gün ÷ 30 gün; 21.01–... → ÷ 31.
- `LeaseRateSelectionPolicyTests`: çapalı 21.11 dönemi Kasım tarifesini alır; `EnsureMonthStart` hatası vermez.
- `TufeIncreasePolicyTests`: çapalı aylıkta yıldönümü dönem başıdır; 29.02 çapası.
- `BillingPeriodLabelTests`: "Ekim 2025" (01.10–31.10 ve 18.10–31.10), "21.10.2025 – 20.11.2025".

**Integration** (`TestOperationalPolicyProvider` ile bayrak açılır; DB'deki ayara dokunulmaz, paralel testlerde risk yok):
- 21.10.2025–20.10.2035 aylık sözleşme → 120 borç, ilki 21.10–20.11, vade 21.10 (ek süre 0).
- 21.10–10.11.2026 bitişli sözleşmede son dönem kısmi (÷ dönem günü).
- Uzatma: bitiş dönem sonu değilse `ExtensionEndNotPeriodEnd`.
- Fesih: 05.03'te fesih → 21.02 dönemi kalır, sonraki dönemler iptal edilir.
- Tarife değişikliği Kasım'dan: 21.11 dönemi ve sonrası yeni tutarla oluşur.
- Kira dışı kalem eklemek reddedilir (K5).
- Ayar kapalıyken mevcut takvim aylık senaryolarının (var olan testler) değişmeden geçmesi.

**Ayar** (`Integration/Settings/SystemSettingTests`):
- Aylık sözleşme varken değiştirme `SYSTEM_SETTING_LOCKED` verir.
- Yokken değişir. Paylaşılan test DB'sinde başka aylık sözleşmeler olabileceği için bu dal, sözleşme sayısını döndüren repository taklidiyle birim düzeyinde test edilir.
- `All.Count` dinamik okunuyor; değişiklik gerekmez. Testten önce migration test DB'sine uygulanmış olmalı.
- Kilit testi yalnız kendi oluşturduğu sözleşmeye dayanır ve test sonunda temizler.
- **Etiket testleri:** Manuel borçta 31.10–01.11 "Ekim 2025" kalır (months = 0). Aylık sözleşme borcunda 21.10–20.11 aralık olarak görünür.

**Çalıştırılacak testler:** `Unit.Charges`, `Unit.Leases`, `Integration.Charges`, `Integration.Leases`, `Integration.Settings`, `Integration.Reporting` ve `Architecture`.

### P2.7 Canlı

Migration yalnız ayar satırını ekler (`false`). Teknopark canlıda davranış değişmez. SQL P1'deki gibi üretilir.

## P3 — DESİS 101

1. `DBMulkYonetim_Test` üzerinde aylık sözleşme olmadığı SQL ile doğrulanır. Ayar kilidi buna bağlıdır.
2. `tools/.../DesisToolSetup.cs:30-32`: `DisableOnlinePaymentAsync` yanına `EnableAnchoredMonthlyAsync` eklenir. Ayar `ISystemSettingService.UpdateAsync` ile "true" yapılır. Ayar zaten true ise atlanır. Aylık sözleşme varken ayar false ise araç durur ve hata yazar.
3. `DesisPlanModels.cs:83`: `ExcludedMonthlyContracts = {101}` boşaltılır ya da kaldırılır. Etkilenen yerler `DesisLeasePlanner.cs:82,107`. `"AYLIK" → Monthly` (:37) aynen kalır. `DesisLeasePlannerTests`'teki dışlama teorisinden 101 çıkar, 113 kalır.
   - `SelectForMonth` çağıranlarının tamamı P2'de schedule alır: `ChargeGenerationService.cs:207,445`, `LeaseTufeIncreaseService.cs:246`, `LeaseRateFreezeService.cs:248,296,456` ve `FrozenRateAmountPolicy.cs:67`.
4. Aktarım `--yalniz-sozlesme 101` ile çalışır. Beklenen sonuç:
   - 120 borç, dönem başları DESİS'teki dönemlerle birebir eşleşir.
   - 6 ödeme borçlarına doğrudan eşleşir.
   - 9 Fatura borcu G6 konusudur, ayrıca görüşülür.
   - Sonuçlar SQL ile kontrol edilir.
5. Raporlar `EgeAktarim\yeniden-deneme\` klasörüne yazılır. Önceki raporlar önce yedeklenir.

## 4. İş bölümü önerisi (uygulama onayında ayrıca onaylanır)

| Faz | Yazan | Denetçi |
|---|---|---|
| P1 (migration + mekanik test dönüşümü dahil) | 1 yazma ajanı (sonnet) — migration fazı olduğu için tek yazıcı | 1 orch-reviewer (opus) |
| P2-a domain + application + testler | 1 yazma ajanı | 1 orch-reviewer |
| P2-b ayar + kilit + UI + migration | P2-a bittikten sonra 1 yazma ajanı | 1 orch-reviewer |
| P3 DESİS | ana oturum | — (sonuç DB'den doğrulanır) |
| Son | — | birleşik değişiklik için 1 orch-reviewer |

## 5. Uygulamada okunacak, bu planda satır satır doğrulanmamış noktalar

- `LeaseService.cs:622-627` (`UpdateDueDate` girdisi): P1.3 kapsamında; satır uygulamada doğrulanır.
- `ChargeGenerationService.cs:286-425` (`AddDifferenceChargeAsync` içi) ve `:666+`: içeride `periodMonths` olmayan, ama ay başı varsayan bir hesap var mı.
- `LeaseRateFreezeService.cs:236-252` döngüsü: `SelectForMonth` çağrısı bugün periodMonths vermiyor. Varsayılan kaldırılınca schedule geçirilecek; ay bazlı `months` listesinin çapalı aylıkta doğru dönemi seçip seçmediği okunacak.
- `LeaseService.cs:720` regeneration başlangıç değeri.
- Kira dışı kalem kilidinin form JS'teki koşulu.
- `StatisticsService` aylık tahmin hesabının çapalı aylıktaki anlamı (tutar aynı kalır, ay eşlemesi K12'ye uyar).
- Herhangi bir noktada belirsizlik çıkarsa tahmin edilmez; Onur'a sorulur.
