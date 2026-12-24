# R1 — Faturalama takvimi envanteri (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> Kısaltmalar: `APP` = `src\KiraTakip.Application\Services`, `DOM` = `src\KiraTakip.Domain`.

## (a) Çağrı noktaları

**Takvim kararı (`BillingSchedule` üretenler)**

| Yer | Metot | Karar |
|---|---|---|
| `APP\Charges\ChargeGenerationService.cs:196-197` (`ScheduleOf`) | ortak yardımcı | aşağıdakilerin kaynağı |
| aynı dosya `:64-77` | GenerateForLeaseAsync | dönem üretimi, mükerrer/eksik dönem kontrolü |
| `:201-219` | BuildLineItems | kıst, fiyat satırı seçimi |
| `:283` | OpenRateDifferenceAsync | dönem sonu |
| `:442-451, 489-491` | GetRegenerationPreviewAsync | yeniden üretim pencereleri, dönem sonu, ay sayısı |
| `:585-594` | RegenerationStart | başlangıç dönem başı olmalı |
| `:637-646` | CancelFutureChargesAsync | fesih: ilk iptal günü |
| `APP\Leases\LeaseApplicationRules.cs:400-404` | EnsureExtensionAllowedAsync | uzatma bitişi dönem sonu olmalı |
| `APP\Leases\LeaseService.cs:539-541` | ExtendAsync | uzatma dönem başı |
| `APP\Leases\LeaseGroupService.cs:407-409` | ExtendGroupAsync | uzatma dönem başı |
| `APP\Leases\LeaseTufeIncreaseService.cs:218-252` | PlanAsync | TÜFE bekliyor mu, yürürlük, yeniden üretim |
| `APP\Pricing\LeaseRateFreezeService.cs:394-411` (`AnchoredMonthly`, `ScheduleOf`) | ExtensionMonths, ContainingPeriodMonth | uzatmada dondurma ayları |
| aynı dosya `:228-245, 299, 459` | GetPeriodStoreMismatchesAsync, CalculateSummary, BuildRatesAsync | fiyat satırı seçimi |
| `APP\Reporting\StatisticsService.cs:109-116` | GetFrozenMonthlyAmountsAsync | istatistik: hangi ay/dönem |
| `tools\KiraTakip.ExcelAktarim\Desis\DesisImporter.cs:834` | kıst kontrolü | `GetRequiredService<IOperationalPolicyProvider>` |

**Yalnız anchored bayrağını taşıyanlar**
- `APP\Leases\LeaseService.cs:62` (GetFormSettings), `:67` (GetAllAsync), `:814` (GetPagedAsync).
- `APP\Leases\LeaseTufeIncreaseService.cs:60, 64` (bekleyen listesi ve sayısı).
- `src\KiraTakip.Infrastructure\Persistence\Repositories\Leases\LeaseRepository.cs:393-404`: TÜFE bekleyen sorgusu (`BillingPeriod != Monthly || anchoredMonthly || ...`). `IsCalendarMonthly` kuralının SQL kopyası.
- Form: `LeaseController.cs:751, 851`, `LeaseController.Group.cs:425, 435`, `Views\Lease\_LeaseForm.cshtml:121`, `Views\Lease\GroupForm.cshtml:101`.
- Ayar: `OperationalPolicySettings.cs:14`, `SystemSettingDefinitions.cs:46, 106, 267`, `APP\Settings\SystemSettingService.cs:70-77, 129-136` (aylık sözleşme varken kilit; `LeaseRepository.cs:917`).
- Araç: `tools\...\DesisToolSetup.cs:57-70` ayarı açıyor.

**Yalnız `lease.BillingPeriod` (ay sayısı) kullananlar; kurum kararı yok**
- ×N: `LeaseRateFreezeService.cs:106-107`, `ChargeGenerationService.cs:738-771`.
- Rapor/yıllıklandırma: `StatisticsService.cs:79-80, 199-213, 246-252`; `HomeDashboardService.cs:44-48`.
- Etiket: `ChargeRepository`, `PaymentAllocationRepository`, `ChargeReminderService.cs:111`, view'lar.

