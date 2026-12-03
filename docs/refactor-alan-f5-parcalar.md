# Alan hiyerarşisi F5 — parça kartları

Spec: [`refactor-alan-hiyerarsisi.md`](refactor-alan-hiyerarsisi.md) §5.2 (`DetermineState`, satır ~229), §9, §11 F5/F6, §12. Analiz: §3 (satır 566), §3.1 Kat 1, §3.2 doluluk durumları (satır 633), K14, K28/K69, K47, K48/K68, K57, K59. Önceki kartlar: F2b E5 (`refactor-alan-f2b-parcalar.md:46`), F3 (`:43`), F4 kapanışı. Codex plan denetimi: 2026-12-02 (F5P-01…05, aşağıda). Envanter: ana oturum, 2026-12-02 (kodda doğrulandı).

**Kural (Onur, 2026-12-01):** Analiz/spec'te karşılığı olan konuda soru sorulmaz, karşılık yazılıp uygulanır. F5'te şema değişikliği beklenmiyor (migration yok). Yeni write endpoint beklenmiyor; eklenirse kendi izni olur.

| Parça | İçerik | Durum |
|---|---|---|
| H1 | Doluluk çekirdeği: `DetermineState`, toplu doluluk okuması, kapsam ayrımı (F5P-01/02) | ✅ opus ONAY (406/406 ilgili test; `SpaceOccupancyService` scope mimari testine eklendi) |
| H2 | Alan ekranları: ağaç rozetleri, kök liste özet doluluk, alan detay sekmeleri, rezervasyon kuralı sekmesi (F5P-03) | ✅ opus ONAY (551/551 ilgili test). Sapma: kapsam dışı alanın kuralı `Space.Forbidden` (alan ekranlarının mevcut davranışı), olmayan alan NotFound |
| H3 | Dashboard doluluğu (E5) | ✅ opus ONAY (551/551 ilgili test) |
| H4a | Rapor alan filtresi (pasif alanlar), ödeme yönlendirme yönetiminin kapsamı ve pasifleştirme dönüşü (F5P-04, F5K-03, F5K-05) | ✅ opus ONAY (745/745 ilgili test; kapsamlı aktörde alan seçimi `required`) |
| H4b | Yetki kapsamı ekranında ağaç seçici (spec §6.8 satır 387, F5K-04), K47 uyarısı ata/torun testi | ✅ opus ONAY 2. turda (1. tur RED: `Html.Raw` JSON'u `x-data` attribute'unu kırıyordu → `data-config` + JS fallback; 542/542 ilgili test). Not: hem ata hem torun atanmış kullanıcı kaydedilince torun ataması düşer (etkin erişim aynı, K14) |
| H5 | Menü ve kabul: rezervasyon kuralı menü bağlantısı, menü/izin testi, doküman, Onur'un tarayıcı kabulü | Menü ✅ opus ONAY (`SidebarArchitectureTests`); doküman ✅; **tarayıcı kabulü bekliyor** |

Sıra: **H1** tek başına (DTO'lar ve DI kaydı dahil; H2/H3 bunları yalnız tüketir) → **H2 ∥ H3** (H2: `Views/Space/*`, `SpaceController`, `SpaceService`; H3: `HomeDashboardService`, `Views/Home/Index.cshtml`; ortak dosya yok) → **H4a ∥ H4b** (H4a: `ReportService`, `ChargeRepository`, `PaymentStoreRouting*`, `AdminPaymentStoreRoutingController`, `Views/Report`, `Views/AdminPaymentStoreRouting`; H4b: `Views/AdminUser/{Invite,Edit}`, yeni scope ağaç partial'ı ve JS, `AdminUserService` okuma tarafı; ortak dosya yok) → **H5**. Her yazma ajanına bir opus denetçi; testleri ana oturum koşar.

## Envanter özeti (bugün)

