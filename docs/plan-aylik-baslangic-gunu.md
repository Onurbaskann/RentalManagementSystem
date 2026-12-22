# Aylık dönem: başlangıç gününe bağlı seçenek — etki analizi

> Durum: **kararlar verildi** (2026-12-22, Bölüm 5.1). Kod değişmedi. Bölüm 3 ve 5'teki "ayrı kolon" ve "K4/K6/K13" önerilerinin yerini Bölüm 5.1 aldı.
> Kaynak: 4 okuma ajanı (borç üretimi, yaşam döngüsü, ödeme/rapor, model/form/test); kritik iddialar ana oturumda kodda tekrar okundu.
> Satır numaraları 2026-12-21 tarihli `alan-hiyerarsisi` dalına göredir (`e3ceba7`). Uygulamada yeniden doğrulanır.

## 1. Amaç

Aylık sözleşmede ayı, sözleşmenin başladığı günden saymak. Örnek: 21.10.2025'te başlayan sözleşmenin dönemleri şöyle olur:
- 21.10–20.11, 21.11–20.12 diye devam eder.
- Kısmi gün yalnız sonda kalır.

Bugün aylık dönem takvim ayıdır: ilk ay kısmi, sonra her ay 1'inden ay sonuna kadar.

Sınırlar:
- Mevcut aylık sözleşmeler ve Teknopark davranışı **değişmez**. Seçenek sözleşme bazındadır.
- 3 aylık ve yıllık dönemler bugün zaten başlangıç gününe bağlıdır (`BillingPeriodPolicy`). Yeni seçenek bu yolu 1 ay ile kullanır.
- Tetikleyen: DESİS Kayıt 101 (aylık, her ayın 21'i). Teknopark'ta da ayın ortasında başlayan aylık sözleşmelerde aynı ihtiyaç doğabilir.

## 2. Bugünkü yapı (kanıt)

| Konu | Davranış | Kanıt |
|---|---|---|
| Dönem türü | `BillingPeriod` Monthly=1, Quarterly=3, Yearly=12. Değer, her yerde `(int)lease.BillingPeriod` ile **ay sayısı** olarak okunur. | `Domain/Models/Enums/BillingPeriod.cs:3-8`; `ChargeGenerationService.cs:62,196,254,580,632` |
| Dönem başları | `periodMonths <= 1` → takvim ayı (ayın 1'i). Değilse çapalı: `anchor.AddMonths(index*periodMonths)`. Her dönem çapadan hesaplanır; birikimli kayma yok. | `ChargePeriodPolicy.cs:9-16,25-31`; `BillingPeriodPolicy.cs:5-24` |
| Kıst | Aylık: aktif gün ÷ 30, en fazla 1. 3/12 aylık: aktif gün ÷ dönemin gerçek gün sayısı (S3-a). | `ChargeProrationPolicy.cs:7-30`; `BillingPeriodPolicy.cs:51-90` |
| Vade | `FixedDayOfMonth`: dönem başının yıl/ayında belirtilen gün. `PeriodStartOffset`: dönem başı + (gün−1). | `ChargeDueDatePolicy.cs:7-24` |
| Vade kuralı izni | Aylıkta serbest. 3/12 aylıkta yalnız `PeriodStartOffset` ve gün=1. | `LeaseInputRules.cs:48-53` |
| Üretimde var olan borç | Aylık: aynı dönem başı varsa atlanır. 3/12: kısa kalmış eski kıst "stale" sayılır. Ödenmişse "Uzatma farkı" eklenir, ödenmemişse iptal edilip yeniden üretilir (U8'in koddaki karşılığı). | `ChargeGenerationService.cs:72-116` |
| Tarife geçerliliği | Tarife satırı her zaman ayın 1'inde başlar (DB kısıtı). Karşılaştırmada 3/12 aylık dönem başı ayın 1'ine indirilir. Aylıkta tarih ayın 1'i değilse `ArgumentException`. | `LeaseRateConfiguration.cs:24` (`CK_SozlesmeTarifeler_GecerlilikAyBasi`); `LeaseRateSelectionPolicy.cs:138-155`; onayda `LeaseApplicationRules.cs:593-596` |
| Uzatma | 3/12'de yeni bitiş dönem sonu olmak zorunda; aylıkta serbest. Uzatma tarifesinin başı 3/12'de sonraki dönem başının ayı, aylıkta sonraki ay başı. | `LeaseApplicationRules.cs:406-461` (`:421-427`); `LeaseRateSelectionPolicy.cs:79-99` |
| Fesih | Fesih döneminin borcu kıstlanmaz. Sonraki dönemler iptal edilir. Aylıkta ilk iptal edilen fesih ayının 1'i + 1 ay; 3/12'de sonraki dönem başı. Ödenmiş borç korunur. | `LeaseService.cs:582-618`; `ChargeGenerationService.cs:625-663`; `ChargeRepository.cs:1002` |
| Yeniden üretim | Aylıkta başlangıç ayın 1'ine yuvarlanır. 3/12'de dönem ilk günü şart (`RegenerationStartNotPeriodStart`). | `ChargeGenerationService.cs:576-590` |
| TÜFE | Aylıkta yürürlük ay başı. 3/12'de yıldönümünü içeren dönem başı. Aynı kuralın LINQ kopyası ayrıca var. | `TufeIncreasePolicy.cs:10-34`; `LeaseRepository.cs:393-402`; `LeaseTufeIncreaseService.cs:208-257` |
| Grup sözleşmesi | Yalnız Monthly. | `LeaseApplicationRules.cs:177-181`; `LeaseGroupService.cs:737` |
| Kira dışı kalem | 3/12'de yasak ya da NotCharged; aylıkta serbest (`!= Monthly` kontrolleri). | `LeaseApplicationRules.cs:157-158`; `LeaseRateFreezeService.cs:83-88,646-650` |
| Dönem tutarı | `birim × (int)BillingPeriod`. | `LeaseRateFreezeService.cs:110-111` |
| Etiket | `periodMonths > 1` → "dd.MM.yyyy – dd.MM.yyyy", değilse "MMMM yyyy". 7 DTO, kiracı paneli ve hatırlatma e-postası bunu kullanır. | `BillingPeriodLabel.cs:9-14`; `ChargeDetailDto.cs:29`, `ChargeListItemDto.cs:20`, `PaymentCandidateDto.cs:16`, `PaymentDetailDto.cs:32`, `PaymentListItemDto.cs:25`, `TenantDebtReminderEmailViewModel.cs:20`, `RegenerationDtos.cs:20` |
| DB | `Sozlesmeler.FaturalamaDonemi int NOT NULL DEFAULT 1`, `CHECK IN (1,3,12)`. Borçta tekillik `(LeaseId, PeriodStart)`; ayın 1'i varsayımı yok. | `LeaseConfiguration.cs:19-21,34`; migration `20261217131934_AddReferenceRatesTenantTypeLeaseBilling.cs:14-20,69-72`; `ChargeConfiguration.cs:40-43,65` |

**Sonuç:** Kodda "aylık mı" sorusu, ay sayısı (`periodMonths <= 1` / `> 1`) üzerinden soruluyor. Çapalı aylık da 1 aydır. Bu yüzden ay sayısıyla ayırt edilemez; ayrım için ayrı bir bilgi gerekir.

`BillingPeriodPolicy` 1 ay ile matematiksel olarak doğru çalışır:
- `GetPeriodStart/End/Index` geneldir.
- 31 Ocak çapasında dönemler 31.01, 28.02, 31.03 olur; kayma yok.
- 1 ay için testi yok (3 aylık için `BillingPeriodPolicyTests.cs:19-35`).

## 3. Tasarım seçimi

| | (a) Enum'a yeni değer (`MonthlyAnchored`) | (b) Ayrı kolon (dönem çapası) |
|---|---|---|
| Ay sayısı | `(int)` cast'ler (~40 yer src'de, 9 view'da, araçta `DesisImporter.cs:834`) yanlış ay sayısı okur. Unutulan biri derleme hatası vermeden yanlış dönem üretir. | `BillingPeriod` 1/3/12 aynen kalır, cast'lere dokunulmaz. |
| `!= Monthly` kontrolleri | Yeni değer "3/12 gibi" davranır: kira dışı kalem, grup, vade kilidi, view'lar (`Details.cshtml:650,711`, `Index.cshtml:131`, `TenantLease/Index.cshtml:65`, `Space/Tree.cshtml:741`). Hepsi tek tek gözden geçirilmeli. | Bu kontroller değişmeden takvim/çapalı ayrımına bakmaz. Yalnız karar verilen yerlerde (Bölüm 5) çapa dikkate alınır. |
| DB | `CHECK IN (1,3,12)` genişler (drop+add). | Yeni kolon `NOT NULL DEFAULT` takvim. CHECK'e dokunulmaz. |
| Dokunulan dosya | ~25–30, hepsi davranış kararı | ~25. Mantık yerleri aynı, sessiz hata riski yok. |
| Risk | Yüksek | Orta |

**Öneri (b).** Kolon: `Sozlesmeler.DonemCapasi`, enum `BillingAnchor { CalendarMonth = 1, StartDay = 2 }`, varsayılan 1. Anlamı yalnız Monthly için geçerlidir; 3/12'de her zaman StartDay sayılır.

Uygulama tekniği:
- Bugün `int periodMonths` alan politikalar ve dallar tek bir değer nesnesi alır. Örnek: `BillingSchedule(int Months, bool Anchored)`; `IsCalendarMonthly = Months == 1 && !Anchored`.
- `periodMonths <= 1` / `> 1` dalları `IsCalendarMonthly` / `!IsCalendarMonthly` olur.
- Çapalı aylık böylece **3/12 aylıkla aynı yoldan** gider; yeni hesap kodu yazılmaz.

## 4. Etki tablosu

Zorluk: D düşük, O orta, Y yüksek. "Karar" sütunu Bölüm 5'e bağlanır.

### 4.1 Borç üretimi ve dönem çekirdeği

| Yer | Gereken | Zorluk | Karar |
|---|---|---|---|
| `ChargePeriodPolicy.cs:29,39` | Dallanma `periodMonths` yerine çizelgeye göre yapılır. Çapalı → `BillingPeriodPolicy(1)`. | O | — |
| `ChargeProrationPolicy.cs:28` | Çapalı aylıkta kıst kuralı. | O | K2 |
| `ChargeGenerationService.cs:72-116` | Çapalı aylık, stale/fark dalına (3/12) girer. | O | K7 |
| `ChargeGenerationService.cs:576-590` | Yeniden üretim başlangıcında 3/12 kuralı (dönem ilk günü şart). | D | — |
| `ChargeGenerationService.cs:625-641` | Fesihte ilk iptal = sonraki dönem başı (3/12 dalı). | D | K8 |
| `ChargeDueDatePolicy.cs:13-20` | `FixedDayOfMonth` çapalıda vadeyi dönemden önceye atar (21.10 dönemi, gün 5 → 05.10). | O | K4 |
| `LeaseRateSelectionPolicy.cs:138-155` | Çapalı aylıkta dönem başı ayın 1'ine indirilir (3/12 gibi). Yoksa 21'inde `ArgumentException`. Her takvim ayında en çok bir çapalı dönem başı olduğundan ay bazlı eşleme yeterli. | D | K9 |
| `LeaseRateSelectionPolicy.cs:79-99` (`EffectiveMonthForExtension`) | 3/12 dalı. | D | — |
| `FrozenRateAmountPolicy.cs:48`; `StatisticsService.cs:108-115` | `periodMonths > 1` ise dönem başı ile tarife seçimi. Çapalıda aynı dal kullanılmazsa 21'inde başlayan dönem yanlış aya bakar. | O | — |
| `ChargeConfiguration.cs:40-43` | Değişiklik gerekmez. | — | — |

### 4.2 Yaşam döngüsü

| İşlem | Yer | Gereken | Zorluk | Karar |
|---|---|---|---|---|
| Uzatma doğrulama | `LeaseApplicationRules.cs:421-427` | Yeni bitiş dönem sonu şartı çapalıya da uygulanır mı. | D | K7 |
| Uzatma tarife başı | `LeaseService.cs:538`; `LeaseGroupService.cs:409`; `LeaseRateFreezeService.cs:397-409` | 3/12 dalı; çapa geçilir. | D | — |
| TÜFE | `TufeIncreasePolicy.cs:10-34`; `LeaseRepository.cs:393-402` (LINQ kopyası, aylıkta `Day == 1`); `LeaseTufeIncreaseService.cs:208-257` | 3/12 dalı: yıldönümünü içeren dönem başı. LINQ kopyası ayrıca güncellenir. | O | K10 |
| Onay | `LeaseApplicationRules.cs:593-596` | Tarife ayın 1'inde başlar, çapalıda da geçerli. | D | — |
| Kira dışı kalem | `LeaseApplicationRules.cs:157-158`; `LeaseRateFreezeService.cs:83-88,646-650`; izin verilirse ayrıca `LeaseRateSelectionPolicy.cs:70-71` (`FirstMonthOneTime` başlangıç ayı karşılaştırması) | Çapalıda izin. | D | K5 |
| Grup | `LeaseApplicationRules.cs:177-181`; `LeaseGroupService.cs:737` | Çapalıda izin. | D | K6 |
| Dönem değişikliği kilidi | `LeaseService.cs:950-954` | Yalnız taslak/revizyonda. Yeni kolon da bu kilide girer. | D | — |
| Aktif sözleşmede vade güncelleme | `LeaseService.cs:640-643` (`UpdateDueDateAsync`, `POST Lease/UpdateDueDate`); `Details.cshtml:314` (`periodAy == 1` ise buton görünür); `ChargeGenerationService.cs:592-623` (`RecalculatePendingDueDatesAsync`) | Kilit yalnız `!= Monthly`'de; `IsDueDateRuleAllowedForPeriod` çağrılmıyor. Çapalı aylık onaydan sonra `FixedDayOfMonth`'a geçirilirse bekleyen borçların vadesi dönem başından önceye kayar (21.10 dönemi, gün 5 → 05.10). Servis ve view çapalıda da kilitlenmeli. | D | K4 |

### 4.3 Ödeme, hatırlatma, ana sayfa, raporlar

Güvenli, yani DueDate'e bağlı ve dönemden bağımsız:
- hatırlatma (`ChargeReminderService.cs:37-61`; `ChargeRepository.cs:970-982`)
- gecikme işaretleme (`ChargeRepository.cs:962-968`)
- kiracı paneli tutarları (`ChargeRepository.cs:875-936`; `TenantPanelService.cs:88-103`)
- ödeme dağıtımı, banka eşleme ve sanal POS: dönem eşlemesi bulunmadı
- borç detay view'ları (aralık gösteriyor)

| Yer | Etki | Zorluk | Karar |
|---|---|---|---|
| `BillingPeriodLabel.cs:9-14` ve 7 DTO + `TenantPanelService.cs:122` + hatırlatma e-postası | 21.10–20.11 borcu "Ekim 2025" görünür. Etikete çapa bilgisi taşınmalı. `PeriodMonths` projeksiyonları: `ChargeRepository.cs:34-46,174-187,297-310,418-420,678,740-752,825,913`; `ChargeReminderService.cs:111`; `PaymentAllocationRepository` 4 yer. | O | K11 |
| `HomeDashboardService.cs:156-161,172-177,186-224` | "Bu ay" ve trend kovaları `PeriodStart` ayına göre. Çapalı borç başladığı aya sayılır. 3/12'de bugün de böyle. | D | K12 |
| `HomeDashboardService.cs:43-48` | Dönem kartları `AmountOf(Monthly/Quarterly/Yearly)`. (b)'de çapalı aylık "Aylık" kartına girer. | D | — |
| `ChargeRepository.cs:130,261,500,535`; `RevenueShareReportQueries.cs:90-222`; `PaymentAllocationRepository.cs:363` | Yıl/ay filtresi ve rapor satırı `PeriodStart`'a göre. Yıl sınırını aşan dönem (21.12–20.01) başladığı yıla yazılır; 12 aylıkta bugün de böyle. | D | K12 |
| `PaymentAllocationRepository.cs:91-92` | Ödeme listesi dönem filtresi `PeriodStart`'a göre. | D | K12 |
| `Lease/Details.cshtml:1242` | Son ödenen dönem etiketi. | D | K11 |

### 4.4 Model, DB, form, araç

| Alan | Yer | Gereken | Zorluk |
|---|---|---|---|
| Entity/DB | `Lease.cs:35`; `LeaseConfiguration.cs`; yeni migration | `DonemCapasi int NOT NULL DEFAULT 1` + `CHECK IN (1,2)`. Canlıda mevcut satırlar takvim kalır. Canlı SQL `dotnet ef migrations script` ile Onur'a verilir. | D |
| DTO/ViewModel | `LeaseDetailDto`, `LeaseListItemDto`, `LeaseReviewDtos`, `LeaseRateFreezeDtos`, `CreateLeaseInput`/`CreateLeaseDraftInput`, `CreateLeaseViewModel.cs:24`, `LeaseReviewViewModels.cs:61`, `LeaseService.cs:262,282,360,403,919-987`, `LeaseController.cs:215,262` | Yeni alanın taşınması. | O |
| Doğrulama | `LeaseInputRules.cs:48-53`; `LeaseApplicationRules.cs:163-206`; `CreateLeaseViewModelValidator.cs:27`; `LeaseInputValidationRules.cs:62-76`; `LeaseReviewViewModelValidators.cs:23` | Çapa yalnız Monthly'de seçilebilir. Vade kuralı K4'e göre. Form ve servis birlikte değişir. | O |
| Form | `_LeaseForm.cshtml:14-19,117-155`; `_LeaseFormScripts.cshtml:58,70,111-122` | Seçenek ve kilitler. `Number(billingPeriod) > 1` ile kilitlenen vade kutusu, çapalı aylıkta da kilitlenir (K4). | O |
| Görünüm | `Lease/Details.cshtml:40,650-713`; `Lease/Index.cshtml:131-133`; `_LeaseApprovalTable.cshtml:77-79`; `TenantLease/*`; `Space/Tree.cshtml:741-743`; `Tenant/Details.cshtml:142-144,219` | Dönem adı ve etiket. | D |
| DESİS aracı | `DesisLeasePlanner.cs:32-39,82,107,190-192`; `DesisPlanModels.cs:83`; `DesisImporter.cs:720,834`; `DesisComparator.cs:49-63` | DESİS'te aylık hep başlangıç gününe bağlı, bu yüzden "Aylık" → çapalı aylık. `ExcludedMonthlyContracts {101}` kalkar. `:834`'teki kıst hesabı çizelgeyi kullanır. Comparator dönem başı anahtarıyla eşler; 101'in dönemleri eşleşmeli (veriyle doğrulanmadı, Bölüm 6). | O |
| Teknopark Excel aracı | `tools/KiraTakip.ExcelAktarim` (Desis dışı) | Grep'te `BillingPeriod`/`PeriodMonths` yok; sözleşme üretmiyor görünüyor. **Doğrulanmadı.** | — |

### 4.5 Testler

- **Değişmeden geçmeli** (mevcut aylık davranışın kanıtı): `ChargePeriodPolicyTests`, `ChargeProrationPolicyTests` (÷30, `:20`), `ChargeDueDatePolicyTests`, `BillingPeriodPolicyTests`, `BillingPeriodLabelTests`, `LeaseRateSelectionPolicyTests` (`:120`, `:263` ayın 1'i zorunluluğu), `FrozenRateChargeGenerationTests`, `BillingPeriodChargeGenerationTests`, `LeaseRateFreezeTests`, `LeaseTufeIncreaseTests`.
- **Güncellenecek:** `DesisLeasePlannerTests` (101 artık dışlı değil); yeni kolon için şema testi (`LeaseBillingPeriodSchemaTests` deseni).
- **Yeni:**
  - Birim: çapalı aylık dönem başı/sonu, 31 çapası ve Şubat, kıst, vade, tarife ayı eşlemesi.
  - Entegrasyon: onay (tüm dönemler), uzatma (stale/fark), fesih, yeniden üretim, TÜFE, etiket.
  - DESİS: 101 planlanır ve karşılaştırma eşleşir.

## 5. Karar soruları

Her soruda önerilen seçenek **kalın** yazılmıştır. "3/12 gibi" = bugün 3 aylık ve yıllıkta nasıl çalışıyorsa öyle.

| # | Soru | Seçenekler |
|---|---|---|
| K1 | Tasarım | **(b) ayrı kolon** · (a) enum değeri |
| K2 | Kısmi dönem tutarı (yalnız sonda oluşur) | **aktif gün ÷ dönemin gün sayısı (3/12 gibi, DESİS ile aynı)** · aktif gün ÷ 30 (takvim aylık gibi) |
| K3 | Ay sonu çapası (31 Ocak başlangıç) | **çapadan: 31.01, 28.02, 31.03 (3/12 gibi)** · başka kural |
| K4 | Vade | **3/12 gibi: dönem başı (PeriodStartOffset, gün 1); "ayın X'i" seçilemez; aktif sözleşmede vade güncelleme de kilitli** · offset serbest (dönem başı + N gün) · FixedDayOfMonth vadeyi bir sonraki aya taşır |
| K5 | Kira dışı kalemler (aidat vb.) | izin verilir (aylık gibi) · **yasak (3/12 gibi; ilk sürümde kapsam küçük kalır)** |
| K6 | Grup sözleşmesi çapalı aylık olabilir mi | **hayır (yalnız takvim aylık)** · evet |
| K7 | Uzatma | **3/12 gibi: yeni bitiş dönem sonu olmalı; kısa kalmış son dönem varsa U8 (stale/uzatma farkı)** · bitiş serbest |
| K8 | Fesih dönemi borcu | **bugünkü gibi: kıstlanmaz, sonraki dönemler iptal** · fesih gününe göre kıstlanır (tüm dönem türleri için yeni iş) |
| K9 | Tarife değişikliği hangi dönemden geçerli | **3/12 gibi: tarife ayında başlayan dönemden itibaren (21.11 dönemi, Kasım tarifesini alır)** · başka |
| K10 | TÜFE yürürlüğü | **3/12 gibi: yıldönümünü içeren dönem başı (aylık çapada yıldönümü dönem başına denk gelir)** · başka |
| K11 | Ekranda dönem gösterimi | **tarih aralığı "21.10.2025 – 20.11.2025" (3/12 gibi)** · ay adı "Ekim 2025" |
| K12 | Ana sayfa "bu ay", aylık rapor satırı, yıl filtresi, ödeme dönem filtresi | **dönemin başladığı aya/yıla göre (bugünkü 3/12 davranışı)** · bitişe göre · iki aya bölünür |
| K13 | Form | **"Aylık" seçilince ek seçenek: "Takvim ayı (1'inden)" / "Başlangıç gününe bağlı"; varsayılan takvim ayı** · ayrı dönem seçeneği "Aylık (başlangıç gününe bağlı)" |
| K14 | DESİS | **DESİS'te "Aylık" → çapalı aylık; 101 aktarılır, ödemeleri doğrudan eşleşir** · 101 elle girilir |

Not: K12'de "iki aya bölünür" seçeneği raporları ve ana sayfayı yeniden yazmayı gerektirir; 3/12 aylık bugün de bölünmüyor.

### 5.1 Onur'un kararları (2026-12-21/22)

- **K1 → sistem ayarı (kolon yok).**
  - Sistem Ayarları → Sözleşme bölümüne bir boolean ayar eklenir: "Aylık dönemler başlangıç gününe bağlı". Varsayılan kapalıdır, yani takvim ayı.
  - Ayar veritabanının tamamı için geçerlidir. Teknopark kapalı kalır; DESİS veritabanında aktarımdan önce açılır.
  - **Kilit:** Silinmemiş en az bir aylık sözleşme (taslak dahil) varsa ayar değiştirilemez. Ekranda gri görünür ve nedeni yazar; servis de değişikliği reddeder.
  - **Neden:** Dönemler uzatma, fesih, tarife, TÜFE ve etiket hesabında her seferinde yeniden hesaplanıyor. Ayar sonradan değişirse mevcut borçlarla örtüşmeyen dönemler oluşur.
- **K13 → formda ek seçim yok.** Ayar açıksa "Aylık" seçildiğinde kısa bir bilgi yazısı görünür: "Dönemler başlangıç gününe göre oluşur (ör. 21.10 – 20.11)." Ayar kapalıysa form bugünkü gibi kalır.
- **K4 → vade yapısı tüm dönem türlerinde değişir; bu, ayrı bir iş paketidir.**
  - **Gerekçe:** Vade, borcun başladığı günden önce olamaz. Bugünkü "her ayın X'i" kuralı (`ChargeDueDatePolicy.cs:13-20`) kısmi ilk ayda vadeyi dönem başından önceye atıyor. Örnek: 18.10 başlangıç ve X=5 olunca ilk dönemin vadesi 05.10 çıkıyor.
  - **Varsayılan:** Vade, dönemin ilk günüdür.
  - **İsteğe bağlı:** "Ödeme ek süresi (gün)", 0–30 arası; vade = dönem başı + N gün. Formda şu açıklama yer alır: "Borç dönem başında oluşur. Ek süre verirseniz kiracı bu süre boyunca gecikmeye düşmeden ödeyebilir."
  - "Her ayın X'i" kaldırılır. Mevcut sözleşmeler X−1 gün ek süreye çevrilir.
  - Bugünkü "dönemin X. günü" (PeriodStartOffset, X=1 dönem başı) de ek süreye çevrilir: N = X−1.
  - **Oluşmuş borçların vadesine dokunulmaz.** Yeni kural yalnız bundan sonra üretilen borçlara uygulanır.
  - Canlı veri için dönüşüm SQL'i `dotnet ef migrations script` ile üretilir; Onur kendisi çalıştırır.
- **K6 → grup sözleşmeleri de ayara uyar; istisna yok.** Gruptaki sorun "her ayın X'i" vadesinden kaynaklanıyordu, o kural K4 ile kalkıyor.
- **K2, K3, K5, K7, K8, K9, K10, K11, K12, K14 → tablodaki öneriler kabul edildi (2026-12-22).** K5 notu: ayar açıkken kira dışı kalemler ilk sürümde aylık kullanılamaz.

## 6. Doğrulanmamış noktalar (uygulama planında kontrol edilecek)

- `BillingPeriodPolicy` 1 ay ile çalıştırılarak test edilmedi; yalnız kod okundu.
- `ChargeGenerationService.cs:150-190,286-425,494-570,666+` (fark tahakkuku, kilit/sınıflama, Regenerate gövdesi) ayın 1'i varsayımı için satır satır okunmadı.
- `ChargeRegenerationPolicy`, `GetRegenerationCandidatesAsync` (`ChargeRepository.cs:998-1002`) çağıranlarının ayın 1'ine yuvarlama niyeti: `LeaseApplicationRules.cs:595`, `LeaseService.cs:715`, `LeaseRateFreezeService.cs:356`.
- TÜFE yıldönümünde 29 Şubat ve 31 çapası kenar durumları.
- `LeaseRateFreezeService.cs:243+` mağaza uyuşmazlığı döngüsü (ay bazlı).
- Mevcut takvim aylıkta ay ortasında biten sözleşme uzatılınca kıst borcun yeniden üretilmemesi (`ChargeGenerationService.cs:72-78` "varsa atla"). Bu bugünkü bir davranış; bu işin kapsamı değil, ayrıca bakılmalı.
- DESİS 101'in 120 dönem başının sistemin çapalı dönem başlarıyla birebir eşleştiği (veri; aktarım deneme çalıştırmasıyla doğrulanır).
- Rapor ve aylık rapor view'ının ay adı üretimi; Excel/PDF dışa aktarımları.
- Teknopark Excel aracında aylık varsayımı.

## 7. Sonraki adım

1. Onur K1–K14'ü karara bağlar.
2. Uygulama planı yazılır: paketler, dosya:satır, testler, migration ve canlı SQL. Opus denetiminden geçer.
3. Uygulama ve DESİS 101 aktarımı yapılır.
