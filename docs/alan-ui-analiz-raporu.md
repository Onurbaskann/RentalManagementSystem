# Alan Ekranları UI/UX Analiz Raporu (Eski Taşınmaz Tasarımına Dönüş)

## Özet

Yeni `Space` ekranları (`Views/Space/Index.cshtml`, `Tree.cshtml`), mevcut domain kuralları (`K1–K70`), izin kataloğu ve `IPermissionScopeReader` mimarisi bozulmadan eski `Property` kart ızgarası ve sekmeli detay düzenine (`main:Views/Property/Index.cshtml`, `Details.cshtml`) döndürülebilir. Temel tasarım problemi, eski sabit iki seviyeli (`Taşınmaz → Kat etiketli Birim`) yapının artık sınırsız derinlikli ağaca (`Bina → Kat → Grup A3 → 18 Masa`) dönüşmesi ve her düğümün kendisinin de detay sayfasına sahip bir `Space` olmasıdır. Bunun için en dengeli çözüm, her alan detayında iki seviyeli alt görünüm (1. derece alt alanlar grup başlığı, 2. derece alt alanlar kart/grup kartı) sunan **Drill-Down + Alt Ağaç Araması** modelidir. Mevcut 8 `POST` endpoint ve izinleri korunarak şema/migration değişikliği olmadan ilerlenebilir; ancak kartlarda kiracı adı gösterimi ile `Sözleşme Geçmişi` ve `Rezervasyonlar` sekmeleri `K32` kapsam kuralına uygun yeni servis/repository okuma metotları gerektirir.

> **Kod doğrulama notları (brif ile farklar):**
> - `main` dalındaki `Property/Details.cshtml` (1079 satır) ve `Property/Index.cshtml:80-95` yalnız üç değil dört doluluk durumu içerir (`Kiralı`, `Kısmen Dolu`, `Doluyor`, `Boş`).
> - Dar kapsamlı iç kullanıcıda `SpaceRepository.GetRootRowsAsync` (`SpaceRepository.cs:18-27`) gerçek kökleri (`ParentId == null`) değil kullanıcının en üst görünür alt alanını döndürür; bu düğümlerde `SpaceAddress` yoktur (`SpaceService.cs:324`) ve kök ekleme yalnız `Scope.HasGlobalAccess` içindir (`SpaceService.cs:165`). Mevcut `Views/Space/Index.cshtml:5,73` ise yalnız `Space.Create` iznine bakarak formu göstermektedir.
> - Yeni listedeki (`Space/Index.cshtml:56`) ve `Home/Index.cshtml:127`'deki orta nokta (`·`) birleştirmeleri ile eski kartlardaki gölge (`hover:shadow-xl`) sınıfları onaylı tasarım diline (`docs/design-system-brief.md:83,87`) uyarlanmalıdır.

---

## 1. Eski (`Property`) ve Yeni (`Space`) Ekranlar Fark Tablosu

