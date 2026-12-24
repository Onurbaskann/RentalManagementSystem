# F0 ikinci araştırma: karakterizasyon testleri (rapor)

> Okuma ajanı (Sonnet), 2026-12-24. Test çalıştırılmadı, dosya değiştirilmedi. Değerlendirme `F0-plan.md`'de.
> Kısaltmalar: `T/` = tests/KiraTakip.Tests/, `IC/` = T/Integration/Charges/, `CGS` = src/KiraTakip.Application/Services/Charges/ChargeGenerationService.cs.

**Ön rapordaki (19) düzeltmeler**
- Senaryo 2: Takvim ayında 2028-03-05 tarihli fesihte ilk iptal günü sonraki ayın 1'i (CGS:638-639). Mart kalır, Nisan ve sonrası iptal edilir.
- Senaryo 3: Takvim ayında uzatma, eski kısmi ayı ne iptal eder ne yeniden üretir. O ay için tahakkuk varsa atlanır (CGS:74-80).
- Clock hiçbir kurulumda değişmiyor; hepsi `TestBusinessClock.Create()`. Toplam 19 kurulum.

## (a) Fabrika
Ctor CGS:26-38: IChargeRepository, IChargeTypeRepository, IUnitOfWork, IRateResolverService, ILeaseRepository, ILeaseRateRepository, ISpaceRepository, ITenantRepository, IPermissionScopeReader, IBusinessClock, IChargeLineItemRepository, IOperationalPolicyProvider.

Kurulumlar arasında yalnız scope [9] ve policy [12] değişiyor.

```csharp
// T/Support/Charges/TestChargeGeneration.cs
internal static class TestChargeGeneration
{
    public static ChargeGenerationService Create(
        ApplicationDbContext context,
        IOperationalPolicyProvider? policy = null,   // null => new TestOperationalPolicyProvider()
        IPermissionScopeReader? scope = null);       // null => TestScopes.Global()
}
```

| Kurulum | Çağrı |
|---|---|
| IC/F3Acceptance:43, FrozenRate:42, LeaseArea:49, PaymentGrace:38, RegenerationEngine:45, BillingPeriod:45 | `Create(_ctx)` |
| T/Integration/Leases/LeaseExtensionTests:429, LeaseTufeIncreaseTests:42; Reporting/FrozenMonthlyAmountTests:66; T/Architecture/Pricing/PricingArchitectureTests:53, Charges/ChargeArchitectureTests:61 | `Create(_ctx)` |
| Concurrency/RegenerationPaymentRaceTests:154 | `Create(context)` |
| IC/AnchoredMonthly:43, PeriodNonRent:45 | `Create(_ctx, policy: …)` |
| Security/ChargeGenerationScopeTests:25 | `Create(Ctx, scope: scope)` |
| LeaseApprovalServiceTests:855 | `Create(_context, scope: scopeContext)` |
| LeaseApprovalServiceTests:942 | `Create(_context)` |
| LeaseServiceTestHarness:151, 276 | `Create(context, Policy(), _scopeContext)` |

19 kurulumun hepsi fabrikaya geçebilir. Bir fark var: harness, ApprovalServiceTests ve ChargeArchitecture bugün repository örneklerini paylaşıyor; fabrika ise ayrı örnek kurar. Aynı DbContext kullanıldığı için davranış farkı beklenmiyor, koşuyla doğrulanmalı.

## (b) Mevcut yardımcılar

**Kurulum akışı** (onay akışı kullanılmıyor):
1. `harness.SeedAsync(area: 50)` (LeaseServiceTestHarness:57).
2. `CreateService(seed.ApplicantId).CreateDraftAsync(...)` ve `harness.Rates(seed)` (:54, KIRA 1000, KDV 20).
3. Entity'de `Status = Active`, ardından kaydetme.
4. `LeaseRateFreezing.FreezeAsync(ctx, id, anchoredMonthly: …)`.
5. `GenerateForLeaseAsync`, ardından `ChangeTracker.Clear`.

**Sonuç okuma:** `ctx.Charges.AsNoTracking().Include(LineItems)`; `LeaseId` + `SourceType` + `!IsReplacedByRegeneration` ile süzülür, `OrderBy(PeriodStart)` ile sıralanır.

**Mevcut private yardımcılar:**
- AnchoredMonthly testleri: `MonthlyLeaseAsync` :64, `CurrentAsync` :80, `ExtendAsync` :90, `MarkPaidAsync` :98.
- BillingPeriod testleri: `QuarterlyLeaseAsync` :63 (sabit tarihli, yeni testlere uygun değil).

**Kopyalamadan kullanım:** `LeaseServiceTestHarness`'a iki metot eklenir:
- `CreateActiveLeaseWithChargesAsync(seed, start, end, graceDays, period, rent)`
- `CurrentChargesAsync(leaseId, source)`

