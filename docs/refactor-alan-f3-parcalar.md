# Alan hiyerarşisi F3 — parça kartları

Spec: [`refactor-alan-hiyerarsisi.md`](refactor-alan-hiyerarsisi.md) §4.2–4.3, §5.5, §6.4–6.5, §11 F3. Plan onayı: Onur, 2026-12-01.

**Kural (Onur, 2026-12-01):** Analiz/spec'te karşılığı olan konuda soru sorulmaz, karşılık yazılıp uygulanır. Soru yalnız analizde boşluk varsa ve o boşluğu gösteren satırla sorulur. Canlı veri: K62 — F3 migration'ı yalnız şema; dev DB drop+update+seed (S-11); canlı taşıma (açık sözleşmelerin tarifelerinin dondurulması dahil) F6 sonrası ayrı betik.

| Parça | İçerik | Durum |
|---|---|---|
| R1 | `LeaseRateSelectionPolicy`, `ChargeCompositionPolicy`, `LeaseRateSource` + birim testleri | ✅ opus ONAY |
| R2 | Şema: `LeaseRate` (S-1), `SozlesmeTarifeler` genişler, `TahakkukKalemDetaylari`, izli iptal kolonları, kalem unique/nullable; migration `FreezeLeaseRatesAndChargeDetails`; davranış değişmedi | ✅ opus ONAY, 1743/1743 |
| R3 | Dondurma ve onay: `ResolveForFreezeAsync` yıla düşmez (K55), `LeaseRateFreezeService`, onay önizlemesi + modal (eksik tarife, K70), K34, çok alanlı onay açıldı (uzatma R5'e kadar kapalı); `RateHierarchyService` zaten ağaç + clock | ✅ opus ONAY, 1762/1762 |
| R4a | Aylık üretim yalnız dondurulmuş satırlardan (`SelectForMonth`), detay → kalem (`ChargeCompositionPolicy`), sözleşmeli tahakkukta `AlanId` boş (S-15 bitti); dondurulmuş satırlar silinmez; uzatma yeni fiyatı `EffectiveMonthForExtension` ayından yazar; seed sözleşmeleri dondurulur; onaylı sözleşmede fiyatlı yeniden üretim R5'e kadar açık hatayla reddedilir | ✅ opus ONAY, 1782/1782 |
| R4b | Tahakkuğu okuyanlar: kapsam (`ChargeRepository.ApplyScope`), mağaza çözümü (ilk detay alanı), arama/filtre, ekranlar; fatura "N alan" kırılımı | ✅ opus ONAY, 1789/1789 |
| R4c | Codex F3R4-01: gösterilen aylık tutar (`StatisticsService`, detay/liste/kiracı özeti) dondurulmuş satırlardan, tüm alanlar, `SelectForMonth`; uzatma kira artışı kaydı eski/yeni tutarı kendi aylarından; formül `FrozenRateAmountPolicy` (üretimle ortak); başlamamış sözleşmede gösterim ayı = max(bugün, başlangıç ayı); taslak ve satırsız sözleşme canlı yolda | ✅ opus ONAY, 1797/1797 |
| R5a | Yeniden üretim motoru (korunan / izli iptal / silinecek, B05 zinciri, S-4 sırası, kilitler, fiyatlı yeniden üretim K64 pencereleri) ve fesih K63; önizleme servisi | ✅ opus ONAY (1 RED turu), 1820/1820 |
| R5b | Uzatma: alan × borç tipi önizleme (eski donmuş / güncel ağaç), satır bazında özel fiyat, `EffectiveMonthForExtension`, çok alanlı kilit kalkar, kural "alanlar aktif ve Kiralanabilir", grup | ✅ opus ONAY (2 düzeltme turu), 1843/1843 |
| R5c | Ekranlar: uzatma/yeniden üretim önizleme modalları, fesih sonucu listesi; form önizlemesi canlı çözümden çıkar | ✅ opus ONAY, 1857/1857 |
| R6 | Elle borç (K57): sözleşmeliyse alan sözleşme alanlarından biri, `AlanId` boş + tek detay (`SozlesmeTarifeId` boş), kök kilit; sözleşmesizse bugünkü gibi; form alanları sözleşmeye göre sınırlı; seed uyarlandı; `GetDefaultLineItems` 7 form izninden biriyle açık | ✅ opus ONAY, 1879/1879 |
| R7 | Kabul testleri (`F3AcceptanceTests`: Firma C 400/500, Failed kartlı ayda yeni fiyatlı tahakkuk + Σ detay = kalem; diğer maddeler R4a–R5a testlerinde), yeniden üretim önizlemesi karar almaz (Onur kararı), `UpsertFrozenFromMonthAsync` silindi, doküman | ✅ opus ONAY ×2 + birleşik son denetim ONAY, 1886/1886; Codex R7 düzeltmeleri sonrası 1888/1888 |

## R7 ve F3 kapanışı (2026-12-02)

- Kabul eşlemesi: Firma C → `F3AcceptanceTests` (yeni); çok alanlı 34.500 → `FrozenRateChargeGenerationTests.MultiArea_ShouldComposeSingleLineWithTwoDetails`; K64 → `RegenerationEngineTests.Regenerate_WithPriceFromJune_ShouldKeepForwardAugustRow`; Failed/Pending/kısmen ödenmiş ay → `RegenerationEngineTests` (:163, :187, :204) + `F3AcceptanceTests`; Σ detay = kalem → `FrozenRateChargeGenerationTests`, `ChargeCompositionPolicyTests`, `F3AcceptanceTests`.
- R5 notu (a) kapandı: yeniden üretim önizlemesi fiyat kararı almaz (ekran hiç göndermiyordu); `EnsureDecisionsValid` ve `RegenerationRateLineDto` New* alanları silindi. Karar doğrulaması yalnız asıl yeniden üretimde (`LeaseRateFreezeService.ValidateExtensionDecisions`). R5 notu (b) kapandı: `UpsertFrozenFromMonthAsync` silindi.
- Açık (F4/tarayıcı): R6 notundaki liste gösterimi; ekranlar tarayıcıda denenmedi (Onur tüm fazlar bitince). Canlı veri taşıma F6 sonrası ayrı betik (K62).

## Codex R7 / F3 kapanış denetimi (2026-12-02)

- F3R7-01 (Yüksek, K38/K51): varsayılan uzatmada değişmiş tarife uygulanmıyordu ("Tarifeyi güncelle" kutusu; izinsiz kullanıcı hep eski fiyatla uzatıyordu). Düzeltme (Onur onayı): `UpdateRate` uzatma (tekil+grup) ve yeniden üretimden tamamen kalktı; güncel ağaç tarifesi her zaman yazılır; özel fiyat yine `Lease.OverrideRate` ister (`OverrideRateForbidden`); `RateDecisionsWithoutRateUpdate` silindi. Arayüz: karar hücresi herkese görünür; izinsiz kullanıcı yalnız "Kesilmeyecek" seçer; ağaçta kira tarifesi yoksa izinsize uyarı, gönderim kapalı. Testler: izinsiz tekil uzatma 400→500 (Aralık 32.000, Ocak 2027 40.000), grup uzatması. Bir RED turu (izinsiz kullanıcıya Kesilmeyecek).
- F3R7-02 (Orta, K64): yeniden üretim önizlemesi korunan sonraki dönemi gösterir (`RegenerationRateLineDto.Next*`, "{Ay} ayından itibaren … korunur" / "kesilmeyecek (korunur)"); K64 testi 500'ü önizlemede doğrular; Kesilmeyecek ileri satır testi.
- Ek (denetimde bulundu, Onur "şimdi düzeltelim"): uzatma penceresi Özet'i yeni aylık kirayı tarife tablosundan alır (sunucu satır başına `CurrentMonthlyAmount`; girilen özel fiyat/Kesilmeyecek istemcide; tablo yüklenmediyse "—"); TÜFE özete ayrıca eklenmez.
- Her iş opus ONAY + birleşik son denetim ONAY; tam paket 1888/1888. Tarayıcıda denenmeli: izinsiz kullanıcıyla uzatma/yeniden üretim, Özet'in tablo ile değişmesi.

## Codex R6 denetimi (2026-12-02)

- F3R6-01 (Orta): kapsam dışı sözleşmede elle borç POST'u statü/varlık sızdırıyordu → kapsamlı kök listesi boşsa kilitten önce ve sonra `MANUAL_CHARGE_LEASE_NOT_FOUND`; iş kuralı hataları ancak sonra. Test: kapsam dışı feshedilmiş ve olmayan sözleşme aynı yanıt, sıfır yazım.
- F3R6-02 (Orta): yönetici/kiracı tahakkuk detayında sözleşmeli elle borcun alanı görünmüyordu → `ChargeLineItemDto.ShowsSingleArea` (ManualInput + tek detay), iki detay sayfasında alan adı/yolu.
- F3R6-03 (Düşük): elle borç formu yardım metni düzeltildi.
- opus ONAY, 1885/1885.

## R6 notları

- Düşük (R7/F4): sözleşmeli elle borç listede sözleşmenin en küçük Id'li alanıyla görünür (ör. B'ye yazılan borç "A (+1 alan)"), detaydaki alanla değil; K57 "sözleşme faturası gibi" ile tutarlı. Tarayıcı denemesinde bakılacak.
- Kilit için `ILeaseApplicationRules` yerine doğrudan `ISpaceLockRepository` + `SpaceTreePolicy.GetRootId` (LeaseService.cs:770 ile aynı yol).