## (b) Tekrar grupları
1. **`BillingSchedule.From(..., Current.AnchoredMonthlyPeriods)`**: Charge:197, LeaseApplicationRules:400, LeaseService:541, LeaseGroup:409, Tufe:218, RateFreeze:397, Statistics:109, DesisImporter:834. Tek çağrı `rules.ScheduleFor(period)` olur.
2. **Uzatma dönem başı**: LeaseService:539, LeaseGroup:407, RateFreeze:400 aynı `ExtensionPeriodStart`/`EffectiveMonthForExtension` hesabını çağırıyor. Hesap zaten Domain'de; yalnız 1. grup birleşir.
3. **"Tarihi içeren dönem" dalı** (`IsCalendarMonthly ? ay : GetContainingPeriodStart`): FrozenRateAmountPolicy:48-52, RateFreeze:407-409, TufeIncreasePolicy:31-34, Charge:586-594. İstenirse Domain yardımcısı olur; kurum ayrımı için gerekmez.
4. **TÜFE bekliyor kuralı**: `TufeIncreasePolicy.IsPending` ile LeaseRepository:393-404. SQL'e çevrilebilirlik yüzünden ayrı; bayrak parametre olarak kalmalı.

## (c) Domain statik policy'leri

| Policy | Sınıf |
|---|---|
| `BillingSchedule.From` | Kurum parametresi alan tek nokta (`anchoredMonthlySetting`) |
| `ChargePeriodPolicy`, `ChargeProrationPolicy.CalculatePeriodMultiplier(…, schedule)` | `BillingSchedule` üzerinden dolaylı kuruma bağlı. Takvim ayında kıst /30 (`ChargeProrationPolicy.cs:12-21`), aksi halde gerçek gün |
| `LeaseRateSelectionPolicy`, `FrozenRateAmountPolicy.MonthlyTotal`, `TufeIncreasePolicy` | Aynı şekilde dolaylı (`schedule` alır) |
| `BillingPeriodPolicy`, `ChargeDueDatePolicy`, `BillingPeriodLabel` | Saf ortak hesap (vade farkı sözleşmedeki `PaymentGraceDays`) |
| `LeaseSchedulePolicy`, `LeaseBillingPolicy`, `ChargeRegenerationPolicy` | Saf ortak |
| `LeaseInputRules.IsValidBillingPeriod` (`:45-46`) | Bugün 1/3/12 sabit; kurum kararının girmesi gereken yer |

## (d) Önerilen minimum yüzey

```csharp
public interface IBillingRules   // Domain\Charges (ajan önerisi; katman R7'de Application önerildi)
{
    IReadOnlyList<BillingPeriod> AllowedPeriods { get; }
    BillingSchedule ScheduleFor(BillingPeriod period);
}
```
- İki kanıtlı farkın (anchored, dönem seçenekleri) her birine bir üye düşer. Ayrı bir "takvim" arayüzü gerekmez. `BillingSchedule` değer tipi olarak aynen kalır, policy imzaları değişmez.
- Base: `ScheduleFor => BillingSchedule.From(period, AnchorsMonthly)`. `AnchorsMonthly` arayüzde değil, sınıf içinde `protected` üyedir.
- Bayrağın gerektiği yerler (liste sorgusu, form notu) bunu türetebilir: `!rules.ScheduleFor(BillingPeriod.Monthly).IsCalendarMonthly`.
- `ScheduleFor` izin verilmeyen dönem için hata atmamalı; eski kayıtlar tahakkuk ve raporda çalışmaya devam etmeli. İzin kontrolü yalnız girişte yapılmalı.

**Reddedilen adaylar**
- `bool AnchoredMonthly` üyesi: türetilebiliyor.
- `IsAllowed(period)`: `AllowedPeriods.Contains` yeterli.
- Kıst paydası, vade, dönem üretimi, fesih, uzatma, TÜFE, yeniden üretim metotları: kuruma özgü ayrı fark kanıtı yok, hepsi `schedule`'dan çıkıyor.
- ×N çevirimi, yıllıklandırma, etiket: saf aritmetik.
- "Grup yalnız aylık" (`LeaseApplicationRules.cs:176-180`, `LeaseGroupService.cs:731`): bugün ortak kural.