Not: Harness'ın `CreateDraftAsync` (:89) metodunda ek süre 9 sabit, dönem parametresi yok.

## (c) Senaryolar
Hiçbir senaryo birebir tutar ve tarihle kapsanmıyor.

| # | Kapsam | Metot / kurulum | Beklenen (kaynak) |
|---|---|---|---|
| 1 | AnchoredMonthly:137 yalnız tarih; FrozenRate:179 tutarı policy ile hesaplıyor | bayrak kapalı; 2027-10-21 → 2028-10-20, grace 0 | 13 tahakkuk: ilk 366,67 (11/30), ara 1000, son 666,67 (20/30). İlk vade 10-21, sonrakiler ayın 1'i (ChargePeriodPolicy.cs:5-23, ChargeProrationPolicy.cs:7-20, ChargeDueDatePolicy.cs:5-7) |
| 2 | RegenerationEngine:207 takvim feshini ödemeli senaryoda kapsıyor | `TerminateAsync(…, 2028-03-05)` (LeaseService.cs:585-621) | Mart ve öncesi Pending; Nisan-Ekim Cancelled |
| 3 | FrozenRate:397 eski kısmi ayın tutarını doğrulamıyor | 2027-10-21 → 2027-12-20 sözleşmesi `ExtendAsync` ile 2028-02-29'a uzatılır | Aralık: aynı Id, 666,67, PeriodEnd 12-20, değiştirilmiş değil. Ocak ve Şubat eklenir. Elle borç yok (CGS:74-80, LeaseService.cs:570) |
| 4 | BillingPeriod:117 farklı bitişle; vade ve literal tutar yok | bayrak açık; 3 aylık, 3000, grace 9; 2026-08-16 → 2027-02-28 | Dönem başları 08-16, 11-16, 02-16; vadeler 08-25, 11-25, 02-25; tutarlar 3000, 3000, 438,20 (BillingPeriodPolicy.cs:17-18, 63-81) |
| 5 | PeriodNonRent:105-126 yalnız tam dönem ve bayrak kapalı | yıllık 12000; 2027-03-01 → 2029-05-31 | 12000, 12000, 3024,66 (92/365, gerçek gün) |
| 6 | Yıllık fesih testi yok | 5 + `TerminateAsync(2028-06-10)` | 1. ve 2. dönem kalır, 3. dönem iptal (CGS:640-646) |
| 7a | yok | 5 + `ExtendAsync` → 2030-02-28 | Kısa 3. tahakkuk Cancelled ve değiştirilmiş; yeni 12000 ve `ReplacesChargeId` (CGS:88-118). Fiyat koşuyla doğrulanmalı |
| 7b | yok | `GetRegenerationPreviewAsync` 2028-04-01 ve 2028-03-01, ardından `RegenerateAsync` | 04-01 `RegenerationStartNotPeriodStart` (CGS:583-594); 03-01 kabul edilir |
| 8 | Unit BillingPeriodPolicyTests:130 yalnız dönem başını test ediyor | bayrak açık, aylık; 2027-01-31 → 04-30; grace 4 | Dönem başları 01-31, 02-28, 03-31, 04-30; sonları 02-27, 03-30, 04-29, 04-30; vadeler 02-04, 03-04, 04-04, 05-04; tutarlar 1000×3 ve 32,26 |
| 9 | FrozenMonthlyAmountTests:155 yalnız takvim ayı | `CreateStatistics` :64 / `CreateGeneration` :75 policy parametresi; `LeaseAsync` :101 `BillingPeriod` almıyor | Yıllıkta "aylık" tutarın ne döndüğü koşuyla belirlenmeli (StatisticsService.cs:37-41) |
| 10 | BillingScheduleTests:11-12 yalnız `From`'u test ediyor | 4 ve 5 `[Theory] anchored: true/false` olarak yazılır | Aynı sonuç (BillingSchedule.cs:9-10) |

## (d) İskelet
`IC/InstitutionBillingCharacterizationTests.cs`, `[Collection("Database collection")]` (DatabaseFixture.cs:11), transaction + rollback, `LeaseServiceTestHarness`.

Dikkat: Harness'ın `AnchoredMonthly` değeri `CreateService` çağrısından önce ayarlanmalı. `FreezeAsync` ve `ExtensionDecisions` çağrılarına `anchoredMonthly:` ayrıca geçilmeli.

## (e) Açık sorular
1. Senaryo 3: Eski kısmi ay 666,67'de kalıyor, uzatılan 11 gün faturalanmıyor. Bilinçli mi, hata mı?
2. Senaryo 2: Fesih ayı tam tutarla kalıyor (kıst yok). Onaylanıyor mu?
3. Kurum seçimi için tek bir `UseOzel()/UseKamu()` yardımcısı olsun mu?
4. Özel'de 3/12 bugün sunucuda engellenmiyor; senaryo 10'un bayrak kapalı kolu bunu kilitler.