## R2 notları (R3+ için)

- Taslakta formdaki özel fiyat (borç tipi başına, form değişmedi) sözleşmenin her alanı için aynı değerle `LeaseSpecific` satırı olarak yazılır (`EffectiveFrom` = başlangıç ayı, `FrozenAt` boş). Onayda eksik satırlar ağaçtan doldurulur (R3).
- Düşük (R3): `LeaseRateRepository.cs:97-101`, `LeaseRepository.cs:218-219, 667-668`, `LeaseGroupRepository.cs:56-57` projeksiyonları `Min(LeaseAreaId)`'yi değeri null satırları da sayarak alıyor; `GetRateAsync`/`GetRatesAsync` null'ı önce eliyor. NotCharged satırı yazılmaya başlayınca iki taraf ayrışır → önce null'ı ele, sonra Min.
- Düşük: `LeaseRepository.cs:869-871` çıkan alanın tarifelerini soft-delete filtresiyle buluyor; soft-deleted tarife satırı varsa `LeaseArea` hard-delete Restrict FK'ya takılır. Bugün ulaşılamaz (silinmiş sözleşme düzenlenemez).
- Düşük: Migration `Down` eski `(SozlesmeId, BorcTipiId)` unique'ini geri kurar; çok alanlı veride düşer. K62/S-11 ile kabul.
- Migration `Up` dolu DB'de düşer (yeni zorunlu FK/check); K62 gereği beklenen, canlı taşıma ayrı betik.

