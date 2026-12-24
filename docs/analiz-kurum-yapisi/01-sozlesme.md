# 01 — Sözleşme (Lease)

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; RULES, FREEZE, LGS ve TUFE ilgili aralıklarıyla okundu; `~` işaretli satırlar yaklaşık; JS dosyaları incelenmedi. Sentez: [00-sentez.md](00-sentez.md).
> Kök `src`. Kısaltmalar: APP=KiraTakip.Application\Services; LS=APP\Leases\LeaseService.cs; LGS=APP\Leases\LeaseGroupService.cs; RULES=APP\Leases\LeaseApplicationRules.cs; FREEZE=APP\Pricing\LeaseRateFreezeService.cs; TUFE=APP\Leases\LeaseTufeIncreaseService.cs; DOM=KiraTakip.Domain; REPO=KiraTakip.Infrastructure\Persistence\Repositories\Leases\LeaseRepository.cs; WEB=KiraTakip.Web.

**Önemli sonuç:** Lease kodunda kuruma/kategoriye bakan if/switch yok (DESİS, Teknopark, Kamu, Üniversite desenleri tarandı). Bugünkü farklar iki şeye bağlı: sözleşme alanı `BillingPeriod` (1/3/12) ve global ayar `Lease.AnchoredMonthlyPeriods`. 3/12 aylık dönem teknoparkta da seçilebiliyor.

## 1. Harita
- LS (1151 satır), tekil sözleşme: taslak :248, taslak güncelle :341, revizyondan gönder :384, revizyon iste :428, taslak sil :449, onay :479, uzatma :510, fesih :585, ek süre güncelle :623, teminat, yeniden üretim :682, önizleme :732.
- LGS (808), paylaşımlı grup: oluştur :48, güncelle :104, gönder :197, sil :247, onay :280, uzatma :349, fesih :441, yeniden yapılandır :466, doğrulama :625.
- RULES (708), ortak kurallar: başvuru doğrulama (:60-166), ön tahsis/kilit `PlaceAsync` :207, uzatma denetimi :404, aktivasyon :537.
- FREEZE (695): tarife dondurma planı (:50-108), karar doğrulama (:113-170), uzatma/yeniden üretim (:390-540).
- TUFE (272): bekleyen/önizle/uygula/atla. `LeaseExpirationService`: Active → Ended.
- DOM\Leases: statik politikalar (Lifecycle, ApplicationLifecycle, InputRules, SchedulePolicy, GroupPolicy, BillingPolicy, NumberPolicy, RateSelection, Tufe, RentIncrease). DOM\Charges\BillingSchedule.cs.
- Entity `Lease`: LeaseGroupId, TenantId, LeaseNo, Status, IsKdvApplied, IsRentFree, PaymentGraceDays, BillingPeriod, IsTufeIncreaseEnabled, PerformanceBondAmount, Start/End, Termination*, Description, RowVersion; Areas, ActivityLog, LeaseRates, ReviewHistory. `LeaseRate` satır başına KDV, yöntem, birim değer, kaynak tutar.