- **Dashboard** (`HomeDashboardService.cs:55-98`): doluluğu kapsamlı sözleşme listesinden (`LeaseService.GetAllAsync` → `GetListAsync(..., scopeReader.SpaceScope)`, `LeaseService.cs:57`) ve yalnız birincil `lease.SpaceId`'den türetir; A+B sözleşmesinde B boş görünür, A+B'yi göremeyen (F4 K32) kullanıcı A'yı boş görür; ön tahsis boş listesine girer; ata/torun dikkate alınmaz; her kök için ayrı `GetTreeAsync` çağrısı (N+1).
- **Policy** (`Domain/Spaces/SpaceOccupancyPolicy.cs`, 72 satır): `LeaseHoldRange`, `GetBlockers` var; `DetermineState` ve `SpaceOccupancyState` yok (F2b Q1b notu: "F5'te").
- **Toplu kayıt okuma hazır:** `ILeaseRepository.GetLeaseOccupancyAsync(paths, from, to)` (kapsamsız, ata/torun, durum aralığı K59) ve `IPreAllocationRepository.GetActiveOverlappingAsync(paths, from, to, now)` (aktif + **dönemi** [from,to] ile kesişen). Sözleşme seçici bunları kullanıyor (`LeaseService.cs:110-159`).
- **Alan ağacı** (`Views/Space/Tree.cshtml`, 340 satır): sol ağaç (`_TreeNode`), sağda alt alt kartlar: işlemler, Düzenle, Alt Alan Ekle, Adres (kök), Özellikler, Alan Tarifeleri, Tarihçe. Sekme yok, rozet yok. `SpaceTreeNodeDto` (`SpaceDtos.cs:49`) durum taşımaz. Kök liste (`Views/Space/Index.cshtml`) doluluk sütunu yok (spec §9 satır 481 "özet doluluk").
- **Rezervasyon kuralı:** yalnız `Admin/ReservationRateOverride` ekranı (`AdminReservationRateRuleController.cs:13`); alan ekranında yok (spec §9 satır 486, F2a D9 "rezervasyon kuralı yalnız alan ekranında"). Çözüm `ReservationRateOverrideRepository.GetActiveForSpaceAsync(spaceId, path, includeSelf)` (`:48`, en yakın ata). İç menüde bu ekrana bağlantı yok (`_Sidebar.cshtml`).
- **Rapor alan filtresi** (`Views/Report/Index.cshtml:29-35`): `ChargeRepository.GetManualChargeSpaceOptionsAsync(scope)` → kapsamlı, **tüm kullanımlar**, ad yolu (`NamePath`), yalnız aktif. Filtre yol önekiyle alt ağacı kapsar (`ChargeSpaceQueries.ApplyRevenueShareScope`, `:72-90`). Yani üst alan seçimi bugün de alt ağacı getirir; eksik olan pasif alanlar.
- **Yönlendirme** (`AdminPaymentStoreRoutingController.cs:54-70`): `Deactivate` hata ve başarıda `Index`'e borç tipi olmadan döner.
- **Menü:** eski Taşınmaz/Birim bağlantısı yok. Yardım merkezinde eski terminoloji (`Views/Help/Index.cshtml:70`, `Sections/_YonetimTasinmaz.cshtml`) → spec §11 F6 "yardım sayfaları" (F5'e alınmaz).
- **Fatura kırılımı:** yönetici ve portal ortak partial (`Charge/Details.cshtml`, `TenantCharge/Details.cshtml`); PDF/dışa aktarım yüzeyi yok. Hesap değişikliği gerekmez; F5'te yalnız tarayıcı kabulü.

## H1 — Doluluk çekirdeği (F5P-01, F5P-02)

- **Durumlar (analiz §3.2, satır 633), referans an: bugün (Onur, 2026-12-02).** `SpaceOccupancyState { Empty, PreAllocated, PartiallyOccupied, Occupied }`. Sözleşme kaydı, tutma aralığı (K59) `clock.Today`'i içeriyorsa "bugün sözleşmede"dir; ön tahsis kaydı aktifse (`Status == Active && now < HoldUntil`, dönemi ne olursa olsun) "ön tahsiste"dir. Gelecek ay başlayacak sözleşme bugün Boş gösterilir (seçici zaten tarih aralığıyla kilitler).
- **Öncelik (analiz §3.2'nin sırası):** (1) kendisi ya da bir atası sözleşmede → `Occupied`; (2) kendisi ya da bir atası aktif ön tahsiste → `PreAllocated`; (3) kiralanabilir torunu en az bir tane varsa ve hepsi `Occupied` (kendi/ata kuralıyla değil, torunun kendisi veya onun torunlarıyla dolu) → `Occupied`; (4) herhangi bir torunu sözleşmede ya da ön tahsiste → `PartiallyOccupied` (hepsi ön tahsisli olsa da); (5) yoksa `Empty`. Kiralanabilir torunu olmayan alan (3)'e girmez ("hepsi dolu" boş kümede doğru sayılmaz). Kiralanamaz alanlar (3)'ün sayımına girmez (spec §5.2). Rezervasyon doluluğa girmez (K48/K68). Paylaşımlı alanda grup sözleşmeleri sözleşme kaydıdır (durum için gruplama gerekmez).
- **Pasif alanlar (F5K-02; analiz satır 273 "pasif alan yeni sözleşmeye/ön tahsise girmez", K16 pasifleştirme alt ağaca yayılır):** pasif alan kiralanabilir sayılmaz → (3)'ün "kiralanabilir torun" kümesine ve dashboard sayaçlarına girmez; kendi satırında durum yerine "Pasif" gösterilir. Pasif torunun kaydı (geçmiş sözleşme) bugünü tutmaz (pasifleştirme açık kayıtta reddedilir, `SpaceChangePolicy.GetDeactivateViolations`); yine de policy kaydı varsa (4)'te sayar, veri tutarsızlığı gizlenmez.
- **Policy:** `SpaceOccupancyPolicy.DetermineStates(IReadOnlyList<(int Id, string Path, SpaceUsage Usage, bool IsActive)> nodes, IReadOnlyList<OccupancyRecord> records, DateTime today, DateTime now)` → `IReadOnlyDictionary<int, SpaceOccupancyState>`; tek alan için `DetermineState` aynı çekirdeği kullanır. Saf fonksiyon, zaman parametreyle gelir (`IBusinessClock` serviste).
- **Okuma (I sınıfı, kapsamsız iç sorgu):** `ISpaceOccupancyService.GetStatesAsync(IReadOnlyCollection<string> rootPaths)` (Application/Services/Spaces). Tek çağrıda: alan satırları (verilen köklerin alt ağaçları), `GetLeaseOccupancyAsync(rootPaths, today, today)`, aktif ön tahsisler (yeni `IPreAllocationRepository.GetActiveByPathsAsync(paths, now)`, dönem süzgeçsiz; mevcut `GetActiveOverlappingAsync` dönem süzdüğü için kullanılmaz). Atadaki kayıtlar da gelir (mevcut sorgular ata Id'lerini içerir). Sorgu sayısı kök sayısıyla büyümez.
- **Okuma sözleşmesi (F5K-01):** iki katman. (a) İç hesap `ISpaceOccupancyService.GetStatesAsync(rootPaths)` → `IReadOnlyDictionary<int, SpaceOccupancyState>` (kapsamsız, reader okumaz). (b) Kapsamlı projeksiyon `ISpaceService.GetOccupancyNodesAsync()` → görünür köklerin (`GetRootRowsAsync(Scope)`) alt ağaçlarındaki her düğüm için `SpaceOccupancyNodeDto(Id, ParentId, VisibleRootId, Name, NamePath, Usage, IsActive, Area, State)`; tek alan satırı sorgusu + (a). H2 kök listesi ve H3 dashboard bunu kullanır; ağaç ekranı (H2) aynı (a)'yı kendi alt ağaç köküyle çağırır. Sorgu sayısı görünür kök sayısından bağımsız.
- **Kapsam ayrımı (F5P-02, K14/K32):** hangi köklerin isteneceğini kapsamlı servis belirler. Alt dala yetkili kullanıcının en üst görünür dalı kök sayılır (`SpaceRepository.cs:18-26`). Çıktıda yalnız görünür düğümler ve durumları; sözleşme no, kiracı, kapsam dışı alan Id'si/adı ya da kardeş dal sayısı dönmez. Kapsam dışı ata/torun kaydı yalnız görünür düğümün durumunu etkiler. Seçicilerin uygunluk kuralı (`GetBlockers`) değişmez.
- **Testler:** unit `SpaceOccupancyPolicyStateTests` (analiz §3.1 Kat 1 senaryosu adım adım; öncelik çakışmaları; kiralanabilir torunu olmayan üst alan; tümü ön tahsisli torunlar → Kısmen; fesih günü dahil/ertesi gün Boş; ön tahsis `now == HoldUntil` → bitmiş; Taslak/Revizyon/Sona erdi aralıkları; rezervasyon yok sayılır). Integration `SpaceOccupancyServiceTests`: A+B sözleşmesinde iki alan da Dolu; yalnız A kapsamlı kullanıcının dashboard/ağaç sonucunda A Dolu (gizli sözleşme), çıktıda B yok; iki köklü veride sorgu sayısı tek kökle aynı (EF komut sayacı ile) ve iki kökün boş torunları doğru `VisibleRootId` ile döner; pasif kiralanabilir torun üst alanı Kısmen yapmaz; yeniden etkinleştirilmiş üst alan altındaki pasif torun; kiralanabilir üst + kiralanabilir torun birlikte.

## H2 — Alan ekranları (F5P-03)

- **Ağaç rozetleri:** `SpaceService.GetTreeAsync` H1'i görünür alt ağaç köküyle çağırır; `SpaceTreeNodeDto.OccupancyState` eklenir; `_TreeNode.cshtml` rozet (renk `tokens.css` sınıflarıyla; 🟢/🟣/🟡/🔴 anlamı metinle de yazılır, renk tek bilgi taşıyıcı değil). Pasif alan rozet yerine "Pasif" gösterir.
- **Kök liste özet doluluk** (spec §9 satır 481): `Space/Index` her kök için kendi durumu + kiralanabilir alanların durum dağılımı (Boş/Ön tahsisli/Kısmen/Dolu adetleri). `SpaceService.GetRootsAsync` ile aynı kapsam; H1 tek çağrı.
- **Alan detay sekmeleri:** sağ panel Alpine sekmeleri: Genel (işlemler + Düzenle), Alt Alan, Adres (her alanda; kökte zorunlu, alt alanda opsiyonel), Özellikler, Tarifeler, Rezervasyon Kuralı, Tarihçe. Aktif sekme `?tab=` ile; POST sonrası redirect'ler (`SpaceController` Edit/Create/EditRate/Address/Attributes) ilgili sekmeye döner, doğrulama hatasında aynı sekme açık kalır. Mevcut form adları ve izin öznitelikleri (`asp-permission`, `asp-form-write-permission`) değişmez.
- **Rezervasyon Kuralı sekmesi** (spec §9 satır 486, K28/K69): salt okunur; seçili alan için `GetActiveForSpaceAsync(includeSelf: true)` sonucu: periyot ücreti ve periyot süresi (`PeriodRate` / `BillingPeriodMinutes`, ör. "500 TL / 30 dk"), ücretsiz süre (`FreeDurationMinutes`), KDV, borç tipi, kaynak (F5K-06, `ReservationService.cs:261-264` ile aynı alanlar) ("bu alan" ya da "<ata adı> alanından"). Kural yoksa "Kural yok: bu alanda rezervasyon yapılamaz" (yalnız Rezerve edilebilir alanda gösterilir; diğerlerinde "Alt alanlara uygulanır" bilgisi). Düzenleme bağlantısı `ReservationRateRule.Module` izniyle yönetim ekranına. Ata adı göstermek mevcut tarife kartı emsaliyle aynıdır (`RateHierarchyService.cs:43`, T8/B06: hedef yetkilendirildikten sonra ata zinciri iç sorgu). Çözüm `SpaceService.GetDetailAsync` yanında yeni okuma (`GetReservationRuleAsync(spaceId)`; önce `EnsureInScopeAsync`).
- Sekme dönüşlerinde mevcut hash Id, seçili düğüm, Form/ModelState ve write permission korunur.
- **Testler:** `SpaceServiceTests` rozet alanı doluyor; rezervasyon kuralı en yakın ata kaynağı, yalnız kaynak etiketi (ata Id/detay yok) ve kapsam dışı alana NotFound; `SpaceControllerTabRedirectTests`: her POST başarı dönüşü doğru `tab` ile seçili düğüme, doğrulama hatasında aynı sekme ve form değerleri; mimari: yeni POST yok (`[HttpPost]` izin testi mevcut).

## H3 — Dashboard (E5, F5P-01/02)

- `HomeDashboardService` kök döngüsü kalkar; H1 (b) `GetOccupancyNodesAsync()` tek çağrı, `VisibleRootId` ile gruplanır. Kök başına (yalnız aktif kiralanabilir düğümler; üst ve torun ikisi de kiralanabilirse ayrı düğüm sayılır, ekranda "kiralanabilir alan" adedi olarak etiketlenir, m² oranı değildir): kiralanabilir alan sayısı ve durum dağılımı; **dolu sayısı = `Occupied` kiralanabilir alanlar**, boş sayısı = `Empty`; ön tahsisli ve kısmen dolu ayrı gösterilir (eski "boş = kiralanabilir − dolu" hesabı kalkar). Doluluk oranı = Dolu / kiralanabilir. Boş alan listesi (`VacantSpaceSummaries`) = `Empty` kiralanabilir alanlar (ön tahsisli ve açık başvurulu olanlar girmez; açık başvuru zaten Taslak/Revizyon sözleşmesi olarak Dolu sayılır, K59).
- Sözleşme/gelir kartları (aktif sözleşme, kiracı, aylık gelir) kapsamlı sözleşme listesinden kalır. `LeaseOccupancyPolicy` sözleşme "bitişi yaklaşıyor" etiketinde kalır (E5).
- `Views/Home/Index.cshtml` doluluk bölümü dört durumu gösterir; `propertyPages` gibi eski adlar düzeltilir.
- **Testler:** `HomeDashboardServiceTests` (varsa genişlet): A+B sözleşmesi iki alanı Dolu sayar; ön tahsisli alan boş listesinde yok; kısmen dolu üst alan; yalnız alt dala yetkili kullanıcıda kardeş dal sayılmaz.

## H4a — Seçici matrisi, rapor, ödeme yönlendirme (F5P-04, F5K-03, F5K-05)

- **Seçici matrisi (ekran başına kural, ortak bileşene zorlanmaz):**

| Ekran | Bileşen | Görünür alanlar | Seçilebilir | Tarih | Değişiklik |
|---|---|---|---|---|---|
| Sözleşme/grup | `space-tree-picker.js` | kapsam | Kiralanabilir, müsait, K52 | evet | yok (F2b) |
| Ön tahsis oluştur | ağaçtan/form | kapsam | `PreAllocationPolicy` | evet | yok |
| Rezervasyon (iç/portal) | mevcut liste | kapsam / kiracı | Rezerve edilebilir | saat | yok |
| Elle borç | mevcut liste | sözleşme alanları (K57) | sözleşme alanı | yok | yok |
| Gelir raporu | düz `<select>`, ad yolu | kapsam | **her kullanım, pasif dahil** (geçmiş rapor) | yok | pasif alanlar eklenir, "(pasif)" etiketi, yol sırası |
| Ödeme yönlendirme | düz `<select>` | **bugün kapsamsız** (`PaymentStoreRoutingService.cs:26`) → aktör kapsamı | aktif | yok | kapsam + dönüş düzeltmesi (H4a) |
| Yetki kapsamı (iç kullanıcı davet/düzenle) | checkbox, ad yolu | aktör kapsamı (`AdminUserService.cs:242`; doğrulama `:266-277`) | aktif | yok | **ağaç seçici** (H4b, spec §6.8 satır 387) |

  Rapor ve yönlendirmede ad yolu (`Bina / Kat 1 / Ofis 101`) ağaç yapısını gösterir; rapor filtresi yol önekiyle alt ağacı kapsar. Seçimi doğrulayan sunucu kuralları değişmez. Kiracı kullanıcı formu (`_TenantUserEditFields`) spec §6.8'de sayılmadığı için değişmez.
- **Rapor:** `ReportService` alan seçeneklerini `LoadSpaceOptionsAsync(scope, activeOnly: false)` ile alır (yeni `GetReportSpaceOptionsAsync(scope)`), `IsActive` taşınır; seçili filtre korunur.
- **Yönlendirme yönetimi kapsamı (H4a; Onur, 2026-12-02: kapsamlı):** `GetManagementDataAsync` alan seçeneklerini ve kayıt listesini aktör kapsamıyla süzer (`IPermissionScopeReader`, servis içinde): kapsam içi alanların yönlendirmeleri + genel (alansız) satırlar salt görünür. Kaydet/pasifleştir: hedef alan kapsam dışıysa NotFound ile aynı yanıt; genel yönlendirmeyi yalnız global aktör değiştirir (`Forbidden`). `HistoryCount`/`MissingDefaults` genel tanımlara ait, değişmez. K35 reddinde kapsam dışı sözleşme adı F4'teki gibi gizli kalır.
- **Yönlendirme pasifleştirme dönüşü (F5K-05):** başarıda servis pasifleştirilen kaydın `ChargeTypeId`'sini döner. Hata dalında (K35 reddi dahil) servis değer döndüremediği için controller önce yetkili okumayla (`GetOverrideChargeTypeIdAsync(id)`, kapsamlı; bulunamazsa parametresiz) tipi alır; form/query parametresi kullanılmaz. Yalnız `Index(chargeTypeId)` yönlendirmesi içindir.
- **Testler (H4a):** rapor seçeneklerinde kapsam içi pasif alan **var** ("(pasif)" etiketli), kapsam dışı alan yok; yönlendirme ekranında kapsam dışı alan ve onun yönlendirmesi yok, kapsam dışı hedefe kaydet/pasifleştir NotFound, kapsamlı aktörün genel satırı değiştirmesi Forbidden; `Deactivate` başarı ve K35 reddi dönüşleri ayrı ayrı `chargeTypeId` taşır.

## H4b — Yetki kapsamı ağaç seçicisi (F5K-04)

- **Ekran:** `Views/AdminUser/Invite.cshtml:58-70`, `Edit.cshtml:~110` düz checkbox listesi → ortak partial `_SpaceScopeTree` (Alpine; sözleşme seçicisinden bağımsız, tarih yok). Veri: mevcut `GetAssignableSpacesAsync` (aktör kapsamı, aktif) + `Path` ile ağaç; aç/kapa, girinti. Bir ata işaretlenince torunları "mirasla kapsamda" (işaretli görünür, devre dışı; K14) ve form yalnız işaretlenen en üst Id'leri gönderir. Form adı `SelectedSpaceIds` ve sunucu doğrulaması (`GetValidatedScopeIdsAsync`, korunan kapsam dışı eski atamalar) değişmez. Korunan kapsam dışı atamalar ağaçta ad olmadan "Bu ekranda gösterilmeyen N atama korunuyor" bilgisiyle (sayı kapsam dışı ve pasif/silinmiş atamaları birlikte sayar) gösterilir (bugünkü davranışın görünür hali; ad sızmaz).
- **K47 uyarısı:** `GetTenantLeaseCoverageAsync` ata kapsamının torun sözleşmesini kapsadığı (yol bazlı) ve kardeş dalın kapsamadığı durumlar için integration testi; Id bazlı karşılaştırma varsa yol önekine çevrilir.
- **Testler (H4b):** ağaçta yalnız aktör kapsamı; ata + torun birlikte gönderilirse sunucu sonucu (mevcut kural) değişmez; Invite/Edit model binding (`SelectedSpaceIds`); K47 ata/torun.

## H5 — Menü, doküman, kabul

- **Menü:** iç menüye "Rezervasyon Kuralları" (`Admin/ReservationRateOverride`, `ReservationRateRule.Module`, yönetim grubunda). Boş grup başlığı gösterilmez (mevcut desen kontrol). Kiracı menüsü değişmez.
- **Test:** menü bağlantılarının izinle göründüğü mimari/görünüm testi (varsa genişlet).
- **Doküman:** spec §11 F5 durum satırı, `PROGRESS.md` satır 7, bu kart.
- **Durum kaydı:** spec §11 F5 ve `PROGRESS.md`'de "kod tamam" ile "tarayıcı kabulü" ayrı işaretlenir.
- **Tarayıcı kabulü (spec §11 F5):** F1–F5 ekranları birlikte, Onur'un gezintisi (Onur kararı: tarayıcı denemesi tüm fazlar sonunda). Kontrol listesi bu kartta: alan ağacı rozet/sekme/dönüş, kök liste, dashboard, sözleşme seçici (tarih, K52, ön tahsis), onay/uzatma/yeniden üretim önizlemesi, fatura "N alan" kırılımı (yönetici + portal), elle borç listesi (K57: sözleşmeli borç sözleşme alan özetiyle, ör. "A (+1 alan)"), yönlendirme K35 reddi ve pasifleştirme, rapor filtresi, kısmi kapsam uyarısı.

## Kararlar

- **Rozet referans anı bugün** (Onur, 2026-12-02; analiz §3 satır 568 tarihli, §3.2 satır 633 tarihsiz → boşluk soruldu).
- **Elle borç liste etiketi:** K57 (analiz satır 78) "sözleşmeli elle borç sözleşme faturası gibi davranır" → listede sözleşme alan özeti kalır (F3 kartı `:43`); Codex'in sorusu analizde karşılığı olduğu için Onur'a sorulmadı.
- **Yardım içeriği F6'da** (spec §11 F6 "yardım sayfaları"; §9 son satırdaki "yardım" F5'te yalnız bağlantı).
- **Ağaç seçici:** sözleşme/grup ve ön tahsiste mevcut tarihli ağaç; yetki kapsamı ekranında ayrı, tarihsiz ağaç (spec §6.8 satır 387); rapor/yönlendirme ad yollu listede kalır (F5P-04: ortak bileşene zorlamak tarih/uygunluk kurallarını karıştırır).
- **Pasif alan doluluk dışı** (analiz satır 273; F5K-02'nin sorusu analizde karşılığı olduğu için sorulmadı).
- **Ödeme yönlendirme yönetimi kapsamlı** (Onur, 2026-12-02; spec §6.9 boşluğu soruldu): kapsam içi alanlar yönetilir, genel yönlendirme yalnız global aktörde.

## Codex plan denetimi (2026-12-02)

| Bulgu | Önem | Karar |
|---|---|---|
| F5P-01 doluluk ortak veri ve zaman | Yüksek | Kabul → H1 (tek as-of, toplu okuma, `DetermineState`, testler) |
| F5P-02 doluluk kaynağı ≠ sunulan veri | Yüksek | Kabul → H1 kapsam ayrımı, H3 testleri |
| F5P-03 rezervasyon kuralı alan detayında yok | Orta | Kabul → H2 sekmesi; menü bağlantısı H5 |
| F5P-04 ekran başına seçici sözleşmesi | Orta | Kabul → H4 matrisi; ortak ağaç kabuğu yerine mevcut bileşenler korunur |
| F5P-05 ara tarayıcı turu | Orta | Kısmen: ara tarayıcı turu yok (Onur kararı: tarayıcı tüm fazlar sonunda); yerine sekme dönüşü, form binding ve menü için otomatik testler; sonda Onur kabulü |
| Soru: elle borç liste etiketi | Düşük | K57 karşılığı var → mevcut gösterim kalır |

## Codex kart denetimi (2026-12-02)

Bulguların hepsi kodda doğrulandı (ana oturum).

| Bulgu | Önem | Karar |
|---|---|---|
| F5K-01 H3 için toplu düğüm okuma sözleşmesi yok | Yüksek | Kabul → H1 iki katman (iç durum + kapsamlı `SpaceOccupancyNodeDto` projeksiyonu, `VisibleRootId`), EF komut sayısı testi |
| F5K-02 pasif torunların etkisi tanımsız | Orta | Kabul → pasif alan doluluk/sayaç dışı (analiz satır 273); soru sorulmadı |
| F5K-03 matris kapsamları yanlış | Orta | Kabul → yetki satırı aktör kapsamı; yönlendirme yönetimi kapsamlı (Onur kararı), H4a |
| F5K-04 yetki ağacı §6.8 ile çelişiyor | Orta | Kabul → H4b ağaç seçici (spec karşılığı var, karar değişikliği yok) |
| F5K-05 pasifleştirme hata dönüşü, pasif rapor testi | Orta | Kabul → hata dalında yetkili okuma; test "kapsam içi pasif var" |
| F5K-06 rezervasyon ücret birimi | Düşük | Kabul → periyot, ücretsiz süre H2 sekmesinde |

## F5 kod kapanışı (2026-12-02)

- **Kod tamam, tarayıcı kabulü bekliyor** (spec §11 F5 kabulü Onur'un gezintisi; Onur kararı: tüm fazlar sonunda). Şema değişmedi, migration yok. Tam paket 2076/2076 (Codex uygulama denetimi düzeltmeleri sonrası).
- Her parça opus ONAY: H1, H2, H3, H4a, H4b (2. tur), H5. Birleşik son denetim opus ONAY (2026-12-02; parçalar arası tutarlılık, kapsam, kurallar, satır sonları; düşük notlar dokümana işlendi).
- **Tam pakette yakalanan:** `SpaceOccupancyPolicyStateTests` namespace'i `KiraTakip.Tests` olduğu için H1'in "Spaces" filtreli koşusuna girmemişti; tam pakette `LeaseOnAncestor_ShouldOccupyWholeSubtree` testi yanlış beklenti nedeniyle düştü (kök alanın tüm kiralanabilir torunları atadaki sözleşmeyle dolu → kural (3) Dolu; test Kısmen bekliyordu). Kod değil test düzeltildi. Ders: filtreli koşu yeni test sınıfı adını da içermeli.
- **Tarayıcıda bakılacaklar (otomatik testin göremedikleri):** Alpine sekmeleri ve `?tab=` dönüşü, rozet renkleri, yetki ağacı (`_SpaceScopeTree`: konsol hatası yok, mevcut atamalar işaretli, ata işaretlenince torun devre dışı ve gönderilmiyor), ana sayfa grafikleri, yönlendirme ekranında kapsamlı kullanıcının "Alan seçiniz" zorunluluğu.
- **Bilinen davranışlar:** hem ata hem torun atanmış kullanıcı kaydedilince torun ataması düşer (etkin erişim aynı, K14); kapsam dışı alanın rezervasyon kuralı `Space.Forbidden` (alan ekranlarıyla aynı); `MissingDefaults` uyarısı kapsamlı kullanıcıya da "Genel seçin" der (F6 notu); yardım içeriği F6.

## Codex uygulama denetimi (2026-12-02)

Bulguların hepsi kodda doğrulandı; düzeltmeler opus ONAY; tam paket 2076/2076.

| Bulgu | Önem | Karar |
|---|---|---|
| F5-01 kiracı kullanıcı formundaki K47 kısmi kapsam uyarısı Id eşitliğiyle çalışıyordu, ata seçimini (K14) tanımıyordu (H4b "zaten yol bazlı" yalnız sunucu sorgusuna bakmıştı) | Orta | Düzeltildi: kapsama sunucuda (`SpaceTreePolicy.GetCoveringIds`; her sözleşme alanı için formdaki seçeneklerden onu kapsayan Id'ler, `TenantLeaseCoverageDto.AreaCoveredBy`); tarayıcıya yol/ata Id'si gitmez; JSON `data-leases` ile |
| F5-02 yetki ağacında ata işaretlenip geri alınınca torun doğrudan seçimi siliniyordu | Orta | Düzeltildi: torun seçimi silinmez; ata seçiliyken mirasla işaretli + devre dışı (gönderilmez), ata kalkınca geri gelir |
| F5-03 doluluk gün ve saati iki ayrı okumadan | Düşük | Düzeltildi: `now = clock.Now; today = now.Date` |

Codex 2. tur (2026-12-02): F5-01…03 kapandı; engel yok. F5R-01 (Düşük): ata kapsama testleri aynı sözleşmeye alan + atasını koyuyordu (K52'ye aykırı kurgu) → üst alan ayrı sözleşmeden seçenek, hedef sözleşme iki kardeş alan; repository testindeki geçersiz sözleşme çıkarıldı. `LeaseAllAreasVisibilityTests` 13/13.