| Bölüm | Eski Tasarım (`main:Views/Property/*`) | Yeni Tasarım (`Views/Space/*`) |
|---|---|---|
| **Liste düzeni** | Sağ üstte `+ Yeni Taşınmaz` (`Index.cshtml:19-23`), 3 sütunlu tıklanabilir kart ızgarası (`:37-105`). | Üst aksiyon butonu yok; 7 kolonlu düz tablo + altta sürekli açık `Yeni Kök Alan` formu (`Space/Index.cshtml:15-82`). |
| **Liste kartı / satırı** | Ad, `İlçe, İl`, sağ üst tür rozeti; gri kutularda Kapalı/Açık m² ve Ofis sayısı; altta doluluk rozetleri + `N Birim ›` (`Index.cshtml:45-102`). | `Kod`, `Ad`, `Tür`, `Kullanım`, `m²`, `Durum`, `Doluluk` metin kırılımı (`Space/Index.cshtml:32-62`); adres bilgisi listede çekilmiyor (`SpaceRepository.cs:166-168`). |
| **Arama / filtre / sayfalama** | Listede `TableQuery.Q` (ad, il, ilçe, tür) + `_Pagination` (`Index.cshtml:26-35,107`, `PropertyRepository.cs:70-100`). Detayda durum filtresi + birim/kiracı arama + kart/tablo geçişi (`Details.cshtml:261-297`). | Ne kök listesinde ne detay ağacında arama, filtre, görünüm geçişi veya sayfalama var (`SpaceController.cs:30-41`). |
| **Detay başlığı** | `← Taşınmazlar`, başlık, `Mahalle, İlçe / İl` alt başlığı; sağda `Düzenle` ve `+ Sözleşme Ekle` (`Details.cshtml:43-67`). | `← Alanlar`, kök adı ve kodu; seçili düğüm bilgileri sağ panelde ayrı bir kart içinde (`Space/Tree.cshtml:46-83`). |
| **Yerleşim ve sekmeler** | Tam genişlikte 5 sekme: `Genel Bilgiler`, `Birimler (N)`, `Sözleşme Geçmişi`, `Rezervasyonlar (N)`, `Kira Tarifeleri` (`Details.cshtml:70-76`). | 2/5 sol ağaç (`_TreeNode.cshtml:1-32`) + 3/5 sağ panelde 7 sekme: `Genel`, `Alt Alan`, `Adres`, `Özellikler`, `Tarifeler`, `Rezervasyon Kuralı`, `Tarihçe` (`Tree.cshtml:54-90`). |
| **Özet kutuları (KPI)** | Genel'de 3 kart (`Taşınmaz Tipi`, `Yüzölçüm`, `Doluluk/Kira Durumu`); Birimler'de 3–4 büyük sayaç (`Toplam`, `Kiralı`, `Kısmen Dolu`, `Boş`) (`Details.cshtml:80-152,195-215`). | Özet/KPI kutusu yok; yalnız seçili düğüm kartında yan yana rozetler var (`Tree.cshtml:67-80`). |
| **Alt alan gösterimi** | `FloorNo`'ya göre gruplanmış sol renk şeritli birim kartları (kod, m², kiracı adı, kontenjan, tür çipi, sağ üst `₺` özel fiyat butonu) ve kat akordeonlu tablo görünümü (`Details.cshtml:300-605`). | Sol panelde tüm alt ağacı düz girintili listeleyen, her satırda 4 rozet tekrarlayan dikey ağaç (`_TreeNode.cshtml:6-31`). |
| **Oluşturma / düzenleme** | Ayrı tam sayfalar (`/Property/Create`, `/Property/Edit/{id}`); taşınmaz + dinamik birimler + tarife matrisi tek formda (`Create.cshtml:17-588`). | Listede gömülü kök formu (`Space/Index.cshtml:75-82`); detayda `Genel` sekmesinde sürekli açık düzenleme formu ve `Alt Alan` sekmesinde ekleme formu (`Tree.cshtml:120-149`). |
| **Silme / pasifleştirme** | Arayüzde taşınmaz silme veya pasifleştirme yok (`PropertyController.cs:17-261`). | `Genel` sekmesinde `Pasifleştir`/`Etkinleştir` POST formları ve bağlı tanımları/engelleri listeleyen `/Space/Delete/{id}` onay ekranı (`Tree.cshtml:98-117`, `Delete.cshtml:16-69`). |
| **Boş durumlar** | Listede boş durum mesajı yok; Sözleşme/Rezervasyon/Özel tarife bölümlerinde bilgi metni var (`Details.cshtml:762,822,1002`). | Kök listesi, özellikler, tarifeler ve tarihçe tablolarında boş durum metinleri var (`Space/Index.cshtml:66`, `Tree.cshtml:199,288,415`). |

---

## 2. Eşleme Problemi: Sınırsız Derinlikli Ağacın Eski Tasarıma Uyarlanması