**Dönem seçeneklerinin doğrulandığı ve gösterildiği yerler**
- Servis: `LeaseApplicationRules.cs:171-180` (EnsureBillingTerms). `AllowedPeriods` burada uygulanmalı.
- Domain: `LeaseInputRules.cs:45-46`.
- Web validator: `LeaseInputValidationRules.cs:62` (statik; CreateLease ve Review validator'ları çağırıyor). `GetDefaultLeaseLineItemsViewModelValidator.cs:20` yalnız `Enum.IsDefined`.
- Önizleme: `ChargeGenerationService.cs:697` yalnız `Enum.IsDefined`.
- Kilit: `LeaseService.cs:943-949` (taslak/revizyon dışında değişmez).
- View: `_LeaseForm.cshtml:14-19` sabit üçlü liste. Özel'de liste `AllowedPeriods`'tan gelmeli (`LeaseFormSettingsDto`, `LeaseQueryDtos.cs:158`). `GroupForm` içinde dönem seçimi aramada çıkmadı.
- DESİS: `DesisLeasePlanner.cs:32-39` (ParsePeriod), `DesisImporter.cs:720` (sözleşmeye yazıyor), `DesisSpecialLeaseDescription.cs:110-113` (metin).
- Kullanıcıya yalnız servis hatası yeterliyse validator'lara DI eklemek gerekmez.

## Etkilenen sınıflar (constructor)
Takvim için `IOperationalPolicyProvider` alan 7 servis var.
- **Sağlayıcı tamamen kalkar (4):** ChargeGenerationService, LeaseApplicationRules, LeaseGroupService, LeaseTufeIncreaseService.
- **İkisini birden alır (3):** LeaseService (`:848, 861` yakında bitiyor eşiği), LeaseRateFreezeService (`:257` online ödeme), StatisticsService (`:192` eşik).
- **Ayrıca:** DesisImporter:834 ve DesisToolSetup (ayar açma kodu kalkar). Araç da kurum kuralını (DESİS için Kamu) DI'a bağlamalı. `DbContextProvider.cs:86` içindeki ToolPolicyProvider yalnız BusinessClock için.
- **SystemSettingService:** sağlayıcısı kalır. Ayar kurum kuralına taşınınca kilit kodu ve `AnyMonthlyAsync` gereksizleşir (S3 kararı).
- **Testler:** 11 dosyada `AnchoredMonthly` geçiyor. Bu servisleri elle kuran dosyalar: LeaseServiceTestHarness, LeaseApprovalServiceTests, ChargeArchitectureTests, PricingArchitectureTests, AnchoredMonthlyChargeGenerationTests, LeaseTufeIncreaseTests, StatisticsServiceScheduleTests.

## (e) Açık sorular
1. Özel kurulumun verisinde 3 aylık veya yıllık sözleşme var mı? Varsa o taslak düzenlenirken reddedilsin mi, yoksa mevcut değeri korunabilsin mi? Canlı veriye bakılmadı.
2. Kamu'da paylaşımlı grup sözleşmesi olacak mı? Olmayacaksa bu ayrı bir arayüz konusu; `IBillingRules`'a girmemeli.
3. S3'teki "kurum ezebilir" yalnız yaprak sınıfta override anlamında mı? "DB'deki eski değer çelişirse açılış durur" kontrolü bu fazda mı yapılacak?
4. Kıst paydası (/30 veya gerçek gün) anchored seçimine bağlı kalmaya devam edecek mi? Bugün ayrı bir fark kanıtı yok.

**Doğrulanmadı:** view'lardaki "Yıllık" tutar hesapları (`Lease\Details.cshtml`, `TenantLease\Details.cshtml`) tek tek incelenmedi.
