# R9 — Test durumu (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Statik okuma; test çalıştırılmadı. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> Yollar `tests\KiraTakip.Tests\` altına görelidir.

## (a) Test yapısı
- Tek proje. `Architecture/` ~41, `Unit/` ~148, `Integration/` ~136 .cs dosyası, ayrıca `Support/` ve `Infrastructure/`. `[Fact]`/`[Theory]` satırı: 2559.
- `Infrastructure/DatabaseFixture.cs:11-85`: yalnız DBTeknoPark_Test (28); migration uygulamaz, bekleyen migration/model farkında hata (51-73); DI yok, yalnız `CreateContext()` (76).
- Ana desen: ctor'da `BeginTransaction`, `Dispose`'ta `Rollback` (ör. `Integration/Charges/AnchoredMonthlyChargeGenerationTests.cs:29-41`); ~101 dosya.
- Eşzamanlılık/rollback testlerinde commit + elle silme (`Concurrency/RegenerationPaymentRaceTests.cs`, `Payments/PaymentReceiptRollbackTests.cs`).

## (b) Elle kurulan servisler
Ortak yardımcılar:
- `Integration/Leases/LeaseServiceTestHarness.cs`: `LeaseService` (132-189), `LeaseApplicationRules` (204-229), `LeaseRateFreezeService` (243-258), `LeaseGroupService` (260-315). ~40 dosya kullanıyor.
- `Support/LeaseRateFreezing.cs:11-37`, `Support/ExtensionDecisions.cs:13-55`: `anchoredMonthly = false` parametresi.
- `Support/Policies/TestOperationalPolicyProvider.cs:6`, `Support/Time/TestBusinessClock.cs:18`, `Support/Reservations/ReservationBusinessRulesTestFactory.cs`.

Politika: `new TestOperationalPolicyProvider(new OperationalPolicySettings { AnchoredMonthlyPeriods = ... })`, parametresiz kapalı; harness'ta `AnchoredMonthly` (`:37-40`, `:257`).

`ChargeGenerationService` **19 yerde** kuruluyor:
- `Integration/Charges/`: AnchoredMonthly:43, BillingPeriod:45, F3Acceptance:43, FrozenRate:42, LeaseArea:49, PaymentGrace:38, PeriodNonRent:45, RegenerationEngine:45
- `Integration/Leases/`: Harness:151,276; LeaseApprovalServiceTests:855,942; LeaseExtensionTests:429; LeaseTufeIncreaseTests:42
- Diğer: `Reporting/FrozenMonthlyAmountTests:66`, `Security/ChargeGenerationScopeTests:24`, `Concurrency/RegenerationPaymentRaceTests:154`, `Architecture/Charges/ChargeArchitectureTests:61`, `Architecture/Pricing/PricingArchitectureTests:53`

| Servis | Yerler |
|---|---|
| `StatisticsService` | Harness:169,300; LeaseApproval:874; LeaseArea:60; FrozenMonthly:53; `Unit/Reporting/StatisticsServiceScheduleTests:13`; `Unit/Leases/RentIncreaseInputServiceTests:10` |
| `LeaseTufeIncreaseService` | AnchoredMonthly:376; LeaseTufeIncrease:63 |
| `LeaseRateFreezeService` | Harness:247; LeaseApproval:899; LeaseExtension:259 |
| `LeaseApplicationRules` | Harness:209; LeaseApproval:886 |
| `LeaseService` / `LeaseGroupService` | Harness; LeaseApproval:866 |

## (c) Kapsam ve boşluk tablosu
`BillingSchedule.From` çapayı yalnız aylıkta uygular (`src/KiraTakip.Domain/Charges/BillingSchedule.cs:9-10`). T = takvim aylık, Ç = çapalı aylık, 3 ve 12 = dönem ayı.

| Davranış | T | Ç | 3 | 12 | Testler |
|---|---|---|---|---|---|
| Dönem üretimi | var | var | var | kısmi (yalnız kira dışı) | AnchoredMonthly:108,137; BillingPeriod:117; PeriodNonRent:105-124 |
| Kıst | var | var | var | yalnız unit | FrozenRate:179; AnchoredMonthly:124; BillingPeriodPolicyTests:88 |
| Vade / ek süre | var | yalnız ek süre 0 | **yok** | **yok** | PaymentGrace:83,97; AnchoredMonthly:117; ChargeDueDatePolicyTests:11-29 |
| Dondurma ×N | var | unit | var | var | LeaseRateFreezeTests:415-492 |
| Uzatma | var | var | var | **yok** (üretim) | LeaseExtensionTests; AnchoredMonthly:152-199; BillingPeriod:130-211 |
| TÜFE | var | var | var | var | LeaseTufeIncreaseTests:142,394,487; AnchoredMonthly:337-360 |
| Fesih | kısmi | var | var | **yok** | GroupLifecycle:244; RegenerationEngine:207; AnchoredMonthly:213; BillingPeriod:236 |
| Yeniden üretim | var | var | kısmi | **yok** | RegenerationEngine; AnchoredMonthly:230,244; BillingPeriod:222; BillingTerms:372 |
| Kira dışı kalem | var | var | var | var | PeriodNonRent:105-160; BillingTerms:308-427 |
| Rapor / aylık tutar | var | **yok** | var (taslak) | **yok** | FrozenMonthlyAmountTests:155-365 |

