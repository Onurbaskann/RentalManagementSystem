# 02 — Tahakkuk ve fiyatlandırma

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; repository, view ve DESİS planı taranarak okundu; `tools\KiraTakip.ExcelAktarim` incelenmedi. Sentez: [00-sentez.md](00-sentez.md).
> Kısaltmalar: **D** = `src\KiraTakip.Domain`, **A** = `src\KiraTakip.Application`, **I** = `src\KiraTakip.Infrastructure`, **W** = `src\KiraTakip.Web`; **CGS** = `A\Services\Charges\ChargeGenerationService.cs`; **Freeze** = `A\Services\Pricing\LeaseRateFreezeService.cs`.

## Ana sonuç
- Kurum farkı bugün neredeyse tek anahtardan geliyor: `Lease.AnchoredMonthlyPeriods` (`A\Settings\SystemSettingDefinitions.cs:106-108`) ile sözleşmenin `BillingPeriod` alanı (`D\Models\Entities\Lease.cs:322-323`). İkisi `BillingSchedule.IsCalendarMonthly`'ye iniyor (`D\Charges\BillingSchedule.cs:5-10`). Bu bool dönem, kıst, tarife seçimi, uzatma, TÜFE, fesih, yeniden üretim ve kira dışı yasağını birlikte değiştiriyor.
- `ScheduleOf`/`BillingSchedule.From` birçok serviste tekrar: CGS:196-197; Freeze:399-402; `LeaseApplicationRules.cs:419`; `LeaseGroupService.cs:409`; `LeaseService.cs:541`; `LeaseTufeIncreaseService.cs:218`; `StatisticsService.cs:111`. Yalnız `ChargeGenerationService`'i türetmek yetmez; kurallar tek bir sağlayıcıya taşınmalı.
- KDV **hesabı** ortak görünüyor. Farklar **tarife dondurmada** da başlıyor (dönem tutarı ×N, kira dışı yasağı: Freeze:64-72). TÜFE'nin ortak olduğu koddan doğrulanamaz: tek formül var, ikinci kurum kuralı yok.

## 1. Harita
- **Tarife zinciri:** `RateSchedule` (kiracı kategorisi × yıl × borç tipi; `RateSchedule.cs:419-435`, kurum boyutu yok), `SpaceRate`, onayda dondurulan `LeaseRate` (alan × borç tipi × EffectiveFrom, Source, Method, UnitValue, KdvRate; `LeaseRate.cs:364-401`).
- **Üretim:** `GenerateForLeaseAsync` (CGS:40-153): dönem, kalem (:199-246), kompozisyon, vade, numara.
- **Fark borcu:** `OpenRateDifferenceAsync` (:248-289), `AddDifferenceChargeAsync` (:291-383; `SourceType=Manual`).
- **Yeniden üretim:** önizleme :431-495, uygulama :497-531. Sınıflar Protected/TrackedCancel/Delete (`D\Charges\ChargeRegenerationPolicy.cs:44-56`).
- **Fesih ve vade:** :630-668 ve :597-628.
- **Manuel borç:** `A\Services\Charges\ManualChargeService.cs`.
- **Gecikme ve hatırlatma:** `ChargeService.cs:104-117`, `ChargeReminderService.cs`.
- **Referans oran:** `ReferenceRate` (tür, yıl, ay, değer); KDV tek global satır (`ReferenceRateService.cs`).
- **Charge alanları:** dönem, vade, tutar/KDV/toplam/ödenen, Status, SourceType, IsReplacedByRegeneration, ReplacesChargeId.