## Codex R5 denetimi (2026-12-01)

- [GEÇERSİZ — Codex R7, UpdateRate kalktı] F3R5-01 (Orta): `UpdateRate=false` iken karar/`RateOverrides` gelirse yeniden üretim, uzatma ve grup uzatması `LeaseErrorCodes.RateDecisionsWithoutRateUpdate` ile reddeder; engine'deki doğrulamasız karar yazma yolu silindi. Fiyat yazan tek yol `LeaseRateFreezeService.WriteRowAsync` (onay, uzatma, yeniden üretim) + taslak şablonu + seed.
- [GEÇERSİZ — Codex R7] F3R5-02 (Orta): karar düğmeleri disabled fieldset dışına alındı (yalnız `updateRate` ile etkin). Tarayıcıda denenmeli.
- F3R5-03 (Düşük): önceki kaynak LeaseSpecific ise özel fiyat girişi güncel tarife olsa da eski özel fiyatla dolu gelir (K38/K54).
- opus ONAY, 1865/1865. R7'ye düşük notlar: (a) yeniden üretim önizlemesindeki `EnsureDecisionsValid` (`ChargeGenerationService.cs:~377-422`) ortak plan doğrulamasıyla ayrışıyor (ekran önizlemeye karar göndermiyor; yalnız doğrudan servis çağrısı) — önizleme ortak plan doğrulamasını kullanmalı ya da karar almamalı; (b) `ILeaseRateRepository.UpsertFrozenFromMonthAsync` artık çağrılmıyor, silinmeli.

## R5c notları