## 2. Kural envanteri
| Kural | Yer | Sınıf | Gerekçe |
|---|---|---|---|
| Tarih aralığı, ek süre 0-30 | RULES:60-68; DOM\Leases\LeaseSchedulePolicy.cs | ORTAK (sınır 30 kurum adayı) | Ek süre sözleşme alanı, sistem ayarı değil |
| Alan: aktif, kiralanabilir, iç içe değil, kapsam | RULES:95-118 | ORTAK | |
| Kiracı var ve kapsamda; faturalanan m² yetkisi | RULES:120-156 | ORTAK | |
| Durum makinesi (Draft/Revizyon/Active), tek kademe onay | DOM\Leases\LeaseApplicationLifecycle.cs; LeaseLifecycle.cs | KATEGORİ ADAYI | Kamuda ek onay olabilir |
| Zorunlu belge olmadan onay yok | RULES:588 | ORTAK (tür listesi veri) | |
| Ücretli sözleşmede pozitif kira | RULES:603; FREEZE:113-116 | ORTAK | |
| Bedelsiz sözleşmede kira yok | DOM\Leases\LeaseBillingPolicy.cs | ORTAK | |
| Dönem seçenekleri 1/3/12 | DOM LeaseInputRules; WEB\Views\Lease\_LeaseForm.cshtml:14,112 | KATEGORİ ADAYI | Herkese açık |
| Dönem başlangıç gününe çapalı aylık | DOM\Charges\BillingSchedule.cs:9-10 | AYAR, KATEGORİ ADAYI | |
| 3/12 ve çapalıda kira dışı kalem yasağı (K5/S18) | RULES:159-162, :192-204; FREEZE:83-88, :653-657 | AYAR + dönem; KATEGORİ ADAYI | Aynı koşul 3 yerde farklı yazılmış |
| Dönem bedeli = tarife birimi × ay sayısı | FREEZE:90, :110-111 | KATEGORİ ADAYI | Tarife birimi aylık varsayımı |
| 3/12 ve çapalıda uzatma bitişi dönem sonu | RULES:~418-425 | AYAR + dönem | |
| Süresi dolmuşta yeni bitiş ≥ bugün | RULES:431 | ORTAK | |
| Grup yalnız aylık | RULES:184 | ORTAK (grup özelliği KATEGORİ ADAYI) | DESİS'te grup yok (plan-desis-genisletme.md:240,272) |
| Grup: en az 2, m² toplamı = alan, ortak tarihler | DOM\Leases\LeaseGroupPolicy.cs | ORTAK (özellik aç/kapa) | |
| TÜFE işareti yalnız süre > 1 yıl | RULES:186 | ORTAK (aday) | |
| TÜFE: yıl dönümü, önceki ay oranı, yalnız kira, elle uygula/atla | DOM\Leases\TufeIncreasePolicy.cs:8,21; TUFE:249,264 | ORTAK (aday) | |
| Fesih: yalnız Active, tarih aralıkta, ileri tahakkuk iptali | LS:585-621 | ORTAK | Ceza, teminat iadesi yok |
| Sözleşme no `SZL-000000` | DOM\Leases\LeaseNumberPolicy.cs; LS:1109; LGS:~713 | KURUM ADAYI | Üretici iki kopya |
| Teminat, ek süre değişimi | LS:623-680 | ORTAK | |
| Ön tahsis dönüştür/kaldır, kök kilidi | RULES:207-330 | ORTAK | |

Ön tahmin değerlendirmesi:
- KDV: hesap ortak (VatPolicy, satır bazlı KdvRate). DESİS'te %0 sözleşmeler veri farkı (plan:421).
- TÜFE: oran ve artış ortak, ama yürürlük tarihi `BillingSchedule`'a bağlı (TUFE:~218; TufeIncreasePolicy.cs:28-34); takvim farkı TÜFE'ye de geçiyor.
- "Fark sözleşmede başlar": kısmen doğru. Asıl eksen **faturalama takvimi**; sözleşme, tahakkuk, TÜFE ve istatistiği birlikte kesiyor.

## 3. Koda gömülü izler
- Ayar: KiraTakip.Application\Settings\SystemSettingDefinitions.cs:46,:106. Aylık sözleşme varken kilitli (SystemSettingService.cs:~70-76; REPO AnyMonthlyAsync ~:915).
- Ayarı okuyanlar: LS:62,67,~541,~814; LGS:~409; RULES:159,~419; FREEZE:399; TUFE:60,64,~218; REPO:~398 (SQL). Sınırda: ChargeGenerationService.cs:197, StatisticsService.cs:109-111.
- UI metni: _LeaseForm.cshtml:121-126; GroupForm.cshtml:101-103.
- Sabit: `BorcTipiConsts.Kira` (RULES:195; FREEZE:84,660).
- DB adı: BranchDatabaseGuard.cs:13.
- "teknopark" yalnız Help; Ege adresleri SpaceSeedData.cs:16,125-176.
- `OnlinePaymentEnabled` lease servislerinde okunmuyor; FREEZE `EnsurePaymentStoresAsync` (~:185) ilişkisi doğrulanmadı.

## 4. Base servis adayı
1151 satırlık LS kurum başına türetilmemeli. Ortak iskelet LS/LGS/TUFE'de tek kalsın; kurum farkı RULES + FREEZE (virtual hook) ve ayrı bir takvim arayüzünde toplansın. Aksi halde tekil ve grup akışı için iki türetme ağacı oluşur.

Ayrı strateji: `interface ILeaseBillingRules { BillingSchedule ScheduleOf(BillingPeriod p); IReadOnlyList<BillingPeriod> AllowedPeriods { get; } }`

