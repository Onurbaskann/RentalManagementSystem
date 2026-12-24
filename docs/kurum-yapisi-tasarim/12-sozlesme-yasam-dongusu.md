# R2 — Sözleşme yaşam döngüsü (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> Kök `src\KiraTakip.Application\Services\`. LS=`Leases\LeaseService.cs`, LGS=`Leases\LeaseGroupService.cs`, RULES=`Leases\LeaseApplicationRules.cs`, FREEZE=`Pricing\LeaseRateFreezeService.cs`, TUFE=`Leases\LeaseTufeIncreaseService.cs`.

**Sonuç:** Faturalama takvimi dışında bugün **açılması gereken yeni kural arayüzü yok**. Kuruma göre değiştiği kanıtlanan tek şey izinli dönem listesi (S4), o da takvim arayüzüne ait. Önce tekil/grup kopyaları birleştirilmeli.

**Düzeltmeler**
- `LeaseApprovalService` ve `RegenerationEngine` diye sınıf yok. Onay `LeaseService.ApproveAsync` + `LeaseApplicationRules.ActivateAsync`'te, yeniden üretim `LeaseService.RegenerateAsync` + `ChargeGenerationService.RegenerateAsync:497`'de.
- `docs/analiz-kurum-yapisi` eskimiş: 00-sentez V4 ve 01'deki "kira dışı kalem yasağı, 3 kopya" kodda yok (S5 uygulandı). RULES/FREEZE satır numaraları kaymış.

## (a) Servisler

| Servis | Satır | Bağımlılık | Çağırdığı statik policy'ler |
|---|---|---|---|
| LS (:38-59) | 1151 | 21: lease, leaseRate, lineItem, chargeType*, tenant*, chargeGen, uow, statistics, reviewHistory, document, documentType*, appUser, currentUser, rules, documentService, scope, clock, preAlloc, opPolicy, approver, permissions | LeaseInputRules, Schedule, PreAllocationPreviewInputRules, SpaceOccupancy, PreAllocation, ApplicationLifecycle, Lifecycle, RateSelection, BillingSchedule, RentIncrease, Number, Occupancy |
| LGS | 808 | 16: group, lease, leaseRate, document, appUser, chargeGen, rules, statistics, depositRefund, currentUser, scope, uow, clock, approver, permissions, opPolicy | ApplicationLifecycle, Lifecycle, InputRules, Group, Number, RateSelection, BillingSchedule, RentIncrease |
| RULES | 689 | 14: lease, leaseRate, chargeType, tenant, chargeGen*, document, documentType, reviewHistory, scope, lock, preAlloc, clock, rateFreeze, opPolicy | InputRules, Schedule, Lifecycle, SpaceTree, BillingSchedule, BillingPeriod, RentIncrease, RateValue, LeaseRate (liste tam olmayabilir) |
| FREEZE | 683 | 8: lease, leaseRate, chargeType, tenant, spaceRateResolver, storeRouting, clock, opPolicy | LeaseBilling, BillingPeriod, BillingSchedule, RateSelection, LeaseRate, RateValue, ChargeComposition |
| TUFE | 272 | 10: lease, leaseRate, chargeType, referenceRate, chargeGen, rules, scope, clock, uow, opPolicy | Lifecycle, Tufe, BillingSchedule, RateSelection |
| `LeaseExpirationService` | 65 | 4 | kurum kararı yok |

\* Enjekte edilmiş ama kullanılmıyor (dosyada tek geçiş, ctor). Kurum işinden bağımsız silinebilir.

`Web\Authorization\LeaseApproverPolicy.cs` yalnız izin okuyor; kurum farkı rol/izin verisiyle çözülür.

## (b) Karar noktaları

| Nokta | Bugünkü kural (dosya:satır) | Kuruma göre fark kanıtı |
|---|---|---|
| İzinli dönemler | 1/3/12 herkese açık: RULES:163-176, `LeaseInputRules.IsValidBillingPeriod` | **Kanıtlı** (S4=B). Takvim arayüzü |
| Kiracı kategorisi → tarife | FREEZE:81-82 `tenant.TenantCategoryId` | **Kanıtlı** (S6=B) ama gizli varsayılan kategoriyle çözülür; arayüz gerekmez |
| Grup: yalnız aylık, TÜFE yok | RULES:177-180; LGS:731 | Kanıtsız. Ortak kural (plan-desis-genisletme.md:272, S20) |
| Grup özelliğinin açık olması | LGS tamamı | Kanıtsız. DESİS'te grup verisi yok; bu "kamuda yasak" demek değil (S7 açık) |
| Grup payları (en az 2, m² toplamı) | LGS:665 `LeaseGroupPolicy` | Kanıtsız |
| Önceki grup: borç ve depozito | LGS:603-617; depozito kontrolü `DummyDepositRefundStatusService` ile hep "iade edildi" | Kanıtsız |
| TÜFE izni | süre > 1 yıl: RULES:181-184; `LeaseInputRules.cs:48-49` | Kanıtsız. DESİS için eklendi ama ortak |
| TÜFE yıldönümü, referans ay, yalnız kira | TUFE:213-264; `TufeIncreasePolicy` | Kanıtsız. DESİS "12 aylık ortalama" diyor (plan:227) |
| Onay belgeleri | RULES:569, 627-640; `DocumentType.Required` | **Veri farkı**, kod değil (`DesisImporter.cs:216-224`) |
| Teminat | isteğe bağlı bilgi alanı: LS:250, 663-680 | Kanıtsız |
| Muafiyet (bedelsiz) | RULES:494-497; `LeaseBillingPolicy.cs:7` | Kanıtsız. DESİS hep `false` |
| Kesilmeyecek (NotCharged) | kira için yasak: FREEZE:147-153, 509-520 | Kanıtsız. Kural ortak |
| Ücretli sözleşmede kira > 0 | RULES:581-584 | Kanıtsız |
| Ek süre 0-30 | `LeaseSchedulePolicy.cs:11`; LS:626-630 | Kanıtsız. DESİS 0 |
| Onay tek kademe, fesih koşulu | LS:479-498, 597-605 | Kanıtsız (S8 açık) |
| Sözleşme no | LS:1109-1121; LGS:713-719 | Kanıtsız |

