# Kurum bazlı yapı — sentez ve öneri

> Tarih: 2026-12-24 · Dal: `alan-hiyerarsisi` · Durum: **analiz, karar bekliyor** (kod değişmedi)
> Kaynak raporlar (10 okuma ajanı, salt okuma, dosya:satır kanıtlı):
> [01 Sözleşme](01-sozlesme.md) · [02 Tahakkuk ve fiyat](02-tahakkuk-fiyat.md) · [03 Ödeme ve banka](03-odeme-banka.md) · [04 Rezervasyon](04-rezervasyon.md) · [05 Alan](05-alan.md) · [06 Kiracı](06-kiraci.md) · [07 Kimlik ve yetki](07-kimlik-yetki.md) · [08 Ayar, rapor, belge](08-ayar-rapor-belge.md) · [09 Ön yüz](09-on-yuz.md) · [10 Altyapı](10-altyapi.md)
> Örnek alınan projeler: `D:\GitUnipa\EbysProxy` (hedef model), `D:\GitUnipa\SmsService`. Vault notu: `projects/UniTeknoPark/isler/2026-12-24-kurum-bazli-servis-yapisi.md`.

## 0. Kısa özet

- **İstek (Onur):** Uygulama açılışta bir kez okunan bir parametreyle kurum seçecek. İki kategori var: **Özel** (teknoparklar; bugün Ege'nin teknoparkı) ve **Kamu** (üniversitelerin kendi taşınmazları; bugün Ege Üniversitesi/DESİS). Ortak kod base'de, kuruma özel kod ayrı sınıflarda olacak. Yeni gelen kurum mevcut kurumları değiştirmeyecek. Servis kuralları ve ön yüz birlikte ele alınacak.
- **Bugünkü durum:** Kodda "kurum" kavramı hiç yok. Kamu için eklenen farklar üç yerde dağınık:
  1. İki global sistem ayarı: `Lease.AnchoredMonthlyPeriods`, `Payment.OnlinePaymentEnabled`.
  2. Sözleşme alanı `BillingPeriod` (1/3/12).
  3. DESİS aracının kendi içinde verdiği kararlar: ayarları açıp kapatıyor, yer tutucu kiracı, kategori ve sektör kullanıyor.

  Kodda `if (kurum == …)` dalı yok. Bu iyi haber: temiz bir başlangıç noktası var.
- **Ana ayrışma ekseni "faturalama takvimi":** Dönem nasıl kurulur, kıst nasıl hesaplanır, tarife nasıl dondurulur, kira dışı kalem eklenebilir mi. Bu tek eksen sözleşmeyi, tahakkuku, TÜFE'nin yürürlüğünü, uzatmayı, feshi, yeniden üretimi, istatistiği ve formu birlikte etkiliyor. Bugün bu bilgi tek bir bool'dan geliyor ve 7'den fazla serviste tekrar hesaplanıyor.
- **Önerilen yön:**
  - Davranış farkını servisleri kalıtmakla değil, **kural nesneleriyle** taşımak. Bu nesneler bir *base + kategori + kurum* sınıf zinciri olur ve açılışta bir kez kaydedilir.
  - Değer farkları için **kurum profili**: yetenekler, marka, varsayılanlar.
  - Modül açma/kapamayı **tek kaynaktan** yönetmek.
  - Ön yüzde **yetenek bayrakları ve marka teması** kullanmak, view kopyalamamak.
  - Kural: **"değer farkı = profil ya da ayar, algoritma farkı = sınıf, modül farkı = yetenek."**

## 1. Onur'un ön tahmini — kanıta göre

| Tahmin | Sonuç | Kanıt / not |
|---|---|---|
| KDV herkeste ortak | **Doğru.** Hesap ve yuvarlama tek yerde (`VatPolicy`), oran veri | 02, 01. KDV %0 sözleşmeler veri farkı. `RentIncreasePolicy`'de `?? 20` sabiti var |
| TÜFE herkeste ortak | **Formül ortak, zamanlama değil.** Artışın yürürlük tarihi takvime (`BillingSchedule`) bağlı | 01 §2, 02 §2. TÜFE her sözleşmede ayrı bir bayrakla açılıyor (`IsTufeIncreaseEnabled`) |
| Alan yapısı büyük ölçüde ortak | **Doğru.** Domain ve servislerde kurum dalı yok; farklar veride: tür, attribute, ağaç düzeni (mülkiyet → ilçe) | 05. Kamu için riskler: kökte adres zorunluluğu, kod tekilliği, m² bilinmiyor |
| Kiracı yapısı büyük ölçüde ortak | **Çekirdek ortak**: kimlik, iletişim, kullanıcı, rol, davet, kapsam. **Sınıflandırma ve zorunlu alanlar farklı** | 06. Kiracı **kategorisi aynı zamanda fiyat ekseni** (tarife matrisi kategori × borç tipi × yıl). Sektörün kamuda karşılığı yok |
| Farklar sözleşme, tahakkuk, tahsilatta başlar | **Sözleşme ve tahakkukta doğru**: takvim, kıst, ×N dondurma, kira dışı yasağı. **Tahsilatta bugün kod farkı yok**; adaylar mutabakat, gecikme faizi, kanal ve dekont kuralı | 01, 02, 03 |
| (ek) | **Modül farkı** var: online ödeme/mağaza/banka, rezervasyon, ön tahsis, grup sözleşme, kiracı portalı kurumda olmayabilir | 03, 04, 07, 08 |
| (ek) | **Marka ve terim farkı** var: "UniMulkTakip" yaklaşık 25 yerde sabit, Help'te "teknopark" geçiyor | 07, 08, 09 |

## 2. Ortak çekirdek — base'de kalır, kuruma açılmaz

Bu parçalar her kurumda aynı. Kurum sınıfı bunları **değiştiremez**: virtual değil, hook dışında kalır.

- **Güvenlik:**
  - Rol → izin → kapsam modeli; modül ve eylem şartı.
  - Kapsamın serviste kontrolü ve kapsam yoksa reddetme (fail-closed).
  - Süper admin baypası, Internal/Tenant izin ayrımı (07).
- **Bütünlük:**
  - Kilitler ve kilit sırası (`ReservationLocking`, kök kilidi, applock), RowVersion.
  - Transaction proxy, audit interceptor'ları.
  - Global filtreler: validasyon, `BusinessRuleExceptionFilter` (07 §4, 10 §1).
- **Para tutarlılığı:**
  - Kalan bakiye = toplam − onaylı − bekleyen; onayda borç aşılamaz; `PaidAmount` güncellemesi (03).
  - Yeniden üretimde korunan tahakkuk sınıfları (02: `ChargeRegenerationPolicy`).
  - Tutar = round(baz × katsayı) + KDV; kalem gruplama (02).
- **Alan ağacı:** Path ve derinlik, üst alanın değiştirilememesi, m² kilidi, kullanım değişikliği engelleri, doluluk hesabı (05).
- **Kiracı kimliği:** TCKN algoritması, 10 haneli VKN, gerçek kişide vergi dairesi/sicil/MERSİS olmaması, tekillik, geçmişi olan kiracının silinememesi (06).
- **Durum makineleri:** Sözleşme (Draft/Revizyon/Active/Ended/Terminated), tahakkuk durumu, ödeme durumu (Pending → Approved/Rejected), rezervasyon yaşam döngüsü. Yeni bir **ara durum** (ör. kamuda ek onay, "mutabakat bekliyor") enum'a ve DB'ye eklenir. Bu bir kategori kararıdır ama yine **ortak enum** olarak eklenir.
- **Ön yüz iskeleti:** `uni-*` bileşenleri, layout'lar, token adları, form, tablo ve filtre kalıpları, sözleşme formunun adım iskeleti (09 §5).
- **Altyapı:** Tek `ApplicationDbContext`, tek migration zinciri, tek şema (10 §5).

## 3. Değişim noktaları envanteri

Tür: **D** = değer (profil/ayar), **A** = algoritma (kural sınıfı/hook), **M** = modül (yetenek), **G** = görünüm (bayrak/marka/metin).
Seviye: **K** = kategori varsayılanı, **Ku** = kurum ezebilir. Öncelik: kanıtlı fark = **1**, olası fark = **2**, belirsiz = **3**.

| # | Konu | Bugün nerede | Tür | Seviye | Öncelik |
|---|---|---|---|---|---|
| V1 | Aylık dönemin başlangıç gününe bağlanması (çapalı) | Ayar `Lease.AnchoredMonthlyPeriods` + 7'den fazla servis (02 §Ana sonuç) | A | K (Kamu=evet, Özel=hayır), Ku | 1 |
| V2 | Kıst: ÷30 ya da gerçek gün | `ChargeProrationPolicy` / `BillingPeriodPolicy` (02) | A | K | 1 |
| V3 | Dondurulan dönem bedeli = aylık × N | `LeaseRateFreezeService:90-111` (01, 02) | A | K | 1 |
| V4 | Kira dışı kalem yasağı (3/12 ve çapalı aylık) | 3 kopya: `LeaseApplicationRules:159-162,192-204`, Freeze:64-88, ~653 (01) | A | K | 1 (S5) |
| V5 | İzin verilen dönemler (1/3/12) | `LeaseInputRules`, `_LeaseForm:14,112` | D | K, Ku | 2 (S4) |
| V6 | Uzatma bitişinin dönem sonu olması, uzatma başlangıcı | `LeaseApplicationRules:~418-425`, `LeaseRateSelectionPolicy` | A | V1'e bağlı | 1 |
| V7 | TÜFE yürürlük ve yeniden üretim tarihleri | `TufeIncreasePolicy:28-34`, `LeaseTufeIncreaseService:~218`, repository SQL kopyası | A | V1'e bağlı | 1 |
| V8 | Ödeme ek süresi üst sınırı (30 gün) | `LeaseSchedulePolicy`, view'larda `max=30` | D | Ku | 3 |
| V9 | Paylaşımlı grup sözleşme | `LeaseGroupService`, `_LeaseKindChoice` | M | K | 2 |
| V10 | Onay zinciri ve onay ön koşulları (ihale, encümen belgesi) | Tek kademe (`LeaseApplicationLifecycle`) | A + ortak enum | K | 3 (S8) |
| V11 | Numara biçimleri (SZL/THK/ODM/RZV/KRC) | `*NumberPolicy` (5 adet, bazıları iki kopya) | D | Ku | 3 |
| V12 | Kiracı kategorisi (aynı zamanda fiyat ekseni) | `RateSchedule`, `BatchRateResolver`, `SpaceRateResolver` (05, 06) | A/D | K | 1 (S6) |
| V13 | Sektör | Form + validator + servis + DESİS aracı (4 yer) | M/G | K | 2 |
| V14 | Kiracı zorunlu alanları (telefon, e-posta, adres, TaxNo) | `TenantInputGuards` (statik) + validator + form JS (06) | D (alan politikası) | K | 1 |
| V15 | Kökte adres zorunluluğu, kod tekilliği ve kaynağı | `SpaceService:241-288` (05) | D/A | K | 2 |
| V16 | Fiyat kaynağı zinciri (alan → atalar → genel tarife) | `SpaceRateResolver:16-58` | A | K | 2 (S6) |
| V17 | Online ödeme, mağaza, banka eşleştirme | Ayar `Payment.OnlinePaymentEnabled` + `RequireOnlinePaymentEnabledAttribute` | M | K, Ku | 1 |
| V18 | Ödeme kanalları ve dekont zorunluluğu | `PaymentService:133-183`, iki view'da sabit (03) | D | K, Ku | 2 |
| V19 | Mutabakat bekleyen ödeme durumu | Yalnız DESİS aracında açıklama metni (03) | ortak enum + A | K | 3 (S9) |
| V20 | Gecikme faizi (amme alacağı) | Yok (03, 08) | A (`ILateFeeCalculator`) | K | 3 (S9) |
| V21 | Rezervasyon modülü ve ücret modeli | `ReservationService` (972 satır), `ReservationPricingPolicy` (04) | M + A | K, Ku | 2 (S7) |
| V22 | Ön tahsis | `PreAllocationService`, izinler (05) | M | K | 2 (S7) |
| V23 | Kiracı portalı (davet, panel) | `TenantPanel`, `_KiraciSidebar` (06) | M | K | 2 (S7) |
| V24 | Belge türü başlangıç seti | Yalnız `ODEME_DEKONT` sistem türü; diğerleri demo seed'de (08) | D (profil kataloğu) | Ku | 2 |
| V25 | Dashboard blokları ve gelir tanımı | `HomeDashboardService.GetDashboardAsync` (325 satırlık tek metot) | M/G + A | K | 2 |
| V26 | Raporlar (kamu raporu, Excel/PDF) | Tek rapor, dışa aktarım yok (08) | M (`IReportDefinition`) | Ku | 3 |
| V27 | Marka: ürün adı, logo, tema, e-posta konusu ve imzası | ~25 sabit yer (09 §3) | G | Ku | 1 (S10) |
| V28 | Terimler (tahsis, ecrimisil…) ve Help metinleri | Help'te 7 dosya "teknopark" (09) | G | K, Ku | 2 (S10) |
| V29 | Kimlik doğrulama (SSO/LDAP), parola politikası | `IdentityModule:14-37` (07) | A | K, Ku | 3 (S11) |
| V30 | Banka dosya formatı, POS sağlayıcısı | `IBankaHareketiParser` (yalnız Akbank), `IOnlinePaymentProvider` (yalnız Paratika) | Strateji, **kurum değil** | Mağaza/dosya düzeyi | 2 |
| V31 | İş saat dilimi | Ayar `General.BusinessTimeZoneId` | Dağıtım sabiti | — | 2 |

Not: V30 bilinçli olarak kurum ekseninin dışında. Hangi POS'un ya da bankanın kullanılacağı mağaza hesabının ya da yüklenen dosyanın özelliği. Bugünkü "hepsi kayıtlı, koda göre seçilir" yapısı doğru ve korunmalı (03 §4).

## 4. Önerilen mimari

### 4.1 Kurum kimliği ve açılış
- **Parametre:** `Institution:Code` değeri, ortam değişkeni olarak `Institution__Code`. Hem appsettings'ten hem ortam değişkeninden okunabilir; EbysProxy'deki gibi. DB'den okunamaz, çünkü DI kaydı `Build`'den önce yapılıyor (08 §4).
- **Kod listesi:** Açık bir sözlük. Örnek: `EgeTeknopark` → kategori Özel, `EgeUniversitesi` → kategori Kamu. `Enum.TryParse` kullanılmaz, çünkü sayısal değeri de kabul eder (10 §2).
- **Fail-closed:** Kurum değeri boşsa, bilinmiyorsa ya da kayıtları eksikse uygulama **açılmaz**. EbysProxy'deki "varsayılan = base" davranışı **alınmaz**: yanlış kurumla sessizce çalışmak yanlış mali veri üretir.
- **DB damgası:** Veritabanına kurum kodu yazılır. Açılışta `BranchDatabaseGuard`'ın yanında karşılaştırılır; uyuşmazsa uygulama açılmaz. Böylece Teknopark kodu DESİS veritabanında çalışamaz (08 §4, 10 §2).
- **Aynı parametre her yerde:** Web, DESİS/Excel aracı (`DbContextProvider`, `ImportServices`) ve testler aynı parametreyi kullanır. Araç beklediği kurumu doğrular (10 §2).

### 4.2 Kurum profili (değer, yetenek, marka) — `IInstitutionProfile`
Application katmanında, MVC'den bağımsız, singleton bir nesne. İçeriği:
- `Code`, `Category`
- `Capabilities`: hangi modüller var — OnlinePayment, Reservation, PreAllocation, GroupLease, TenantPortal, Sector…
- `Branding`: ürün adı, logo yolu, tema dosyası, e-posta imzası.
- `Terms`: küçük bir terim sözlüğü.
- `SettingDefaults`: kuruma göre ayar varsayılanları ve ekranda gizlenecek ayarlar.

Profil, kategori varsayılanından başlar; kurum sınıfı bunu ezebilir. React'e geçildiğinde aynı içerik bir "app-config" ucuyla verilir (09 §4).

### 4.3 Davranış farkı — kural nesneleri (base → kategori → kurum)

**Neden servis kalıtımı değil:**
- `LeaseService` 1151 satır ve 21 bağımlılık. Türetilen her sınıf bu ctor listesini tekrarlar; base'e eklenen her bağımlılık bütün kurum sınıflarını ve testleri kırar (10 §3).
- Takvim kuralı 7'den fazla serviste okunuyor. Yalnız bir servisi türetmek tutarsızlık üretir (02, 01).
- Tekil ve grup akışları ayrı servisler; servis türetilirse iki ayrı kalıtım ağacı oluşur (01 §4).
- 49 statik policy override edilemez. Kural nesnesi bunları içine alır ve çağırır, yeniden yazmaz.

**Yapı:** Her değişim noktası için dar bir arayüz, bunun abstract base'i, kategori sınıfı ve kurum yaprağı:
```
IBillingRules ← BillingRulesBase (ortak iskelet, protected virtual hook'lar)
               ← OzelBillingRules  ← EgeTeknoparkBillingRules
               ← KamuBillingRules  ← EgeUniversitesiBillingRules
```

**İlk kural arayüzleri** (kanıtlı farklar):
- `IBillingRules`: V1–V7.
  - Dönemleri üret, kıst hesapla, vade hesapla.
  - Dönem bedeli (×N), kira dışı kalem izni.
  - Uzatma başlangıcı ve bitişinin geçerliliği.
  - TÜFE tarihleri, yeniden üretim başlangıcı, fesihte ilk iptal edilecek dönem.
  - Taslak imza 02 §4'te.
- `ITenantFieldPolicy`: V13–V14. Zorunlu alanlar ve sınıflandırma. Servis, validator ve form JS aynı politikayı okur (06 §5).
- `IPaymentPolicy`: V18, sonra V19–V20. Kanallar, dekont, ilk durum, onay ön koşulu (03 §4).

**Sonraki aşama, ihtiyaç kanıtlandıkça:**
- `IReservationPricing`, `IReservationApprovalRules`: V21; önce `ReservationService` bölünür (04 §4).
- `ILeaseApprovalRules`: V10.
- `ISpaceRules`: V15–V16.

**Template method dar tutulur:** Büyük servislerde yalnız birkaç gerçek adım `protected virtual` olur. Örnek: `ChargeGenerationService.BuildCharge` ve numara üretimi (02 §4). Kilit, transaction, kapsam, bakiye ve audit **asla** virtual olmaz.

**Hiyerarşi kuralı (yeni kurum mevcut kurumu değiştirmesin):**
- **Her kurumun kendi yaprak sınıfı olur**, boş bile olsa açıkça kaydedilir.
- Yeni bir teknopark farklı bir şey isterse yalnız **kendi yaprağında** override yapılır.
- Kategori sınıfı yalnız "bu kategorideki *bütün* kurumlar için" kararlarla değişir.
- Her kurum yaprağı **karakterizasyon testiyle** kilitlenir. Kategoride yapılan bir değişiklik mevcut kurumu etkilerse kendi testi kırılır ve fark görünür.
- Ara kategori sınıfı yalnız gerçekten paylaşılan bir davranış varsa açılır. Rezervasyonda bugün kategori farkı kanıtı yok; boş ara sınıf açılmaz (04 §7).

### 4.4 DI kaydı
- **Biçim:** Kurum başına bir extension: `AddInstitution(profile)` → `AddKamu()` → `AddEgeUniversitesi()`. Kategori ve kurum farkları bu dosyalarda toplanır; DESİS aracı da aynı extension'ı çağırır (10 §4).
- **Kayıt kuralları** (kodda doğrulandı):
  - Kurum sınıfları **tip kaydıyla** eklenir: `services.Replace(ServiceDescriptor.Scoped<IX, KurumX>())`. Factory (`sp => …`) **yasak**, çünkü `AddTransactionalProxies` yalnız `ImplementationType` dolu kayıtları sarar; factory'de transaction sessizce kaybolur (`src/KiraTakip.Infrastructure/Transactions/ServiceCollectionExtensions.cs:23-27`).
  - Kurum kayıtları `AddTransactionalProxies`'ten (`Program.cs:19`) **önce** yapılır.
  - Keyed services kullanılmaz: açılışta tek seçim yapıldığı için gerekmez, üstelik proxy ile uyumsuz olabilir (10 §4).
- **Reflection kayıtları uyarlanmalı:**
  - `AddBusinessRulesModule` bir arayüz için `types.Single` bekliyor (`ApplicationModule.cs:137`). Kuruma özel bir `*BusinessRules` eklenirse açılışta hata verir; bu kayıt ya kurumu bilecek ya da kurum kuralları bu mekanizmanın dışında tutulacak.
  - `ValidationModule` aynı tip için iki validator görürse sonuncusunu sessizce seçer (10 §4).

### 4.5 Modül aç/kapa — tek kaynak
`Capabilities` tek bir yerden okunur ve şu noktaların hepsini besler (07 §3, 04 §4):
1. `PermissionEvaluator`: bilinen izin ve modül kümesi etkin modüllerle süzülür; süper admin baypası da kapalı modülü açamaz. Sınıf bugün statik; DI'a çevrilir ya da açılışta bir kez yapılandırılır.
2. Policy kayıtları **süzülmez**. Kayıtlı olmayan bir policy istek anında exception verir; bu yüzden kapalı modül policy listesinde kalır, değerlendiricide reddedilir.
3. Controller kapısı: `RequireOnlinePaymentEnabledAttribute` örnek alınarak genel bir `RequireModule` filtresi yapılır. 404 ya da 403 kararı S12.
4. İzin ağacı ekranları (`AdminRoleController`, `TenantRoleController`), rol doğrulama, "Kiracı Yöneticisi" seed'i.
5. Menü: `_Sidebar` önce tek bir menü tanımına çevrilir (öğe = modül + gereken yetenek), ardından `_KiraciSidebar`.
6. Ana sayfa blokları, raporlar, hosted service'ler (rezervasyon tamamlama), ayar ekranı grupları, Help bölümleri.

Kapalı bir modülün geçmiş verisi (ör. rezervasyon tahakkukları) okunmaya devam eder; enum'lar ve şema ortak kalır (04 §4).

### 4.6 Ön yüz
- **Önerilen:** yetenek bayrakları + marka teması + dar kapsamlı metin kaynağı (09 §4).
  - **Bayraklar:** `Capabilities`/`LeaseCapabilities` DTO'su view model'e ya da `_ViewImports`'taki profile verilir. Bugünkü desenle aynı: `CanStartOnlinePayment`, `AnchoredMonthlyPeriods`. View'da kurum adıyla `if` yazılmaz.
  - **Tema:** `tokens.<kurum>.css` yalnız `--rgb-*` ve font değişkenlerini ezer, `_BrandHead`'den sonra yüklenir.
  - **Marka:** ürün adı, logo ve e-posta imzası `Branding`'den gelir. E-posta şablonları `EmailTemplates/{Kurum}/{Ad}` yolunda aranır, yoksa ortak şablon kullanılır.
  - **Terimler:** küçük bir sözlük. Tam lokalizasyon yapılmaz (77 dosyada 385 satır etkilenir).
- **İstisna:** Kuruma özel bir blok gerekirse partial ya da ViewComponent yuvası açılır.
- **Yapılmayacak:** ViewLocationExpander ile view kopyalama (09 §4a). Kopyalar ortak kodun düzeltmelerinden kopar, view metnine bakan mimari testler override'ı görmez, React'e de taşınmaz.
- **Gizlenen alan sunucuda da reddedilir ya da yok sayılır** (Alpine riski, 09 §6).
- **Önce bölünecek büyük view'lar:** `Lease/Details` (1299 satır), `Space/Tree` (1219), `Home/Index` (982).

### 4.7 Veri modeli
- **Şema:** Bütün kurumlar için tek şema ve tek migration zinciri.
- **Kuruma göre şema yok:** `IModelCacheKeyFactory` gibi yollarla kuruma göre değişen şema kurulmaz.
- **Kalıcı ve tipli kurum alanları:** 1:1 uzantı tablosu kullanılır (ör. `LeaseKamuBilgisi`). Tablo her DB'de oluşur, yalnız ilgili kurum doldurur.
- **Yalnız bilgi amaçlı alanlar:** mevcut attribute (EAV) mekanizmasıyla tutulur. Ada, parsel, pafta bugün böyle tutuluyor. Arama, rapor ya da zorunluluk gerekirse tipli alana geçilir (S13).
- **Kurum verisi `HasData`'ya girmez:** migration her kuruma uygulanır. Kurumun başlangıç verisi (belge türleri, borç tipleri, kategori) açılışta, profil başına, tekrar çalıştırılsa da aynı sonucu veren bir seed ile yüklenir.
- **Seed'i ayır:** sistem tanımları ile Ege'ye özel demo verisi birbirinden ayrılır (10 §5).

### 4.8 Mevcut ayarların akıbeti (öneri)

| Ayar | Öneri |
|---|---|
| `Lease.AnchoredMonthlyPeriods` | **Profile ya da kurala taşınır.** Kategori varsayılanı Kamu = evet, Özel = hayır; kurum ezebilir. Ayar ekranından kalkar. Bugünkü "aylık sözleşme varken kilitli" davranışı zaten bunun bir **kimlik** olduğunu gösteriyor (08 §2). DB'deki değer profille çelişirse açılış hata verir |
| `Payment.OnlinePaymentEnabled` | İki katman: profilde "modül var mı" (`Capabilities.OnlinePayment`), ayarda "şu an açık mı" |
| `General.BusinessTimeZoneId` | Dağıtım sabitine dönüşür ya da kilitlenir. Çalışırken değişirse geçmiş kayıtların anlamı kayar |
| Diğerleri (hatırlatma, eşikler, rezervasyon süreleri, davet) | Kullanıcı ayarı olarak kalır; ilk değeri profil verebilir |

DesisToolSetup'ın ayar değiştiren kodu (`DisableOnlinePaymentAsync`, `EnableAnchoredMonthlyAsync`) profile taşınınca kalkar.

## 5. Geçişten önce yapılacak temizlik

Bunlar kurum yapısından bağımsız ama hook noktalarını açmak için gerekli:
1. **Karakterizasyon testleri:** Bugünkü Ege Teknopark davranışı ve çapalı/Kamu davranışı; dönem, kıst, dondurma, uzatma, TÜFE, fesih ve yeniden üretim için. Servisleri `new` ile kuran testler (~10 dosya) tek bir fabrikaya toplanır (02 §6, 10 §6).
2. **Tekrarları birleştir:**
   - Takvim hesabı (`ScheduleOf`/`BillingSchedule.From`, 7 yer) → `IBillingRules`.
   - Kira dışı yasağının 3 kopyası.
   - Numara üreticilerinin kopyaları.
   - LS ve LGS'deki neredeyse aynı uzatma gövdesi.
   - TÜFE bekleme kuralının SQL kopyası.
3. **Büyük sınıfları böl:**
   - `ReservationService` → Query / Command / RateRule.
   - `HomeDashboardService.GetDashboardAsync` → bloklar.
   - Büyük view'lar → partial'lar.
4. **Ön yüz:**
   - Sidebar → menü tanımı.
   - Marka sabitleri → tek kaynak.
   - Ödeme kanalı ve banka listeleri → politikadan ya da DI'dan.
5. **Yetki:** `PermissionEvaluator` statikten çıkarılır.
6. **Mimari testler:**
   - Kurum kodu yalnız `DependencyInjection/`, açılış ve araç kodunda geçebilir; ortak serviste ve view'da `if/switch (kurum…)` yasak.
   - Her kurumun bütün kural arayüzleri tip kaydıyla kayıtlı mı?
   - Kurum servisleri proxy ile sarılı mı?
   - Her kurum enum değeri için `ValidateOnBuild` ile kurulum testi (10 §6).

## 6. Önerilen faz sırası (karar sonrası netleşir)

| Faz | İçerik | Neden bu sırada |
|---|---|---|
| F0 | §8'deki kararlar | Tasarım bunlara bağlı |
| F1 | Kurum parametresi, profil, fail-closed, DB damgası, `AddInstitution` iskeleti, mimari testler. **Davranış değişmez** (iki kurum da bugünkü davranışla) | En düşük risk, temel |
| F2 | Karakterizasyon testleri + §5 madde 2 (tekrarları birleştirme) | Hook'tan önce güvenlik ağı |
| F3 | `IBillingRules` (V1–V7); `AnchoredMonthlyPeriods` profile taşınır | İlk ve en büyük kanıtlı fark |
| F4 | Modül aç/kapa tek kaynak (V9, V17, V21–V23) + menü tanımı + marka/tema (V27) | Ön yüzde en görünür fark |
| F5 | `ITenantFieldPolicy` (V13–V14), kategori/fiyat ekseni (V12, V16), `IPaymentPolicy` (V18) | Kamu kararlarına (S6, S9) bağlı |
| F6 | İhtiyaç kanıtlandıkça: onay zinciri, mutabakat durumu, gecikme faizi, rezervasyon ücret modeli, kamu raporları, SSO | Kurum isteği gelince |

Her faz kendi planı, onayı ve Opus denetimiyle yürür.

## 7. Kurumdan bağımsız, ajanların gördüğü olası hatalar

> **Doğrulanmadı.** Ajanlar kodu okuyarak çıkardı; çalıştırılmadı. Ayrı iş olarak ele alınmalı.

| Alan | Bulgu | Rapor |
|---|---|---|
| Rezervasyon | Tahakkuka aktarılmadan "tamamlandı" olan ücretli rezervasyon bir daha aktarılamıyor (gelir kaçağı) | 04 §6.1 |
| Rezervasyon | Tahakkuku oluşmuş rezervasyon güncellenebiliyor, tahakkuk eski kalıyor; aktarımda alan kilidi alınmıyor | 04 §6.2-3 |
| Ödeme | POS'ta bekleyen tutar bakiyeye girmiyor; `CompleteAsync` kalan borcu kontrol etmiyor (fazla tahsilat) | 03 §6.1 |
| Ödeme | POS callback'i ya da arka plan sorgusu yok (bilinen İç Faz 8); takılan deneme kalemi kilitleyebiliyor | 03 §6.2-3 |
| Ödeme | Ödeme No yarışı: numaralar belleğe okunuyor, kilit kalem bazlı | 03 §6.5 |
| Banka | Import tekrar edilebilir değil: aynı dosya iki kez yüklenebiliyor, okunamayan satır sessizce atlanıyor | 03 §6.6 |
| Tahakkuk | Kısmi ödenmiş gecikmiş tahakkuk policy'de `PartiallyPaid`, repository'de `Overdue` | 02 §6 |
| Tahakkuk | Fark borcunun vadesi eski dönem başından hesaplanıyor; vade yeniden hesabı fark borçlarını atlıyor | 02 §6 |
| Tahakkuk | Manuel borç KDV önizlemesi JS'te `Math.round`, sunucuda `ToEven` (0,01 fark) | 02 §5 |
| Güvenlik | Seed admin parolası koda gömülü ve her ortamda seed'leniyor | 07 §5 |
| DESİS verisi | m² bilinmeyen yere 1 m² yazılıyor; kimliği eksik gerçek kişi "Tüzel" kaydediliyor; yer tutucu e-postalar | 05 §7, 06 §7 |
| Kiracı | Kişi türü güncellemede serbestçe değişiyor, belge uyumu yeniden kontrol edilmiyor | 06 §7 |
| Doküman | CLAUDE.md'deki "Roller: SistemYonetici · KiraciYoneticisi" satırı koddan sapmış; SistemYonetici bir `IsSuperAdmin` bayrağı | 07 §1 |

## 8. Onur'un kararını bekleyen sorular

**Alınan kararlar:**
- **S1 (Onur, 2026-12-24):** Her kurum ayrı kurulum ve ayrı DB. Neden: açılışta tek kurum seçimi; tablolara kurum kolonu ve sorgu filtresi gerekmez.
- **S2 (Onur, 2026-12-24): A.** Ortak kod nötr; zincir Ortak → Kategori (Özel/Kamu) → Kurum yaprağı. Ege teknoparkının da kendi (başta boş) sınıfı olur. Neden: yeni teknopark kendi sınıfında değişir, mevcut kurum etkilenmez; kategori değişirse kurum testleri gösterir.
- **S3 (Onur, 2026-12-24): A.** `Lease.AnchoredMonthlyPeriods` sistem ayarından kalkar, kurum kimliğine taşınır (Kamu açık, Özel kapalı, kurum ezebilir). Ekrandan değiştirilemez; DB'deki eski değer kurumun kuralıyla çelişirse açılış durur; DESİS aracındaki ayar açma kodu kalkar.
- **S4 (Onur, 2026-12-24): B.** Faturalama dönemi seçenekleri kurumun kuralından gelir: Özel'de yalnız Aylık, Kamu'da Aylık/3 Aylık/Yıllık; kurum yaprağı açabilir. Neden: teknoparkta bugün yalnız aylık sözleşme var (DBTeknoPark_Test: 14 aylık, 3/12 yok); yeni teknopark isterse kendi sınıfında açar.
- **S5 (Onur, 2026-12-24): B, ortak kural; kurum yapısından önce ayrı iş olarak yapılır.** Kira dışı kalem yasağı kalkar. Davranışı "Aylık Sabit" olan her borç tipi (kira olsun olmasın) dönemdeki ay sayısıyla çarpılır (aylık ×1, 3 aylık ×3, yıllık ×12). "İlk ay tek sefer" kalemler ilk dönemde bir kez, çarpılmadan kesilir. Kısa son dönem kiradaki gibi gün oranıyla kesilir. Dönem ortasında tarife değişirse dönem başının tarifesi geçerlidir. Kira muafiyetinde yalnız kira kesilmez. "Kullanıcı Manuel" ve rezervasyon tipleri sözleşme tarifesine hiç girmez, kapsam dışıdır. Neden: yasak iş kuralı değil, dönemli hesabın eksik desteğiydi (Onur'un örneği: giriş 1.000 + kira 5.000×3 = 16.000).
- **S6 (Onur, 2026-12-24): B.** Kamuda kiracı kategorisi yok: kiracılar gizli varsayılan "Kiracı" kategorisine bağlanır, kategori seçimi ve kategoriye göre tarife girişi kamu ekranlarında görünmez; fiyat sözleşmede girilir. Kamuda sektör alanı da yok. Tarife zinciri altta bozulmaz. Neden: DESİS'te 80 kiracının hepsi tek kategoride, 486 kira tutarının hepsi sözleşme bedeli; alan/genel tarife yok.
- **S12 (Onur, 2026-12-24): A.** Kurumda kapalı modülün adresi 404 döner; süper yönetici de göremez.
- **Sıra (Onur, 2026-12-24):** S7–S13 ve diğer kamu istekleri kurum yapısı (iskelet) kurulduktan sonra Onur tarafından tek tek verilecek; her biri ilgili kurum/kategori sınıfında uygulanır.

Önem sırasıyla. Her soru birden çok raporda tekrar etti.

| # | Soru | Seçenekler | Öneri |
|---|---|---|---|
| S1 | Bir kurum = ayrı kurulum ve ayrı DB mi? (Ege Teknopark ile Ege Üniversitesi ayrı mı?) | A) Evet, ayrı kurulum + ayrı DB · B) Aynı DB'de birden çok kurum | **A.** "Açılışta bir kez seçim" bunu gerektiriyor. B, bütün tablolara kurum kolonu ve sorgu filtresi demek; bambaşka bir proje |
| S2 | Bugünkü davranış nerede duracak? | A) Base nötr; Ege Teknopark davranışı Özel kategori + kendi yaprağında · B) Bugünkü kod base, kamu farkları türetilmiş | **A.** Yeni teknopark geldiğinde mevcut kurumun değişmemesi isteğine uyan bu |
| S3 | `Lease.AnchoredMonthlyPeriods` ayar mı kalsın, kurum kimliği mi olsun? | A) Profile taşınsın (Kamu = evet, Özel = hayır, kurum ezebilir) · B) Ayar olarak kalsın | **A** |
| S4 | 3 ve 12 aylık dönem teknoparkta da açık kalsın mı? | A) Herkese açık · B) Yalnız kamuda | Karar senin; kod ikisini de destekliyor |
| S5 | Kira dışı kalem yasağı (3/12 ve çapalı aylık) gerçek bir kamu kuralı mı, yoksa dönemli hesabın henüz yapılmamış desteği mi? (2026-12-24'te "şimdilik değişmesin" dedin) | A) Kamu kuralı · B) Teknik kısıt, ileride kaldırılacak | Bu cevap, kuralın kategori sınıfına mı yoksa ortak base'e mi gideceğini belirler |
| S6 | Kamuda kiracı kategorisine göre farklı fiyat var mı? | A) Var · B) Yok; tek gizli varsayılan kategori, fiyat ihale ya da sözleşme bedeli | Kategori bugün fiyat ekseni. B seçilirse tarife zinciri bozulmadan gizlenir |
| S7 | Kamuda hangi modüller olacak? | Online ödeme/mağaza/banka · rezervasyon · ön tahsis · grup sözleşme · kiracı portalı · sektör | İşaretle; `Capabilities`'in ilk hali bu olur |
| S8 | Kamuda sözleşme onayı, uzatma ya da fesih için ek adım veya belge (ihale, encümen kararı) var mı? | Var / yok | Varsa V10 |
| S9 | Kamuda tahsilat nasıl? | Mutabakat bekleyen durum kalıcı mı; gecikme faizi (amme alacağı) hesaplanacak mı; kısmi ödeme, nakit, dekontsuz bildirim kabul ediliyor mu | V19–V20 ve `IPaymentPolicy` buna göre |
| S10 | Ürün adı, logo ve terimler kuruma göre değişecek mi? | Ürün adı "UniMulkTakip" sabit mi; kamuda "tahsis", "ecrimisil" gibi terimler var mı; logo dosyaları | V27–V28 |
| S11 | Kamuda SSO/LDAP/e-Devlet girişi ya da farklı parola politikası gerekiyor mu? | Var / yok / ileride | V29 |
| S12 | Kapalı bir modülün adresine gidilirse ne olsun? | A) 404 (modül yok), süper admin de göremez · B) 403 | **A** |
| S13 | Ada, parsel, pafta, tapu aranacak mı, raporlanacak mı, zorunlu mu olacak? | Evet / hayır | Evetse attribute yerine tipli alan |