Hook taslakları (RULES/FREEZE):
- `protected virtual Task ValidateInstitutionRulesAsync(LeaseApplicationContext c)` (RULES:~163).
- `protected virtual bool IsChargeAllowed(LeaseChargeContext c)` — üç K5 kopyasını birleştirir.
- `protected virtual decimal ToPeriodAmount(PeriodAmountContext c)` (FREEZE:110).
- `protected virtual void EnsureExtensionEndDate(ExtensionDateContext c)` (RULES:~418).
- `protected virtual Task EnsureApprovalPreconditionsAsync(LeaseApprovalContext c)` (RULES:~588).
- `protected virtual TufeSchedule ResolveIncrease(TufeContext c)` → (Anniversary, EffectiveFrom, RegenerationStart, ReferenceMonth).
- `protected virtual string FormatLeaseNo(int sequence)`.
- `protected virtual Task OnTerminatingAsync(LeaseTerminationContext c)` — ihtiyaç doğarsa.
- `LeaseCapabilities(AllowedPeriods, GroupLeasesEnabled, TufeEnabled, NonRentAllowedByPeriod, ...)` DTO'su `LeaseFormSettingsDto`'nun (LeaseQueryDtos.cs:157) yerine geçebilir; UI ve servis aynı kaynaktan okur.

## 5. Ön yüz değişim noktaları
- _LeaseForm.cshtml: dönem :14,:112-126; ek süre :137-139; teminat :130-132; TÜFE :144-150; bedelsiz :153-154.
- _LeaseFormScripts.cshtml: `tufeAllowed` :47, ek süre 0-30 :58, dönem özeti :63-65. _LeaseGroupFormScripts.cshtml:57,131.
- _LeaseKindChoice / LeaseController.cs:161 (grup seçeneği).
- GroupForm.cshtml:93-111, GroupRestructure.cshtml, Group.cshtml.
- Details.cshtml: ek süre :295-303, teminat ve TÜFE :312-313, ek süre modalı :1278. _TufeIncreaseCard.cshtml:14 ("12 aylık ortalama TÜFE" sabit). _LeaseApprovalTable.cshtml:77-79.
- TenantLease\Details.cshtml:150-230, :401-402; TenantLease\Index.cshtml:60-67.
- Bayrağı view modele basan yerler: LeaseController.cs:749,:849; LeaseController.Group.cs:425,:435.

## 6. Riskler
- DI proxy yalnız `ImplementationType` dolu kayıtları sarıyor (Infrastructure\Transactions\ServiceCollectionExtensions.cs:23-28); factory lambda transaction'ı sessizce kaybettirir. `AddScoped<ILeaseService, XLeaseService>()` biçimi korunmalı (ApplicationModule.cs:75-78,84,97).
- TÜFE bekleme kuralı hem DOM politikasında hem SQL'de kopya (REPO:~392-405); hook SQL'i etkilemez.
- Takvim bilgisi tahakkuk ve istatistikte de okunuyor; yalnız Lease'i bölmek tutarsızlık üretir.
- LS ve LGS uzatmada neredeyse aynı gövde (LS:510-583, LGS:349-440); önce ortaklaştırılmalı.
- Kilit sırası ve çoklu `SaveChanges` (RULES:207-230; LS:~290-320): hook'lar kilit sırasını değiştirmemeli (LockOrderArchitectureTests).
- `RegenerateAsync` başlangıcı ayın 1'ine yuvarlıyor (LS:712); FREEZE:~412 dönem başını ayrıca hesaplıyor.
- Test: dört dosya servisleri `new` ile kuruyor; tests altında 63 dosya bu servis adlarını anıyor.
- `tools\KiraTakip.ExcelAktarim\Desis\DesisImporter.cs:716` `ILeaseService` çözüyor; araç aynı kurum parametresini almalı.
- Global ayar ile kurum sınıfı birlikte yaşarsa iki doğruluk kaynağı.

## 7. Açık sorular
1. Bir kurulum = tek kurum mu? Ege teknoparkı ve Ege Üniversitesi ayrı kurulum mu?
2. 3/12 aylık dönem teknoparkta açık kalacak mı?
3. `Lease.AnchoredMonthlyPeriods` ayar mı kalacak, kurum sınıfına mı taşınacak?
4. Kira dışı kalem yasağı kamu kuralı mı, dönem hesabının teknik kısıtı mı?
5. Paylaşımlı grup kamuda olacak mı?
6. Kamuda onay, fesih, uzatma için farklı adım/belge (ihale, encümen kararı) var mı?
7. TÜFE referansı ve artış zamanı tüm kurumlarda aynı mı?
8. Sözleşme no biçimi ve ek süre üst sınırı kuruma göre değişecek mi?