## 2. Kural envanteri
| Kural | Nerede | Sınıf | Gerekçe |
|---|---|---|---|
| Takvim ayı dönemi | `D\Charges\ChargePeriodPolicy.cs:7-25` | AYAR | Anahtar kapalı + aylık |
| Başlangıca çapalı dönem (aylık/3/12) | `D\Charges\BillingPeriodPolicy.cs:5-45` | AYAR (aylık), ORTAK hesap (3/12) | 3/12 sözleşme alanıyla seçiliyor |
| Kıst ÷30 | `ChargeProrationPolicy.cs:12-20` | KATEGORİ ADAYI | Yalnız takvim ayında |
| Kıst gerçek gün | `BillingPeriodPolicy.cs:51-90` | KATEGORİ ADAYI | Çapalı modda |
| İlk ay tek seferlik kıstsız | `ChargeProrationPolicy.cs:31-36` | ORTAK | |
| Vade = max(dönem, sözleşme başı) + ek süre | `ChargeDueDatePolicy.cs:5-6`; 0-30 gün `D\Leases\LeaseSchedulePolicy.cs:10-14` | ORTAK formül, KURUM ADAYI sınır | |
| KDV yuvarlama (ToEven, 2 hane) | `D\Financial\VatPolicy.cs:14-18` | ORTAK | |
| KDV oranı | `LeaseRate.cs:400-401`; `RateScheduleService.cs` | ORTAK | Oran veri |
| Tutar = round(base × katsayı), sonra KDV | `ChargeAmountPolicy.cs:9-27` | ORTAK | |
| Fixed/M2 ve grup oranlaması | `D\Leases\LeaseRatePolicy.cs:25-46` | ORTAK | |
| Kalem gruplama (tip, KDV) | `ChargeCompositionPolicy.cs` | ORTAK | |
| Tarife seçimi (EffectiveFrom ≤ ay) | `D\Leases\LeaseRateSelectionPolicy.cs:13-56` | ORTAK; ay normalizasyonu AYAR | |
| Dondurulan bedel = aylık × N | Freeze:91-92 | KATEGORİ ADAYI | Yeniden kullanılan taslak satır (:49-59) çarpılmaz |
| 3/12 veya çapalı aylıkta kira dışı kalem yasağı | Freeze:64-69, ~:653; `LeaseApplicationRules.cs:159-162` | KATEGORİ ADAYI | |
| Grup sözleşmesi yalnız aylık | `LeaseApplicationRules.cs` EnsureBillingTerms | ORTAK (bugün) | |
| Borç tipi davranışı (4 enum) | `Enums.cs:124-130`; `RateScheduleService.cs:52,90,179` | ORTAK | |
| Bedelsizde KIRA hariç | `D\Leases\LeaseBillingPolicy.cs:7-12` | ORTAK | |
| TÜFE: yıllık, önceki ay oranı, yalnız kira, AwayFromZero | `D\Leases\TufeIncreasePolicy.cs:9-33`; `LeaseTufeIncreaseService.cs` | KURUM ADAYI | `IsTufeIncreaseEnabled` ile açılıyor |
| TÜFE başlangıcı (çapalıda içinde bulunulan dönem) | `TufeIncreasePolicy.cs:31-33` | AYAR | |
| Uzatma ay/dönem başı | `LeaseRateSelectionPolicy` | AYAR | |
| Uzatmada bitiş = dönem sonu | `LeaseApplicationRules.cs:419-425` | AYAR | |
| Yeniden üretim başlangıcı | CGS:583-595 | AYAR | |
| Yeniden üretimde korunan sınıflar | `ChargeRegenerationPolicy.cs:44-56` | ORTAK | Ödeme güvenliği; kuruma açılmamalı |
| Fesih: içinde bulunulan dönem kalır | CGS:637-646 | ORTAK, KURUM ADAYI | |
| Fark borcu | CGS:74-118, 248-383 | ORTAK | |
| Numara `THK-000000`, ilk boş | `ChargeNumberPolicy.cs` | ORTAK, KURUM ADAYI biçim | |
| Manuel borç | `ManualChargePolicy.cs:52-70`; PeriodEnd = DueDate+1 | ORTAK | |
| Hatırlatma günleri | `ChargeReminderService.cs` | AYAR | |
| Dönem etiketi | `D\Charges\BillingPeriodLabel.cs:9-18` | ORTAK | |

## 3. Koda gömülü izler
- `AnchoredMonthlyPeriods`: yukarıdaki servisler, `LeaseForm`, `StatisticsService`, TÜFE repository sorguları (`LeaseTufeIncreaseService.cs:60,64`). Aylık sözleşme varken kilitli (`SystemSettingService.cs:27,70-73`).
- Sabit kodlar `KIRA/DIGER/DEPOZITO` (`D\Models\Constants\BorcTipiConsts.cs`): Freeze:65,660,693; `LeaseApplicationRules.cs:197,508`; `LeaseTufeIncreaseService.cs:265`; `LeaseBillingPolicy.cs:11`; `ChargeLineItemRepository.cs:29`; W validator'ları (`CreateLeaseViewModelValidator.cs:32`, `LeaseGroupViewModelValidators.cs:37,162`, `LeaseReviewViewModelValidators.cs:27`); `LeaseController.cs:717`; `_LeaseGroupFormScripts.cshtml:131`. Seed'de `"ORTAK"` (`SeedDataService.cs:531`).
- Metinler: "3 veya 12 aylık ya da başlangıç gününe bağlı…" (Freeze:~655); e-posta konusu `UniMulkTakip` ve `localhost:5031` geri dönüşü (`ChargeReminderService.cs`); Help'te "Teknopark".
- `RentIncreasePolicy.Calculate` içinde KDV `?? 20` (`D\Leases\RentIncreasePolicy.cs`).
- `if (kurum == ...)` türünde dal yok.

## 4. Base yapı önerisi
Ağır servisi kalıtmak yerine **kural nesnesi**:

