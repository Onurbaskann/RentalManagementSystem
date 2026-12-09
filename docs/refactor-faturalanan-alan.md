# Sözleşmede faturalanan alan: analiz ve uygulama planı

**Durum:** F1 (`1f2abf1`) ve F2 tamam; F2 ve birleşik son Opus denetimi ONAY (2026-12-09). F2 commit ve tarayıcı denemesi Onur'da. **Dal:** `alan-hiyerarsisi`, taban `fe1ad36`.

## 1. Gereksinim (Onur kararları, 2026-12-09)

- Alan tanımı fiziksel m² tutar (`Space.Area`). Doluluk buna göre gösterilir; kısmen faturalanan alan **tamamen dolu** görünür.
- Tekli sözleşmede **her alan için ayrı faturalanan m²** girilir (`LeaseArea.RentedArea`, kolon `KiralananAlan`). Varsayılan değer fiziksel alandır. Üst sınır yoktur, değer > 0 olmalıdır.
- Faturalanan alan yalnız başvuru aşamasında değişir: taslak ve revizyon istenmiş başvuru. Onaylanıp aktif olunca değiştirilemez. Uzatma ve yeniden üretim de değiştirmez.
- Değiştirmek için ayrı izin gerekir. Yetkisiz kullanıcı kutuyu kilitli görür. Servis, **kayıtlı değerden** farklı bir değeri reddeder; yeni seçilen alanda kayıtlı değer fiziksel alandır. Başkasının girdiği farklı değer korunur.
- Ek onay mekanizması yoktur; değer taslak onayına dahildir. Onaylayan, alan başına "Fiziksel X · Faturalanan Y" görür.
- Değişiklik başvuru geçmişine yazılır: alan, eski ve yeni değer, kullanıcı, zaman. Her kaydetmede bir kayıt düşülür.
- Kaydetme anında, fiziksel alandan farklı tüm satırları listeleyen bir sorumluluk onay penceresi açılır. Pencere silme onayı gibidir ve veritabanına yazılmaz.
- Tüm m² bazlı borç tipleri faturalanan alanı kullanır.
- Raporlarda doluluk fiziksel alanı, gelir ve tahakkuk faturalanan alanı kullanır.
- Kiracı portalı fiziksel alanı göstermez, yalnız faturalanan alanı gösterir.
- Kapsam dışı: paylaşımlı grup (grup payı mekanizması aynen kalır) ve Excel aktarımı. K67 geçerlidir: açık sözleşmesi olan alanın m²'si değişmez.

## 2. Mevcut durum (kod haritası)