- GET önizlemeler (partial): `Lease/ExtensionPreview` (`Lease.Extend`), `Lease/GroupExtensionPreview` (`Lease.ExtendGroup`), `Lease/RegenerationPreview` (`Charge.Regenerate`); hepsi `Lease.Module` altında. Özel fiyat alanı yalnız `Lease.OverrideRate` ile görünür; sunucu `CanOverrideRate`'i izin servisinden alır.
- Yeniden üretim imzası zorunlu (null → `RegenerationPreviewChanged`; boş string = korunan yok, kilit altında yeniden hesaplanıp karşılaştırılır).
- Fesih / grup feshi / yeniden yapılandırma sonrası korunan aylar uyarı bandında (dönem + tutar, K63).
- [KAPANDI — R6] Düşük (R5c öncesinden): `GetDefaultLineItems` yalnız `Lease.Create`/`Lease.RestructureGroup` ile açık; UpdateDraft/ResubmitRevision/EditGroup formları da çağırıyor. Yalnız UpdateDraft verilen özel rolde kalemler gelmez; seed'de pratikte kırılmıyor. R6 izin işinde ele alınabilir.
- Tarayıcıda denenmedi: uzatma (tekil/grup, tarifesiz satırda seçim zorunlu, özel fiyat, TÜFE), yeniden üretim (üç grup, fiyatlı akış, önizleme değişti uyarısı), ödemeli aylı fesih/grup feshi/yeniden yapılandırma uyarısı.

## R5b notları