```csharp
public interface IBillingRules {
  BillingSchedule ScheduleFor(BillingPeriod period);
  IEnumerable<BillingWindow> Periods(LeaseTerm term);
  decimal Proration(LeaseTerm term, BillingWindow w);
  DateTime DueDate(LeaseTerm term, BillingWindow w, int graceDays);
  decimal FrozenUnitValue(decimal monthly, BillingPeriod p);
  bool AllowsNonRentCharge(BillingSchedule s);
  DateTime RegenerationStart(LeaseTerm term, DateTime requested);
  DateTime FirstCancellablePeriod(LeaseTerm term, DateTime termination);
  DateTime ExtensionStart(LeaseTerm term, DateTime day);
  bool IsValidExtensionEnd(LeaseTerm term, DateTime end);
  TufePlanDates TufeDates(LeaseTerm term, int appliedCount);
  decimal ApplyIncrease(decimal amount, decimal rate);
}
public record LeaseTerm(DateTime Start, DateTime End, BillingPeriod Period);
public abstract class BillingRulesBase : IBillingRules { /* her üye protected virtual hook'a iner */ }
// TeknoparkBillingRules: takvim ayı + ÷30
// UniversiteBillingRules: çapalı + gerçek gün + kira dışı yasağı
```
- `ChargeGenerationService` tek kalabilir (LoadPricingContext → Periods → BuildLineItems → CreateCharge). Gerekirse hook: `ResolveExistingAsync` (:74-92), `BuildCharge(ChargeDraft)` (:126-149 ve :366-382 tekrarı), `NextChargeNo`.
- Teknopark içinde yeni kurum gelince mevcut Ege teknoparkı değişmemeli: her kurum ayrı yaprak sınıf, ara seviye yalnız gerçekten paylaşılan kural için.
- Kayıt noktası `A\DependencyInjection\ApplicationModule.cs:88` civarı. `TransactionInterceptor.cs:140` `ITransactionalService`'e bakıyor.

## 5. Ön yüz değişim noktaları
- `W\Views\Lease\_LeaseForm.cshtml:121`, `GroupForm.cshtml:101`; `_LeaseFormScripts`, `_LeaseGroupFormScripts`; `LeaseController.cs:749,849`, `.Group.cs:425,435`.
- Ek süre alanı `min=0 max=30` view'larda sabit (`_LeaseForm.cshtml:138`, `GroupForm.cshtml:98`, `Lease\Details.cshtml:1279`).
- `AdminChargeType\Create.cshtml:9-12`, `Edit.cshtml:10-13`, `Index.cshtml:44-50`: davranış listesi ve metinleri üç yerde sabit.
- `AdminRate\Detail.cshtml`: kategori × borç tipi matrisi; kurum boyutu yok.
- `ManualCharge\Create.cshtml:250-251`: KDV JS'te `Math.round`, sunucu `ToEven`; önizleme ile kayıt 0,01 farklı olabilir.
- Öneri: view'a ham bool yerine yetenek DTO'su (`ShowsNonRentLines`, `PeriodHint`, `GraceDaysMax`).

## 6. Riskler
- **Parametre ve ayar çakışması:** kurum açılışta seçilecekse çalışma anında değişen `AnchoredMonthlyPeriods` ikinci doğruluk kaynağı olur; kaldırılmalı ya da kurum sınıfına alınmalı.
- **Geçmiş veri:** `Charge`'da hangi kuralla üretildiği saklanmıyor; yeniden üretim, uzatma, TÜFE güncel kuralla hesaplar. DESİS kıst paydası tutarsızlığı planda kayıtlı (`docs\plan-desis-genisletme.md`, S3a).
- **Durum tutarsızlığı (mevcut):** `ChargeStatusPolicy.cs:14-20` kısmi ödenmiş gecikmişi `PartiallyPaid`; `ChargeRepository.cs:315-321`, `:760-766` `Overdue` gösterir.
- Fark borcunun vadesi eski dönem başından (CGS:374), doğar doğmaz gecikmiş olabilir. `RecalculatePendingDueDatesAsync` yalnız `SourceType=Lease` satırları günceller (:605-608).
- Üç farklı yuvarlama: KDV `ToEven`, TÜFE `AwayFromZero`, `Math.Round` varsayılanı.
- İki kıst metodu aynı adla (`ChargeProrationPolicy` ve `BillingPeriodPolicy.CalculatePeriodMultiplier`).
- **Test:** `ChargeGenerationService` testlerde `new` ile kuruluyor (~10 dosya); ctor değişikliği hepsini kırar. `DependencyInjectionArchitectureTests.cs:79` somut tipi sabitliyor. Geçişten önce iki profil için karakterizasyon testi gerekir.

## 7. Açık sorular
1. Her kurum ayrı deploy ve ayrı DB mi? Teknopark ve Ege Üniversitesi aynı DB'yi paylaşacak mı?
2. 3/12 aylık dönem ve TÜFE teknoparkta da kullanılacak mı?
3. Kira dışı kalem yasağı iş kuralı mı, yoksa henüz yapılmamış destek mi?
4. KDV/TÜFE referans oranı kurumlar arasında paylaşılacak mı?
5. Kamu için gecikme zammı/faiz gerekecek mi?
6. ÷30 kıst teknoparkın sözleşme kuralı mı, sistem varsayımı mı?
7. Kısmi ödenmiş gecikmiş tahakkukun doğru durumu hangisi?
8. Yeni kurum borç tipi davranışlarına ek tür getirebilir mi?