**En önemli boşluk:** "Kamu" tanımı (ayar açık + 3/12 ay) uçtan uca test edilmiyor. `PeriodNonRentChargeGenerationTests.cs:105-112` 3 ve 12 ayı yalnız `anchored:false` ile koşuyor.

## (d) Güncelleme yolu (en az değişiklik)
1. Üretim ctor'larına opsiyonel/varsayılan parametre eklenmesin.
2. `Support/Policies/TestBillingRules.cs` içinde fabrika; gerçek kurum sınıfını döndürsün, sahte kural yazılmasın.
3. Harness'a tek `Rules()` metodu (`Policy()` yanına, `:39`).
4. Refactor öncesi ayrı mekanik commit: 19 `ChargeGenerationService` kurulumunu `TestChargeGeneration.Create(ctx, policy, scope)` yardımcısında topla. Clock, scope ve policy farkları parametre olarak korunmalı.

## (e) Mimari testler
- DI kaydı: `Architecture/BusinessRulesArchitectureTests.cs`.
- Arayüz `KiraTakip.Services.Interfaces.*` altında olur ve Input DTO almazsa `ServiceInputArchitectureTests.cs` `TechnicalContracts` listesine eklenmeli.
- Yeni dosya: `Architecture/InstitutionRulesArchitectureTests.cs`: her somut kurum sınıfı kategori base'inden türer; her kurum için her kural arayüzünün çözümü var; servisler somut kurum sınıfına bağımlı değil; geçiş sonrası servisler `BillingSchedule.From(... Current.AnchoredMonthlyPeriods)` çağırmıyor (bugün 7 serviste).

## (f) Karakterizasyon senaryoları (refactor öncesi)
Dosya: `Integration/Charges/InstitutionBillingCharacterizationTests.cs`. Kira KDV 0. Tutarlar formülden, çalıştırılmadı.

Özel (bayrak kapalı, aylık, 1000):
1. 2027-10-21 → 2028-10-20: 13 tahakkuk; ilk 366,67 (11/30), ara 1000, son 666,67 (20/30).
2. Aynı sözleşme, fesih 2028-03-05: Mart ve sonrası kilitlensin (beklenen = bugünkü çıktı).
3. Bitiş 2027-12-20 sözleşmede ödenmemiş son ayla uzatma: Aralık tahakkukunun iptal/yeniden üretim sonucu.

Kamu (bayrak açık):
4. 3 aylık, 3000, 2026-08-16 → 2027-02-28, ek süre 9: başlangıçlar 08-16, 11-16, 02-16; vadeler 08-25, 11-25, 02-25; son tutar 3000×13/89 = 438,20.
5. Yıllık, 12000, 2027-03-01 → 2029-05-31: 12000, 12000, 3024,66 (92/365).
6. (5) üzerinde fesih 2028-06-10: 2. dönem kalır, 3. iptal.
7. (5) için 2030-02-28'e uzatma ve dönem başı olan/olmayan tarihte yeniden üretim.
8. Aylık çapalı, 2027-01-31 → 2027-04-30, ek süre 4: dönem başları 01-31, 02-28, 03-31, 04-30; vade = başlangıç+4; son tutar 1000/31 = 32,26.

Ortak:
9. `FrozenMonthlyAmountTests`'e: çapalı aylık ve yıllık onaylı sözleşmede rapor tutarı üretilen tahakkukla eşit.
10. `[Theory]` bayrak açık/kapalı × 3/12: tahakkuklar birebir aynı.

Mevcut 120 dönem, TÜFE ve dondurma ×N testleri tekrarlanmasın.

## Açık sorular
1. Kurum testte nasıl seçilecek: ayar mı, DI kaydı mı?
2. `AnchoredMonthlyPeriods` geçişten sonra kalacak mı, kurum sınıfına mı gömülecek?
3. "Özel = yalnız aylık" bugün sunucuda zorlanmıyor (`LeaseBillingTermsTests.cs:92-160` bayrak kapalıyken 3/12'yi kabul ediyor). S4 bu davranışı değiştirir; refactor fazında değil, ayrı fazda.
4. Özel kurum çapayı hiç kullanmayacak mı?