### 2.1 Veri ve yazım
- Yeni kolon gerekmez. `KiralananAlan` satır başına zaten var. Tek yazım noktası `LeaseRepository.ReplaceLeaseAreasAsync` ([LeaseRepository.cs:1006](../src/KiraTakip.Infrastructure/Persistence/Repositories/Leases/LeaseRepository.cs#L1006)). Metot her çağrıda `RentedArea` değerini verilen değerle yazar ve `Snapshot*` alanlarını güncel tanımdan yeniler.
- **Asıl sorun:** Tekli taslak oluşturma ve düzenleme her kayıtta kiralanan alanı fiziksel alanla yazıyor: `(space, space.Area)` ([LeaseService.cs:277](../src/KiraTakip.Application/Services/Leases/LeaseService.cs#L277), [:897](../src/KiraTakip.Application/Services/Leases/LeaseService.cs#L897)). Düzenleme ve revizyon akışları (`UpdateDraftAsync`, `ResubmitRevisionAsync`) ortak `ApplyApplicationChangesAsync` metodunu kullanıyor.
- Tekli DTO'lar (`CreateLeaseDraftInput`, `UpdateLeaseDraftInput`, `ResubmitLeaseRevisionInput`) yalnız `SpaceIds` taşıyor. `ValidateApplicationDataAsync` içindeki `rentedArea ?? space.Area` ([LeaseApplicationRules.cs:121](../src/KiraTakip.Application/Services/Leases/LeaseApplicationRules.cs#L121)) tek bir değeri her alana uyguluyor; bu parametre bugün yalnız grup akışından geliyor.
- Onay (`ActivateAsync`, [LeaseApplicationRules.cs:456](../src/KiraTakip.Application/Services/Leases/LeaseApplicationRules.cs#L456)) kayıtlı `RentedArea` değerini koruyor, `SnapshotArea` alanını ise onay anındaki fiziksel alanla yeniliyor. Bu doğru: fiziksel anlık değer onayda sabitlenir.
- Uzatma, yeniden üretim, fesih ve ön tahsis dönüşümü `RentedArea`'ya dokunmuyor.

### 2.2 Hesaplar
- Tahakkuk, dondurma, uzatma önizlemesi ve sabit fiyat override toplamı zaten `RentedArea` kullanıyor.
- **Çok alanlı sözleşmede tutarsızlıklar:** Bugün her alanın faturalanan değeri fiziksel alana eşit olduğu için bu yerler sorun çıkarmıyordu; değerler farklılaşınca hata verir.
  - `StatisticsService` tek sözleşme aylık tutarı ilk alanın değerini alıyor (`GetRentedAreaAsync`, satır 49 ve 186). Toplu sürüm (satır 120–135) toplamı kullanıyor ama fiziksel alanı ilk alandan alıyor.
  - `ChargeGenerationService` önizlemesi (satır 490–531) ilk alanın değerini, sözleşmesiz yolda ise `space.Area` kullanıyor.
  - `LeaseService.RegenerateAsync` override doğrulaması (satır 650–652) ilk alanın değerini alıyor. Başvuru doğrulaması ise toplamı kullanıyor (satır 128).
- **Sabit tutarlı borç tipleri:** `LeaseRatePolicy.CalculateMultiplier` ([LeaseRatePolicy.cs:17](../src/KiraTakip.Domain/Leases/LeaseRatePolicy.cs#L17)), m² bazlı olmayan ve sözleşmeye özel olmayan tarifeyi `RentedArea / Space.Area` oranıyla ölçekliyor. Bu kural grup payı için yazılmış. Tekli sözleşmede faturalanan alan değişince sabit ücretler de ölçeklenir (bkz. §4 Karar 1).
- Raporlar: Kodda "dolu m²" ya da "m² başı gelir" raporu yok. Doluluk alan sayısıyla, gelir payı tutarla hesaplanıyor. Değişiklik gerekmez; ileride eklenecek raporlar §1'deki kurala uyar.

### 2.3 Ekranlar
- Tekli form: "Kiralanan toplam alan" salt okunur ([_LeaseForm.cshtml:40-44](../src/KiraTakip.Web/Views/Lease/_LeaseForm.cshtml#L40)). Alan seçimi `space-tree-picker.js` ve `_SpaceTreePicker.cshtml` ile yapılıyor. Önizleme tutarı toplam fiziksel alanla çarpılıyor (`_LeaseFormScripts.cshtml:86-87`, `_LeaseLineItemFields.cshtml:37`).
- Grup formunda elle girilen alan örneği var (`_LeaseGroupMembersCard.cshtml:58`).
- Onay önizlemesi `Draft.cshtml:63-65` yalnız tek m² gösteriyor.
- Sözleşme detayı `Details.cshtml:188` başlıkta fiziksel alanı, satır 510–518'de yüzölçümü ve kiralanan alanı gösteriyor.
- Portal: `TenantLease/Details.cshtml:33-39, 132, 431`. Tekli sözleşmede `RentedArea ?? SpaceArea` gösteriliyor; grup metni olduğu gibi kalır. Tahakkuk detayı, e-posta ve dashboard m² göstermiyor. `TenantLeaseController.cs:57` özet hesabına `SpaceArea` gönderiyor; uygulamada doğrulanacak.
- Onay penceresi: `_ConfirmDialog.cshtml` ve `site.js:53-75` (`$store.confirm.ask`) yalnız başlık ve mesaj destekliyor; satır listesi için genişletilmesi gerekir.

### 2.4 İzin ve geçmiş
- İzin deseni: `PermissionCatalog.Lease.OverrideRate`. Controller izni `HasPermissionAsync` ile okur ve DTO'ya `CanOverrideRate` olarak verir; servis bayrağa göre reddeder (`LeaseController.cs:473, 495`). Yeni izin eklenirken dokunulacak yerler: sabit, `ActionDefinitions`, `InternalAll` (PermissionCatalog.cs:77, 93, 401), seed rol listesi (SeedDataService.cs:~3122), `docs/permission-catalog.md`, `PermissionTests`. `UpdateDueDate` izni migration gerektirmeden eklenmişti.
- Geçmiş: `LeaseReviewHistory` (`SozlesmeIncelemeGecmisleri`) tablosunda ActionType, From/To durum, `Explanation`, kullanıcı ve tarih var. Alan başına eski/yeni değer için ayrı kolon yok.

## 3. Tasarım

1. **DTO:** Tekli başvuru girdilerine alan başına satır eklenir: `LeaseSpaceAreaInput(int SpaceId, decimal BilledArea)` listesi. İzin bayrağı `CanEditBilledArea`, `CanOverrideRate` gibi controller'dan gelir. Faz 2 tek DTO kuralına uyulur.
2. **Servis kuralı:** Her alan için kayıtlı değer belirlenir. Alan başvuruda zaten varsa kayıtlı `RentedArea`, yeni seçildiyse fiziksel alan kullanılır.
   - Girdi yoksa kayıtlı değer korunur.
   - Girdi kayıtlı değerden farklıysa ve izin yoksa iş hatası verilir (`Lease.BilledAreaForbidden`, alan anahtarı korunur).
   - Değer ≤ 0 ise mevcut `Lease.RentedAreaRequired` hatası verilir.
   - Kural aynı zamanda servis kuralıdır; formdaki kilit tek başına yetmez.
3. **Yazım:** `LeaseService.cs:277/897` çözülen alan başına değeri `ReplaceLeaseAreasAsync`'e verir. Metodun imzası zaten `(space, rentedArea)` alıyor; değişmez.
4. **Doğrulama:** `ValidateApplicationDataAsync` tekli akışta alan başına değerlerle çalışır. Override toplamı (satır 128) alan başına değerlerin toplamını kullanır. Grup akışının tek değerli yolu aynen kalır.
5. **Geçmiş:** Mevcut `LeaseReviewHistory` tablosuna yeni bir eylem tipi eklenir: `BilledAreaChanged`. Değişen her alan için ayrı bir kayıt yazılır. `Explanation` içeriği şu biçimde olur: "Ofis A-104: 7,00 → 5,00 m²". Enum int olarak saklandığı için migration gerekmez. Taslağın ilk oluşturulmasında fiziksel alandan farklı girilen değer de aynı biçimde kaydedilir.
6. **Tutarlılık düzeltmeleri:** `StatisticsService` (tek ve toplu), `ChargeGenerationService` önizlemesi ve `RegenerateAsync` doğrulaması alan başına `RentedArea` ile ve aynı kuralla çalışır: alan başına tutar toplanır, override için m² toplamı kullanılır.
7. **İzin:** `Internal.Lease.EditBilledArea`, görünen adı "Faturalanan Alanı Değiştir". Kataloga, `InternalAll`'a (sistem yöneticisi), seed'e, dokümana ve teste eklenir. Bu yeni bir uç nokta değil, mevcut taslak POST'larının içindeki alan düzeyinde bir izindir. Risk rozeti listesine (`PermissionTreePickerViewModelFactory`) eklenir.
8. **Form:** Seçilen her alanın satırında bir faturalanan m² kutusu bulunur. Varsayılan değer fiziksel alandır; izin yoksa kutu salt okunurdur. Altında toplam faturalanan m² görünür. Önizleme tutarı faturalanan toplamla hesaplanır. Taslak yeniden açıldığında kayıtlı değerler forma gelir (`LeaseDraftAreaDto.RentedArea` zaten okunuyor ama forma taşınmıyor).
9. **Onay penceresi:** `$store.confirm` isteğe bağlı bir satır listesiyle genişletilir. Kaydetmede fiziksel alandan farklı satır varsa tek bir pencere açılır: "Ofis A-104 · Fiziksel 7 m² · Faturalanan 5 m²". Kullanıcı sorumluluğu onaylar. Değer fiziksel alana geri döndürülmüşse pencere açılmaz.
10. **Onaylayan ve iç ekranlar:** `Draft.cshtml` ve `Details.cshtml` alan başına "Fiziksel X · Faturalanan Y" gösterir; fark varsa satır vurgulanır.
11. **Portal:** Tekli sözleşmede yalnız `RentedArea` gösterilir, `?? SpaceArea` yedeği kaldırılır. Grup metni aynen kalır. `TenantLeaseController.cs:57` özet hesabı kontrol edilir.

## 4. Kararlar (Onur, 2026-12-09)

1. **Sabit ücret yalnız paylaşımlı grupta oranlanır.** Oranla ölçekleme grup payı için tasarlanmıştı, ama kod grup ile tekil sözleşmeyi ayırt etmiyordu; tekilde oran yalnız 1 olduğu için fark görünmüyordu. `LeaseRatePolicy.CalculateMultiplier` metoduna "sözleşme grupta mı?" bilgisi (`LeaseGroupId` dolu mu) eklenir:
   - m² bazlı borç tipinde çarpan faturalanan m²'dir.
   - Sözleşmeye özel fiyatta çarpan 1'dir.
   - Grupta olmayan sözleşmede sabit ücretin çarpanı **1**'dir.
   - Gruptaki sözleşmede sabit ücretin çarpanı faturalanan ÷ fiziksel orandır; bugünkü davranış aynen kalır.

   Beş çağıran bu bilgiyi geçirir: tahakkuk, dondurma planı, uzatma önizlemesi, istatistik ve tahakkuk önizlemesi. Sözleşmesiz önizlemede tekil sözleşme varsayılır.

   Örnek: Tarifede 1.000 TL sabit ücret, alan 7 m², faturalanan 5 m². Tekil sözleşmede ücret 1.000 TL kalır. Grupta 5 m² pay için 714,29 TL olur.
2. **İzin:** Kataloğa ve izin ağacına eklenir. SuperAdmin (görünen adı "Sistem Yöneticisi") tüm izinlere zaten sahiptir. Onur, izni rollere yönetim ekranından verir.

## 5. Uygulama fazları

Her fazda bir yazma ajanı (sonnet) ve bir denetçi (opus) çalışır. İki yazma ajanı olduğu için sonda birleşik bir son denetim yapılır. DB testleri yalnız `DBTeknoPark_Test` ile çalışır. Migration beklenmiyor.

| Faz | Kapsam | Ana dosyalar |
|---|---|---|
| F1 · Servis ve izin | §3 madde 1–7. Karar 1'e göre `LeaseRatePolicy` değişikliği. Testler | `LeaseReviewDtos.cs`, `LeaseService.cs`, `LeaseApplicationRules.cs`, `StatisticsService.cs`, `ChargeGenerationService.cs`, `LeaseRatePolicy.cs`, `LeaseReviewActionType` enum, `PermissionCatalog.cs`, `SeedDataService.cs`, `docs/permission-catalog.md`, testler |
| F2 · Ekranlar | §3 madde 8–11. Controller eşlemesi ve izin bayrağı. F1'den devredilen iki iş: izni `PermissionTreePickerViewModelFactory` risk rozeti listesine eklemek ve `_LeaseReviewTimeline.cshtml` içine `BilledAreaChanged` etiketini ("Faturalanan alan değişti") eklemek | `LeaseController.cs`, `_LeaseForm.cshtml`, `_LeaseFormScripts.cshtml`, `_LeaseLineItemFields.cshtml`, `_SpaceTreePicker.cshtml`, `space-tree-picker.js`, `_ConfirmDialog.cshtml`, `site.js`, `Draft.cshtml`, `Details.cshtml`, `TenantLease/Details.cshtml`, ilgili ViewModel'ler |

### Kabul testleri (F1)
- Taslakta farklı değer yazılır ve düzenleme ile revizyonda korunur. Bugün ezilen akış, regresyon testiyle sabitlenir.
- İzinsiz kullanıcının farklı değeri reddedilir. İzinsiz kullanıcı, başkasının girdiği farklı değeri koruyarak taslağı kaydedebilir.
- Yeni eklenen alan fiziksel alanla başlar; çıkarılan alanın satırı silinir.
- Onayda `RentedArea` korunur, `SnapshotArea` fiziksel alana sabitlenir. Uzatma ve yeniden üretim değeri değiştirmez. Aktif sözleşmede değiştirme yolu yoktur.
- Değer ≤ 0 reddedilir.
- Değişen her alan için geçmiş kaydı oluşur.
- m² bazlı tahakkuk faturalanan alanla hesaplanır. Sabit ücret Karar 1'e göre hesaplanır. Çok alanlı sözleşmede istatistik, önizleme ve yeniden üretim doğrulaması alan başına değerle çalışır.
- Grup akışı değişmez: mevcut grup testleri.
- İzin kataloğu testi. `ServiceInputArchitectureTests` geçer; yeni imza eklenmez.

### Kabul (F2)
- Derleme ve Web testleri geçer.
- Onur tarayıcıda dener: form kilidi, onay penceresi, onay önizlemesi, sözleşme detayı ve portal.

## 6. F1 sonucu (2026-12-09)

- Uygulandı: alan başına `BilledAreas` + `CanEditBilledArea` (opsiyonel; Web değişmeden eski davranış), kayıtlı değer kuralı ve `Lease.BilledAreaForbidden`, taslak/revizyonda ezilme düzeltmesi, `BilledAreaChanged = 7` log, sabit ücretin yalnız grupta oranlanması (`isInLeaseGroup`), çok alanlı istatistik/önizleme/yeniden üretim tutarlılığı, `Internal.Lease.EditBilledArea` izni. Kullanılmayan `GetRentedAreaAsync`/`GetRentedAreasAsync` silindi.
- Plandan sapma (Onur onayı): enum kolon yorumu `HasComment` ile üretildiği için yalnız yorum değiştiren migration `20261209093559_BilledAreaChangedComment` eklendi. Canlı script `canli-BilledAreaChangedComment.sql`, `canli-RemoveSpaceFlags.sql` sonrasında çalıştırılır.
- Seed: izin "Tesis ve Operasyon" geliştirme rolüne de verildi; Onur kalmasını kabul etti.
- Testler: ilgili set 454/455; tek hata (`RestructureGroup_ShouldTerminateOldAndOpenLinkedDraftGroup`) tek başına tekrar koşuda geçti. Yeni `LeaseBilledAreaTests` ve ek tahakkuk/politika testleri.
- Opus denetimi ONAY. Düşük notlar: yeniden üretim için faturalanan alan testi yok (kod alanlara dokunmuyor); revizyonda izinli değişiklik ayrıca sınanmıyor (aynı ortak metot); fiziksel alan doğrulama ile kilit arasında değişirse log eski değeri baz alır (K67 nedeniyle pratikte olmaz).
- Bilinçli bırakılan: dondurulmamış çok alanlı taslakta tarife hâlâ birincil alandan çözülüyor (eski davranış, yalnız taslak önizlemesi).

## 7. F2 sonucu (2026-12-09)

- Uygulandı: form alan başına faturalanan m² (izinsizde kilitli ve gönderilmez), toplam faturalanan m² ve önizleme, sorumluluk onay penceresi (`$store.confirm` satır listesi), Draft/Details "Fiziksel · Faturalanan" ve fark vurgusu (grupta "Kiracı payı", vurgusuz), timeline etiketi, risk rozeti, portalda tekilde yalnız faturalanan alan. Controller izin bayrağını her POST'ta sunucuda okur.
- Testler: F2 seti 377/377; düzeltmeler sonrası 48/48. Opus F2 ve birleşik son denetim ONAY.
- Bilinçli bırakılan: Details çok alanlı sözleşmede yalnız ilk alanı gösterir (önceden de böyle); JS önizlemesi çok alanlı tekilde sabit ücreti bir kez sayar, servis alan başına (eski fark).
- Onur kararı (2026-12-09): onay penceresi yalnız değer bu ekranda değiştirildiğinde açılır (sayfa açılışındaki/kayıtlı değerden farklı ve fiziksel alandan farklı). Kaldırılıp yeniden seçilen alan kayıtlı değeriyle geri gelir.
- Kayıtlı m² düzeltmesi (2026-12-09, Codex bulgusu): taslak/revizyon formu doğrulama hatasıyla yeniden gösterilince çıkarılıp geri seçilen alan fiziksel değerle geliyordu. Kayıtlı değerler POST değerlerinden ayrı tutuluyor (`SavedBilledAreas`, `[BindNever]`, yalnız DB'den); picker kutuya POST ?? kayıtlı ?? fiziksel, karşılaştırmaya kayıtlı ?? fiziksel koyar. Sonuç: kayıtlıdan farklı gönderilip reddedilen değer için pencere yeniden kayıtta tekrar açılır (kurala uygun). Testler 166/166, Node simülasyonu, Opus denetimi ONAY. Tarayıcı denemesi Onur'da.