**Veri yapısı gerçeği (`DBTeknoPark_Test`):** Ekran görüntülerindeki kök kiralanabilir sayıları (`68 + 166 + 132 + 97 + 19 = 482`) toplam alan sayısına eşittir; yani aktarılan veride yalnız ofis/masalar değil, **binalar, katlar (`Bodrum`, `Zemin`, `2. Kat`) ve açık ofis grupları (`A3`) da `Kiralanabilir` (`SpaceUsage.Rentable`)** olarak tanımlıdır (`K2` gereği her seviye bütün olarak da kiralanabilir). Örneğin `İbni Sina (A Blok)` altında `Zemin → A1, A2 (Restoran)` 2 seviye iken, `2. Kat → A3 (Açık Ofis, 409 m²) → A3-01…A3-18 (18 Masa, 7 m²)` 3 alt seviyedir. Üstelik `Ali Kuşçu (B Blok)` 166 kiralanabilir alan barındırmaktadır.

### Seçenek A — İki Seviye Pencere + Drill-Down (Her Düğüm Kendi Detay Sayfası)
Her `/Space/{id}` sayfası birebir eski `Property/Details` şablonunu kullanır: üstte tıklanabilir `Breadcrumb` (`Alanlar / İbni Sina (A Blok) / 2. Kat / A3`), sağ üstte aksiyonlar, tam genişlik sekmeler. `Alt Alanlar` sekmesi yalnız **iki alt dereceyi** gösterir:
- Seçili alanın **alt alanı olan 1. derece çocukları** (`Bodrum`, `Zemin`, `2. Kat`) eski kat başlığı gibi grup başlığı olur; bunların altındaki **2. derece çocuklar** kart ızgarasında dizilir.
- 1. derece çocukların kendisi yapraksa (ör. `A3` detay sayfasına girildiğinde `A3-01…A3-18`), grup başlığı olmadan doğrudan 5–7 sütunlu kart ızgarasında (`18 masa kartı`) gösterilir; karışık durumda yaprak olan 1. derece çocuklar üstte `"Doğrudan Alt Alanlar"` grubunda toplanır.
- 2. derece çocuğun da alt alanları varsa (bina detayındayken `2. Kat` altındaki `A3`), `A3` **Grup Kartı** olarak tek kart görünür (`A3 · Açık Ofis · 409,00 m² · Kısmen dolu · 18 alt alan ›`). Tıklandığında `/Space/{A3}` detay sayfasına inilir ve aynı tasarım 18 masa için açılır.
- **Artıları:** (1) 166 alanlı `Ali Kuşçu` veya 18 masalı `A3` bina ekranını şişirmez; (2) 2 seviyeden 20 seviyeye (`K43`) kadar tür etiketinden bağımsız (`K6`) aynı şablonla çalışır; (3) "Detay sayfasında da aynı eski tasarım" hedefini her düğüm için birebir karşılar.
- **Eksileri:** Bina detayındayken `A3-12` masasını görmek için `A3` kartına bir kez tıklamak gerekir.

### Seçenek B — Bina Ekranında Tam Ağaç Düzleştirme / İç İçe Akordeon
Kök detay sayfasında tüm katlar ve alt gruplar aynı sayfada açılır: `2. Kat` başlığı altında normal ofis kartları dizilirken `A3` alt-grup kutusu olarak yer alır ve içinde `A3-01…A3-18` masa kartları aynı ekranda listelenir.
- **Artıları:** Sayfa değiştirmeden binadaki tüm uç alanlar tek ekranda taranabilir.
- **Eksileri:** (1) 132–166 alanlı bloklarda kart ızgarası aşırı uzar; (2) `A3` kendisi de bütün kiralanabilen (`K2`), tarifesi ve özellikleri olan bir `Space` olduğu için "hem kapsayıcı başlık hem kiralanabilir birim kartı" kimliği görsel olarak karışır; (3) 4+ seviyede iç içe çerçeveler kırılır.