- Uzatma ve fiyatlı yeniden üretim ortak plan (`LeaseRateFreezeService.BuildRatesAsync/ApplyRatesAsync`): her alan × borç tipi güncel ağaç tarifesi; kararsız satıra o yazılır; ağaçta yoksa karar zorunlu (K55); "kesilmeyecek" yalnız tarifesi bulunamayan, KIRA olmayan satırda (K70); özel fiyat `CanOverrideRate` ister; KIRA 0 / pasif kira tipi onaydaki gibi engel.
- **Tarife yılı kararı:** `freezeYear` = işlemin yapıldığı yıl (`clock.Today.Year`), yürürlük ayının yılı değil. Dayanak: K51 "onay günü" ve spec §6.4 "onay yılı / uzatma yılı / yeniden üretim yılı". Ör. Kasım 2026'da yapılan, Ocak 2027'de başlayan uzatma 2026 tarifesini alır.
- Uzatma kuralları: tüm alanlar aktif ve Kiralanabilir, doluluk tüm alanlar için (kendi sözleşmesi/grubu hariç); "birim türü değişmediyse" kuralı kodda zaten yoktu; `MultiSpaceApprovalDisabled` kalktı.
- K34 uzatmada tekrar kontrol edilmez (onaydan sonra K35 yönlendirme tarafı korur).
- **[KAPANDI — R5c]** Ara durum (R5c'ye kadar): uzatma ve yeniden üretim önizlemeleri serviste hazır, controller/ekran bağlı değil; mevcut form borç tipi başına `RateOverrides` gönderir (tüm alanlara çoğaltılır).

## R5a notları

- Sınıflar (`ChargeRegenerationPolicy`): Korunur = Paid, PaymentAllocation var ya da Failed/Cancelled dışı kart işlemi (Pending/Unknown/Approved — Approved spec'te yok, temkinli); İzli iptal = kartlar hepsi Failed/Cancelled ya da `ReplacesChargeId` dolu (B05); Silinir = hiçbiri.
- "Sözleşme tahakkuk kilidi" (spec §6.5 adım 2) ayrı kilit olarak yok: arka plan aylık üretim işi yok; üretimi çağıran tüm yollar (onay, uzatma, fesih, yeniden üretim) `LockLeaseRootsAsync` alıyor. Kalem kilitleri Id artan; adaylar kilitten sonra yeniden okunur.
- Ödeme yarışı (opus RED): ödeme yolları kalem kilidinden sonra `IsChargeCancelledAsync` ile tekrar bakar (yönetici, kiracı, online başlatma). Online sonuç yolu: Approved'a yalnız Pending/Unknown'dan geçilir, o aylar Korunur. Test `Concurrency/RegenerationPaymentRaceTests.cs`.
- **[KAPANDI — R5c]** Ara durum (R5c'ye kadar): önizleme imzası (`ProtectedSignature`) null gelirse kontrol atlanır (sınıflama yine kilit altında yapılır); controller bağlanınca zorunlu. Fesihte korunan aylar listesi servisten döner ama ekranda gösterilmez; `RestructureGroupAsync` listeyi atıyor.

## R4b notları

- Kapsam (F3 geçici): sözleşmeli tahakkuk, sözleşme alanlarından biri kapsamdaysa görünür (`ChargeSpaceQueries`, `ChargeService.GetDetailsAsync` `SpacePaths`). F4 "tümü"ne geçerken ikisi birlikte değişir.
- Düşük (F4): kapsam `Lease.Areas` soft-delete filtresiyle okunur; sözleşmeden çıkarılıp silinen alana yalnız yetkili kullanıcı o alanın geçmiş tahakkukunu göremez (fail-closed, sızıntı yok). F4 "tümü" kuralında ele alınmalı.
- Mağaza çözümü: `SpaceId` → en küçük `LeaseAreaId`'li detay → sözleşmenin ilk alanı (`ChargeLineItemRepository` `SpaceIdForRouting`).

## R4a notları

- **[KAPANDI — R4b]** Ara durum (R4b bitene kadar): sözleşmeli tahakkukta `Charge.SpaceId` boş; `ChargeRepository.ApplyScope` (`:956`, `charge.Space != null`) yüzünden kapsamlı (global olmayan) kullanıcı sözleşmeli tahakkuku görmez (fail-closed). Etkilenenler: `ChargeRepository.cs:222` alan filtresi, `:269/:644/:703` projeksiyonları, `ChargeLineItemRepository.cs:88,112` ödeme mağazası çözümü (alan yoksa yalnız genel yönlendirme).
- **Ara durum (R5'e kadar):** onaylı sözleşmede fiyat güncellemeli yeniden üretim açık hatayla reddedilir (`Lease.RegenerateRateUpdateUnavailable`); fiyatsız yeniden üretim çalışır. R5 önizlemeli yeniden üretimi getirir (K53, K64, K66).
- Ay ortası biten sözleşme uzatılınca yeni fiyat sonraki aydan (K54); bitiş ayının kalan günleri faturalanmaz — R4a öncesinden kalan davranış, ayrı konu.
- Seed: `freezeYear` = sözleşme başlangıç yılı (dev tarihleri geçmişte; K55 onay yılı kuralı gerçek onay yolunda geçerli).

## R3 notları

- **[KAPANDI — R4a]** Ara durum (R4 bitene kadar, Önemli): onay dondurulmuş satırları yazıyor ama aylık üretim hâlâ eski zincirden çözüyor (`LeaseRateRepository.GetRateAsync/GetRatesAsync` yalnız `LeaseSpecific`). Sonuç: NotCharged yok sayılır ve başka yılın genel tarifesine düşülebilir; çok alanlıda yalnız ilk alan faturalanır (onaydaki 34.500 faturayla uyuşmaz); onay sonrası tarife değişimi faturaya yansır (K51 ihlali). R4 bitmeden çok alanlı onay sunuma/canlıya açılmaz. R4 testi: "NotCharged satırı olan ayda kalem üretilmez", "onay sonrası tarife değişince fatura dondurulmuş fiyattan".
- Taslak onay sayfası, önizleme hata atarsa açılmaz (kiracı yok, m²'si 0 alanda m² tarifesi gibi uç durumlar; eski hesapta da vardı).
- **Codex denetimi R1–R3 (2026-12-01):** tek bulgu F3R-01 (Orta): K34'te çözülemeyen mağazalar (pasif, hesapsız) null'a çöküp "aynı" sayılıyordu. Düzeltme: karşılaştırma yönlendirmenin hedef mağaza Id'siyle (`IPaymentStoreRoutingRepository.GetResolutionCandidateAsync`); mağaza aktifliği/hesap ödeme anının konusu; iki alanda da yönlendirme yoksa geçer (yeni kural yok). 3 test, opus ONAY, 1766/1766. Codex: başka engel yok.
- Test yardımcısı `tests/KiraTakip.Tests/Support/LeaseRateFreezing.cs` (R4a): üretimden önce dondurur; eksik KIRA'ya 1000 TL yazar (tutar iddiası olan testler kendi satırını kurar).
- Test yardımcısı `tests/KiraTakip.Tests/Support/ApprovalDecisions.cs`: KIRA dışı eksiklere NotCharged verir; testler seed borç tiplerinin `IsActive`'ine kalıcı olarak dokunmaz (sınıf transaction'ı içinde ve rollback'li değişiklik serbest; DB testleri tek koleksiyonda sırayla koşar).