**Takvim çağrı noktaları:** LS:541; LGS:409; RULES:400-406; FREEZE:106-107, 394-409; TUFE:60, 64, 218-223; `ChargeGenerationService.cs:583-596`.

## (c) Template method

| Metot | Tek kurum adımı var mı | Değerlendirme |
|---|---|---|
| `EnsureBillingTerms` (RULES:163) | Evet | Saf ve static. Yalnız S4 için; takvim arayüzünden liste okumak yeterli |
| `EnsureRequiredDocumentsAsync` (:627) | Ayrılabilir | Fark veriyle çözülüyor, hook gereksiz |
| `EnsureExtensionAllowedAsync` (:385) | Yalnız takvim | Doluluk ve alan kontrolleri ortak |
| `ActivateAsync` (:518) | Tek adım yok | Doğrulama → belge → tarife planı → mağaza kilidi → uygulama sırası iç içe. İleride ek onay şartı gelirse :569 civarı tek nokta |
| `PlaceAsync` | Hayır | Kilit sırası ve yeniden okuma; dokunulmamalı |
| `ExtendAsync` / `ExtendGroupAsync` | Hayır | Kilit, kapsam, ara `SaveChanges`, tahakkuk sırası |
| `TerminateAsync`, `RegenerateAsync` | Yalnız takvim | Fark `ChargeGenerationService` içinde |
| TÜFE `ApplyAsync` / `PlanAsync` | Yalnız takvim | |
| FREEZE `BuildPlanAsync` | `ToPeriodAmount` | Takvim konusu |

Servis kalıtımı önerilmiyor: LS'nin ctor listesi her kurum sınıfında tekrarlanır ve tekil/grup için iki ayrı ağaç oluşur.

## (d) Kopyalar

| Mantık | Yerler | Birleşir mi |
|---|---|---|
| Uzatma gövdesi (eski/yeni tutar, tarife, KDV, günlük) | LS:528-567 ↔ LGS döngüsü (:349-439) | **Evet.** Tek "bir sözleşmeyi uzat" yardımcısı; kilit, yetki ve tahakkuk çağrıda kalır. Grupta önce tüm üyeler doğrulanıyor, sıra korunmalı |
| Uzatma önizleme | LS:573-583 ↔ LGS:311-330 | Ortak kısım zaten RULES'ta |
| Fesih uygulaması ve tarih aralığı | LS:601-616 ↔ LGS:577-601 | Evet |
| Sözleşme no üretimi | LS:1109-1121 ↔ LGS:713-719 | Evet, küçük |
| `ResolveActorAsync` | LS:1095-1107 ↔ LGS:795-807 | Evet |
| "Kira satırı mı" kontrolü | FREEZE:648, 681; TUFE:264; RULES:486-491 | Evet, tek domain metodu |
| Takvim kurma (`BillingSchedule.From` + ayar) | yukarıdaki noktalar | Takvim arayüzüyle |
| Sahiplik / RowVersion kontrolü | LS:1061-1093 ↔ LGS:761-793 | Hayır; farklı varlık |

## (e) Öneri
**Şimdi:** R2 için yeni arayüz açma; servisler takvim arayüzüne bağlansın, izinli dönem listesi de oradan gelsin. Uzatma, fesih, no üretimi ve "kira satırı" kopyalarını birleştir; önce tekil ve grup davranışını kilitleyen testler.

**Ertele:** onay ön koşulu kuralı (S8); grup aç/kapa (profil yeteneği, S7); sözleşme no biçimi; TÜFE kuralı; teminat zorunluluğu; kurum başına boş lease sınıfları (zincir yalnız gerçek farkı olan arayüzde).

## (f) Açık sorular
1. Kamuda paylaşımlı grup sözleşme olacak mı? Olacaksa 3 aylık/yıllık gerekir mi?
2. Kamuda onay, uzatma ya da fesih için ek adım veya belge (encümen, ihale) var mı?
3. Kamuda kesin teminat zorunlu mu?
4. Kamuda TÜFE serisi (12 aylık ortalama) teknoparktakiyle aynı mı?
5. Sözleşme no biçimi kuruma göre değişecek mi?
6. İrtifak/inşaat sözleşmeleri (aktarılmayan 5 kayıt) ileride sisteme girecek mi? Girecekse "otomatik tahakkuk yok" gerçek bir kamu farkı olur.