### Seçenek C — Hibrit (Önerilen): Seçenek A + Alt Ağaç Araması ve Hızlı Ağaç Geçişi
Varsayılan görünüm **Seçenek A**'dır (`İbni Sina` ekranında `2. Kat` altında `A3` tek grup kartıdır; tıklanınca `A3` detayında 18 masa kartı açılır). Buna iki hafif ek yapılır: (1) `Alt Alanlar` filtre çubuğundaki arama kutusu (`A3-12` veya kiracı adı yazıldığında) `SpaceService.GetTreeAsync` ile zaten bellekte olan tüm alt ağacı (`SpaceService.cs:82-95`) tarayıp eşleşen torun kartlarını üst yol etiketiyle (`2. Kat / A3`) doğrudan gösterir; (2) Başlıktaki breadcrumb yanına isteğe bağlı küçük bir `"Ağaçtan Geç"` açılır seçicisi eklenir.
- **Artıları:** Hem 482 alanda temiz kart yoğunluğunu korur hem de aranan masaya tek adımda ulaştırır; ek sunucu sorgusu gerektirmez.
- **Eksileri:** `Alt Alanlar` sekmesindeki istemci (Alpine.js) filtreleme mantığı Seçenek A'ya göre biraz daha detaylı kurulur.

---

## 3. Eski Ekranda Olup Yeni Modelde Karşılığı Olmayan Bilgiler

| Eski Bilgi | Neden Yok | Yerine Gösterilebilecek Karşılık |
|---|---|---|
| **Kapalı Alan / Açık Alan m²** (`Property/Index.cshtml:55-68`, `Details.cshtml:89-97`) | `K29` ile tek `Area` (`Yuzolcumu`) kolonuna geçildi (`Space.cs`). | Liste kartında 1. kutu: **Yüzölçümü** (`Area.M2()`). Detay `Genel Bilgiler`'de alanın kendi m²'si + alt alan varsa doğrudan alt alanların m² toplamı. |
| **Tek / Çoklu Birim (`UnitStructure`) ve `Ofis Sayısı`** (`Index.cshtml:69-75`, `Details.cshtml:85`) | `UnitStructure` silindi; `SpaceType` yalnız etikettir (`K6`). | Liste kartında 2. kutu: **Kiralanabilir Alan** (`RentableCount` veya yaprak kiralanabilir adedi); sağ altta `N Alt Alan ›` (yaprak ise `Detay ›`). |
| **`Kiralı / Doluyor / Boş` (30 gün uyarısı)** (`Index.cshtml:80-95`, `Details.cshtml:15-21`) | Alan doluluğu 4 duruma geçti: `Boş`, `Ön tahsisli`, `Kısmen dolu`, `Dolu` (`SpaceOccupancyPolicy.cs:29-35`); bitiş uyarısı sözleşmede kaldı (`refactor-alan-f5-parcalar.md:53`). | Liste kartı alt şeridinde, detay KPI kutularında ve birim kartlarının sol kenar renginde bu **4 durum** (`badge-doluluk-*`, `app.css:137-140`) + `Pasif` rozeti gösterilir. |
| **Kat Sayısı ve `int? FloorNo`** (`Details.cshtml:34-40,219`) | `FloorCount` kaldırıldı (`K29`); kat artık ağaçta bir `Space` düğümüdür. | Gruplama `FloorNo` yerine doğrudan 1. derece alt alan düğümlerinden (`SortOrder`, `Name` sırasıyla) üretilir. |
| **Kontenjan (`X/Y kişi`, `Kontenjanı değiştir`)** (`Details.cshtml:23-30,577-580`) | Kontenjan modeli kaldırıldı (`K4`, `K45`); açık ofisler alt masa alanlarıyla modelleniyor. | Grup kartlarında alt kiralanabilir doluluk oranı (`ör. 6/18 dolu`) gösterilir; bilgilendirici kapasite varsa `Özellikler` altında yer alır. |
| **Kartta Kiracı Adı, Tabloda Bitiş/Bedel** (`Details.cshtml:355-357,581-584`) | `SpaceTreeNodeDto` ve `SpaceOccupancyService` `K32` gizliliği nedeniyle sözleşme/kiracı taşımaz (`SpaceDtos.cs:69-82`). | `K32` kapsam süzgeçli (`LeaseScopeQueries.ApplyAllAreasScope`) ek toplu sorguyla: yetkili tek sözleşmede `<Kiracı Adı>`, grupta `"Paylaşımlı grup"`, kapsam dışı sözleşmede yalnız `"Dolu"` gösterilebilir. |

> **Önemli sayaç notu:** Veride üst alanlar (Bina, Kat, `A3`) da `Rentable` olduğu için `SpaceController.SummarizeOccupancy` (`SpaceController.cs:208`) üst düğümleri de `RentableCount` içine saymaktadır (ör. `A3`'ün 10 masası dolduğunda `A3`, `2. Kat` ve `İbni Sina` ayrı ayrı `Kısmen dolu` sayılır). Detay KPI kutularında tüm alt ağaç yerine **görüntülenen alt kartların** (veya yalnız **yaprak kiralanabilir alanların**) sayılması kullanıcı beklentisine daha yakındır (Karar 7).

---

## 4. Yeni Ekranda Olup Eskide Olmayan İşlevlerin Eski Düzene Yerleşimi

1. **Ağaç Gezintisi (`Alan Ağacı` sol paneli yerine):** Sol 2/5 ağaç sütunu kaldırılır. Üst başlığın hemen üstüne tıklanabilir **Breadcrumb** (`Alanlar / İbni Sina (A Blok) / 2. Kat / A3`) yerleşir; kapsam dışı üst atalar varsa metin olarak gösterilip link verilmez (`K14`). Alt seviyelere iniş `Alt Alanlar` sekmesindeki kart/tablo satırlarından yapılır. `Charge/Details.cshtml:123,130` içindeki `/Space/{rootHash}?node={spaceHash}` bağlantıları bozulmamalı, ilgili düğümün detayını açmalıdır.
2. **Sürekli Açık Düzenleme / Ekleme Formları → Ayrı Sayfalar ve Salt-Okunur `Genel Bilgiler`:**
   - `/Space` altındaki gömülü kök formu kaldırılır; sağ üste yalnız `CanCreateRoot` (`Space.Create` + `GlobalAccess`) olduğunda görünen **`+ Yeni Alan`** butonu (`GET /Space/Create`) konur.
   - Detayda `Genel Bilgiler` sekmesi eski tasarımdaki gibi **salt-okunur** olur: üstte 3 özet kartı (`Alan Türü & Kullanım`, `Yüzölçümü`, `Doluluk Özeti`), altta **Adres Bilgileri** (kökte kendi adresi, alt alanda kök adresi bilgisi) ve **Alan Özellikleri** (`SpaceAttributeValue` listesi) kartları.
   - `Alt Alan` sekmesi kaldırılır; `Alt Alanlar (N)` sekmesinin sağ üstüne **`+ Alt Alan Ekle`** (`GET /Space/Create?parentId={hash}`) konur. Sağ üstteki **`Düzenle`** butonu `GET /Space/Edit/{id}` sayfasını (temel alanlar + kökse adres + özellikler) açar.
3. **`Tarifeler` ve `Rezervasyon Kuralı` Sekmelerinin Birleşimi:** Eski `Property/Details.cshtml:873-1074` düzenine paralel olarak tek **`Tarifeler`** sekmesinde toplanır: (a) üstte en yakın atadan/genel tarifeden gelen mirası gösteren mevcut `_ParentRateCard.cshtml` (`RateHierarchyService.cs:19-61` `Space` katmanını zaten destekliyor), (b) bu alanın `SpaceRate` tablosu ve kayıt formu, (c) altta mevcut **Rezervasyon Kuralı** bilgi kartı ve `/Admin/ReservationRateOverride` bağlantısı (`Tree.cshtml:341-388`).
4. **`Tarihçe` Sekmesi:** Sekme çubuğunun son sekmesi olarak korunur (`Genel Bilgiler | Alt Alanlar (N) | Sözleşme Geçmişi | Rezervasyonlar | Tarifeler | Tarihçe`).
5. **`Pasifleştir / Etkinleştir / Sil` ve `Ön Tahsis Et`:** Birincil iş aksiyonları başlık sağ üstünde yer alır (`Düzenle`, kiralanabilir ve uygunsa `Ön Tahsis Et` / `+ Sözleşme Ekle` → `/Lease/Create?spaceId={hash}`, rezerve edilebilirse `+ Rezervasyon Ekle`). Yönetim işlemleri (`Pasifleştir`/`Etkinleştir` POST aksiyonu ve mevcut `/Space/Delete/{id}` önizleme ekranına giden `Sil`) başlıktaki ikincil **`İşlemler ▾`** menüsüne alınır.

---

## 5. Eski Sekmelerden Olmayanlar (`Sözleşme Geçmişi`, `Rezervasyonlar`): Veri ve Servis Maliyeti

Bu iki sekmeyi geri getirmek **yalnız görünüm değişikliği değildir**; şema/migration gerektirmez ancak kapsam güvenli yeni okuma metotları gerektirir:

1. **Sözleşme Geçmişi (Orta-düşük servis maliyeti):**
   - Mevcut `ILeaseRepository.GetBySpaceIdAsync(int spaceId)` (`LeaseRepository.cs:253-260`) iki nedenle doğrudan kullanılamaz: (a) yalnız tam `spaceId` eşleşmesine bakar, yani bina veya kat detayında alt alanların sözleşmelerini getirmez; (b) `I` sınıfı kapsamsız iç metottur (`refactor-alan-p7f-kapsam-matrisi.md:71`), oysa çok alanlı bir sözleşmeyi (`A Blok + B Blok`) yalnız **tüm alanlarına yetkili** kullanıcı görebilir (`K32`, `LeaseScopeQueries.ApplyAllAreasScope`, `LeaseScopeQueries.cs:11-26`). Ayrıca `ListItemProjection` içinde `MonthlyAmount = 0` döner (`LeaseRepository.cs:50`).
   - **Gereken:** `ILeaseService` / `ILeaseRepository` içinde hedef alanı `EnsureInScope` ile doğrulayan, `s.Areas.Any(a => a.Space.Path.StartsWith(space.Path))` ile seçili alan + alt ağacındaki sözleşmeleri süzen, `ApplyAllAreasScope` uygulayan ve aylık bedeli toplu hesaplayan (`PropertyService.cs:81` emsali) `K` sınıfı bir okuma metodu. Çok alanlı sözleşmelerde Alan sütununda `(+N alan)` özeti gösterilir.
2. **Rezervasyonlar (Düşük servis maliyeti):**
   - `IReservationRepository` içinde alan veya alt ağaca göre süzme metodu yoktur (`IReservationRepository.cs:10-16`).
   - **Gereken:** `ReservationRepository.ProjectList` (`ReservationRepository.cs:111-154`) projeksiyonunu yeniden kullanan, `r.Space.Path.StartsWith(space.Path)` ve aktör `SpaceAccessScope` süzgeci uygulayan `K` sınıfı okuma metodu. Rezervasyon tek alana bağlı olduğundan `K32` çok-alan engeli yoktur.
3. **Performans:** 482 alanlı yapıda her düğüm açılışında tüm sözleşme ve rezervasyonları peşin çekmek yerine, ilk açılışta yalnız sekme sayaçlarını (`Count`) alıp listeyi ilgili sekme seçildiğinde (`?tab=sozlesmeler` / `?tab=rezervasyonlar`, sayfalı) yüklemek daha sağlıklıdır.

---

## 6. Onur'un Kararını Gerektiren Noktalar

1. **Derin ağaç gösterimi (`Bina → Kat → A3 → 18 Masa`):**
   - *Öneri:* **Seçenek C (2 seviye görünüm + grup kartından drill-down + alt ağaç araması).** *Gerekçe:* 166 alanlı bloklarda ekranı boğmaz, her derinlikte çalışır, aramayla masaya tek adımda indirir.
2. **Alt alan kartına tıklama davranışı:**
   - *Öneri:* Kartın ana tıklaması her zaman **o alanın kendi detay sayfasına** gitsin; `Kiraya Ver` / `Sözleşme` / `₺ Tarife` kart üzerinde küçük aksiyon ikonları veya detay başlığı butonları olsun. *Gerekçe:* Eski `Unit`'in kendi detay ekranı yoktu; yeni modelde her `Space`'in özellikleri, tarifesi, tarihçesi ve pasifleştirme/silme akışı var.
3. **Oluşturma ve düzenleme ekran yapısı:**
   - *Öneri:* Eski tasarımdaki gibi **ayrı `Create` ve `Edit` sayfaları**, ancak yalnız **tek alan düğümü** için (temel bilgiler + kökse adres + özellikler; alt alanları dev tek formda gömmeden). *Gerekçe:* `Genel Bilgiler`'i temiz salt-okunur özet haline getirir ve mevcut `POST` izin kontratlarını korur.
4. **Birim kartlarında aktif kiracı adı gösterimi:**
   - *Öneri:* **Gösterilsin** (`K32` kapsam süzgeçli toplu sorguyla; kapsam dışı çok alanlı sözleşmede kiracı adı gizlenip yalnız `Dolu`, paylaşımlı alanda `Grup (N kiracı)` yazılsın). *Gerekçe:* Eski kart görünümünün en yüksek operasyonel değeri hangi ofiste kimin oturduğunu bir bakışta göstermesiydi.
5. **`Sözleşme Geçmişi` ve `Rezervasyonlar` sekmeleri:**
   - *Öneri:* **İkisi de alt ağaç kapsamıyla eklensin** (sekme bazlı/sayfalı yükleme ile). *Gerekçe:* Hem bina hem kat hem `A3` grubu düzeyinde geçmişi görmeyi sağlar ve eski detay deneyimini tamamlar.
6. **`Tarifeler` sekmesi düzeni:**
   - *Öneri:* Üstte `_ParentRateCard` (miras özeti) + ortada mevcut tekil ekle/güncelle/sil tablosu (`Space.EditRate`) + altta `Rezervasyon Kuralı` kartı birleştirilsin (toplu matris POST'u açılmasın). *Gerekçe:* Sekme sayısını azaltır, üst tarifeyi görünür kılar ve yeni `POST` izni/migration gerektirmez.
7. **Kök liste ve detay KPI sayaçlarının neyi sayacağı:**
   - *Öneri:* Sayaçlar üst kapsayıcıları (`Bina`, `Kat`, `A3`) değil **yaprak kiralanabilir alanları** (veya üst alanı bizzat sözleşmedeyse onu) saysın; alanın kendi `Area` m²'si ayrı kutuda gösterilsin. *Gerekçe:* Mevcut veride bina ve katlar da `Rentable` olduğu için tüm düğümleri saymak "Kısmen dolu" adedini yapay şişirir (`K17` nedeniyle m² toplamı da çift sayım riski taşır).

---

## 7. Uygulama İçin Kaba İş Bölümü ve Riskler

- **Parça 1 — Servis ve Repository Okumaları (`Application`, `Infrastructure`):**
  - *Dosyalar:* `ISpaceService`, `SpaceService.cs`, `ISpaceRepository`, `SpaceRepository.cs`, `SpaceDtos.cs`; (Karar 4–5 ile) `ILeaseService`, `LeaseService.cs`, `ILeaseRepository`, `LeaseRepository.cs`, `IReservationService`, `ReservationService.cs`, `IReservationRepository`, `ReservationRepository.cs`.
  - *İş:* Kök kartları için adres (`City`, `District`), `CanCreateRoot`, arama/sayfalama (`TableQuery`); detay için breadcrumb ataları (`GetAncestorsAsync`), 2 seviyeli alt alan kart verisi + `K32` uyumlu aktif kiracı özeti, alt ağaç sözleşme/rezervasyon sorguları ve `IRateHierarchyService.GetParentForAsync` bağlantısı.
- **Parça 2 — Liste (`/Space`) ve Tekil `Create` / `Edit` Sayfaları (`Web`):**
  - *Dosyalar:* `SpaceController.cs`, `SpaceViewModels.cs`, `Views/Space/Index.cshtml`, `_SpaceFields.cshtml`, yeni `Views/Space/Create.cshtml` ve `Edit.cshtml`.
  - *İş:* Arama çubuğu, 3 sütunlu kök kart ızgarası, `_Pagination`, sağ üst `+ Yeni Alan`; `GET Create` / `GET Edit` aksiyonları (`PermissionCatalog.Space.Module` ile korunur; mevcut 8 `POST` endpoint adı ve izni değişmez).
- **Parça 3 — Alan Detay Ekranı (`/Space/{id}`) (`Web`):**
  - *Dosyalar:* `Views/Space/Tree.cshtml` (veya yeni alt alan kart/tablo partial'ları; `_TreeNode.cshtml` sadeleşir veya kalkar), `wwwroot/css/app.css` (`tokens.css` kurallarıyla).
  - *İş:* Breadcrumb, başlık + aksiyonlar, tam genişlik sekmeler, KPI kutuları, grup başlıklı kart/tablo geçişi, istemci filtre/arama.
- **Başlıca Riskler ve Mimari Kısıtlar:**
  - *Mimari testler:* `SpaceControllerArchitectureTests.cs:26-62` (her `GET` → `Space.Module`, her `POST` → `Space.<Action>`), `SpaceControllerTabRedirectTests.cs:179` (yeni `POST` eklenirse test ve `PermissionCatalog` güncellenmeli), `PermissionScopeArchitectureTests.cs:58-81` (Controller/View `IPermissionScopeReader` okuyamaz), `BusinessTimeArchitectureTests` (eski `Property/Details.cshtml:781`'deki `DateTime.Now` yasaktır; `IBusinessClock` servisten gelmelidir).
  - *Kapsam güvenliği (`K14`, `K32`):* Kiracı adı ve sözleşme geçmişi mutlaka `ApplyAllAreasScope` süzgecinden geçmeli; dar kapsamlı kullanıcıda görünür kökün `Address == null` olabileceği ve kapsam dışı üst atalara link verilmemesi ele alınmalıdır.
  - *Diğer ekranlara etki:* `Views/Shared/_SpaceTreePicker.cshtml` (sözleşme formu) ve `_SpaceScopeTree.cshtml` (kullanıcı kapsam formu) `Views/Space/*` dosyalarından tamamen bağımsızdır, etkilenmez. `Charge/Details.cshtml:123,130` (`/Space/{root}?node={id}`) ve `Home/Index.cshtml:471` (`/Space/{root}`) rotaları korunmalıdır.
- **Test / Kabul Önerisi:** `K32` kart kiracı gizliliği ve dar kapsamlı görünür kök için `SpaceServiceTests` integration testleri, `SpaceControllerTabRedirectTests` uyarlaması, tam mimari test paketi ve `DBTeknoPark_Test` (482 alan, `A3` 18 masa senaryosu) üzerinde tarayıcı kabulü.

---

## 8. Belirsizlikler (Kodda Doğrulanamayanlar)

1. **Diğer 4 kök binanın iç derinliği ve özellik değerleri:** Kurallar gereği `DBTeknoPark_Test`'e bağlanılmadı; `İbni Sina (A Blok)` ekran görüntüsünde 4 seviye (`Bina → Kat → A3 → Masa`, derinlik 0–3) doğrulandı, ancak diğer bloklarda derinliği 4'ü aşan dal veya dolu `SpaceAttributeValue` kaydı olup olmadığı DB'den teyit edilmedi (Seçenek A/C her derinlikte çalışır).
2. **Aynı katta yaprak alan + grup alanı karışımı:** Bir katın altında hem doğrudan kiralanan `Ofis` (yaprak) hem altında masalar olan `Açık Ofis` (`A3`) bulunabileceği öngörüldü; gerçek aktarım verisindeki dağılımı DB sorgulanmadığı için tahmindir.
3. **Rezervasyon oluşturma linkinde `SpaceId` bağlama biçimi:** `LeaseController.Create` (`LeaseController.cs:139`) ve `PreAllocationController.Create` (`PreAllocationController.cs:50`) HashId ile çalışırken, `ReservationController.Create` (`ReservationController.cs:97`, `ReservationCreateQueryViewModel.cs:5`) query nesnesi üzerinden `int? SpaceId` almaktadır; karttan hızlı rezervasyon linki verilirken model binder davranışı tarayıcıda doğrulanmalıdır.
