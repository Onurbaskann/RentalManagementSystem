# 01 — Değerlendirme: kurum yapısının iskeleti ve faz bölünmesi

> 2026-12-24. Kaynak: 10 araştırma raporu (`11`–`20`). Onur'un onayına sunulur; onaydan sonra her faz için ikinci araştırma ve `Fx-plan.md` yazılır.
> İlkeler: `00-ilkeler-ve-surec.md`. Kararlar: `docs/analiz-kurum-yapisi/00-sentez.md` §8 (S1–S6, S12).

## 1. Raporların ortak sonucu

1. **Bugün kanıtlı davranış farkı yalnız faturalama takviminde var.** Bunlar başlangıç gününe bağlı aylık dönem (S3) ve izinli dönem listesi (S4). Sözleşme yaşam döngüsünde (onay, uzatma, fesih, TÜFE, teminat, sözleşme no) ve tahsilatta kuruma göre değişen bir kural kanıtı yok (R2, R4).
2. **Öteki farklar değer veya modül farkı, algoritma farkı değil.**
   - Kamu'da kategori ve sektör yok (S6).
   - Online ödeme modülü var mı (S12).
   - İkisi de profil bayrağıyla çözülür; kural sınıfı gerekmez (R3, R4, R5, R7).
3. **Over-engineering riski gerçek.** Base → Özel/Kamu → kurum zinciri her arayüz için 5 sınıf demek. Kanıtsız arayüz açılırsa çoğu sınıf boş kalır (R7). Bu yüzden zincir **yalnız gerçek farkı olan arayüzde** kurulur. Bugün bu tek bir arayüz: `IBillingRules`.
4. **Hesap kodu yerinde kalır.**
   - Domain'deki statik policy'ler (`BillingSchedule`, kıst, vade, dondurma) değeri parametreyle alıyor ve doğru tasarlanmış.
   - Kurum sınıfı yalnız kararı verir (bayrak, liste). Hesabı kopyalamaz (R1, R7).
5. **Bugünkü tekrar:** `BillingSchedule.From(..., Current.AnchoredMonthlyPeriods)` 7 serviste ve DESİS aracında ayrı ayrı yazılmış. Kural sınıfı bunu tek çağrıya indirir (R1).

## 2. Önerilen iskelet (en sade hali)

Hepsi `src/KiraTakip.Application/Institutions/` altında. Application MVC'den bağımsız olduğu için ileride API ve React de aynı tipleri kullanır (R7).

| Tip | Ne | Ömür |
|---|---|---|
| `InstitutionCodes` | Kurum kodu sabitleri (`EgeTeknopark`, `EgeUniversitesi`). Magic string yok | — |
| `InstitutionCategory` | enum: Özel, Kamu | — |
| `InstitutionFeature` | enum: kuruma göre açılıp kapanan modüller. **Yalnız kararı verilmiş olanlar** girer: `OnlinePayment`, `TenantCategory`, `Sector`. Rezervasyon, grup vb. S7+ kararlarıyla eklenir | — |
| `InstitutionProfile` | `Code`, `Category`, `HasFeature(f)`. Açılışta bir kez kurulur | Singleton |
| `IBillingRules` | `AllowedPeriods` (S4), `ScheduleFor(BillingPeriod)` (S3) | Scoped |
| `BillingRulesBase` → `Ozel…`/`Kamu…BillingRules` → `EgeTeknopark…`/`EgeUniversitesi…BillingRules` | Zincir. Kurum sınıfları bugün boş (`sealed`, yalnız miras) | Scoped |
| `AddInstitutionModule(IConfiguration)` | Kodu okur, açık `switch` ile profili ve kural sınıfını **tip kaydıyla** bağlar. Kod boş ya da bilinmiyorsa açılış durur | — |

**Neden bu kadar:**
- `IBillingRules` iki üyeli. Kıst, vade, uzatma, fesih ve TÜFE için ayrı üye yok, hepsi `ScheduleFor`'un döndürdüğü takvimden çıkıyor (R1).
- `ScheduleFor` izinli olmayan dönemde hata vermez. Eski kayıtlar tahakkukta çalışmaya devam eder; izin kontrolü yalnız girişte yapılır.
- `IPaymentPolicy`, `ITenantFieldPolicy`, sözleşme kural arayüzü **açılmaz**. Kanıt yok; ilk gerçek farkta, yalnız o kural için açılır (R2, R3, R4).
- Profil, zincir yerine **veri** olarak kurulur: kategori varsayılanları + kurumun farkları. Değer farkı = profil, algoritma farkı = sınıf.

**Kayıt kuralları (R6):**
- Kural sınıfları `IBusinessRules`'tan türemez. Türerse `AddBusinessRulesModule`'daki `types.Single` iki kurum sınıfını görüp açılışta patlar.
- Ortak "varsayılan" kayıt yok. AddInstitution unutulursa uygulama varsayılan kuralla sessizce çalışmasın, açılmasın.
- Kayıt tip kaydıyla yapılır, factory kullanılmaz. Kayıt `AddTransactionalProxies`'ten önce gelir. Kural sınıfları düz sınıftır, transaction proxy'si gerekmez.
- Çağrıldığı yerler: Web `Program.cs`, araç `ImportServices`, ve DI kuran testler (LifecycleHost, TransactionalProxyResolution, ImportServices testleri, Pipeline testi).

**DB damgası:** Kurulumun DB'sine kurum kodu yazılır ve açılışta config ile karşılaştırılır. Kontrol IdentitySeed'den önce yapılır; web ve araç ikisi de aynı küçük sınıfı çağırır. Seçenekler §5'te (K1, K2).

## 3. Ayrık konular ve yerleri

| Konu | Karar / öneri | Rapor |
|---|---|---|
| S3 başlangıç gününe bağlı dönem | `IBillingRules.ScheduleFor`. Sistem ayarı, kilit kodu ve ayar ekranındaki kilit kaldırılır. DB'deki eski ayar satırı silinmez, okunmaz. DESİS aracındaki "ayarı aç" kodu kalkar | R1, R10 |
| S4 dönem seçenekleri | `AllowedPeriods`: sunucuda `EnsureBillingTerms`'te, formda aynı listeden. Mevcut kaydın değeri listede yoksa ekranda gösterilir, yeni girişte reddedilir | R1, R8 |
| S6 kategori/sektör | Profil bayrağı. Servis Kamu'da girdiyi yok sayar: kategori = `KIRACI`, sektör = boş. Validator koşullu olur, view'lar gizler. `KIRACI` kategorisi açılışta idempotent olarak oluşturulur. DESİS aracı sektör oluşturmaz. Tarife zinciri altta değişmez | R3 |
| S12 modül kapatma | Yapılacaklar: `[RequireFeature]` + `UseAuthorization`'dan önce çalışan küçük middleware (süper admin dahil herkese 404); `CurrentUserPermissionService` ve `AdminBypassHandler` kapalı modülün iznini reddeder (menü kendiliğinden gizlenir); rol ağacında gizlenir. Policy kayıtları ve DB'deki izinler **silinmez**. Rol kaydedilirken kapalı modülün mevcut izinleri korunur | R5 |
| Online ödeme | Etkin değer = profil yeteneği **ve** ayar. Mevcut okuyucular değişmez. Yetenek yoksa ayar ekranında satır gizlenir. Dönüş adresi (`OnlinePaymentReturn`) açık kalır | R4, R10 |
| Ön yüz | `_ViewImports`'a profil için tek `@inject` (mevcut `OperationalPolicy` emsali). View'da kurum adıyla `if` yok, bayrakla var | R8 |
| Seed | Kurum başlangıç verisi (Kamu: `KIRACI`) her ortamda idempotent çalışır. Demo seed yalnız Özel profilde çalışır; bu, boş DESİS DB'sinde Development açılışındaki bugünkü hatayı da çözer | R10 |
| DESİS aracı | Kurum kilidi: yalnız EgeUniversitesi. Teknopark Excel aktarımı: yalnız EgeTeknopark | R10 |
| Sözleşme kopyaları | Tekil/grup uzatma, fesih, no üretimi, "kira satırı mı" kopyaları. Kurum işi değil; ayrı bir temizlik fazı olarak sona bırakılır | R2 |

## 4. Faz önerisi

Her faz küçük, kendi testleriyle biter ve ayrı commit'tir. Her fazdan önce ikinci araştırma yapılır ve `Fx-plan.md` yazılır.

| Faz | İçerik | Davranış değişir mi |
|---|---|---|
| **F0** | Karakterizasyon testleri (R9 §f: Özel ve Kamu senaryoları) ve `ChargeGenerationService` test fabrikası. Üretim kodu değişmez | Hayır |
| **F1** | İskelet: `Institutions` klasörü, kodlar, profil, `AddInstitutionModule` (fail-closed), Web/araç/test bağlantıları, DB damgası, mimari testler | Hayır (yalnız açılış kontrolü) |
| **F2** | `IBillingRules` zinciri. 7 servis ve DESİS aracı ayardan kurala geçer. Ayar, kilit ve araçtaki açma kodu kaldırılır | Hayır. F0 testleri aynı kalmalı |
| **F3** | S4: izinli dönemler sunucuda ve formda | Evet (Özel'de yeni 3 aylık/yıllık girilemez) |
| **F4** | S12 mekaniği ve ilk modül: online ödeme | Evet (Kamu'da kapalı) |
| **F5** | S6: kategori ve sektör | Evet (Kamu ekranları) |
| **F6** | Kurum seed'i ve DESİS/Excel aracı kurum kilitleri | Kısmen |
| **F7** (isteğe bağlı) | Sözleşme kopyalarının birleştirilmesi | Hayır |

S7+ kararları (rezervasyon, grup, portal, onay adımları vb.) iskelet bittikten sonra Onur'dan gelir. Her biri ya profile yeni bir `InstitutionFeature` olarak ya da kanıtlı bir fark varsa yeni küçük bir kural arayüzü olarak eklenir.

## 5. Onur'un kararı gereken konular

| # | Konu | Seçenekler | Öneri |
|---|---|---|---|
| K1 | Kurum kodu nerede verilir | A: appsettings'e Onur ekler · B: yalnız ortam değişkeni | A |
| K2 | DB damgası yoksa ne olur | A: ilk açılış yazar · B: açılış durur, Onur SQL ile yazar | **B** (R6: yanlış ortam değişkeni canlıyı yanlış damgalayabilir) |
| K3 | Damga nerede tutulur | A: `SistemAyarlari`'na bir satır · B: tek satırlık yeni tablo | B (ayar testlerini ve ekranını etkilemez; küçük bir migration) |
| K4 | Kod içindeki sınıf adları | A: `OzelBillingRules` / `KamuBillingRules` · B: `PrivateBillingRules` / `PublicBillingRules` | A (konuşulan dille aynı; kod geri kalanı İngilizce olsa da bu iki kelime alan terimi) |
| K5 | Kamu'da online ödeme | A: modül hiç yok (404) · B: modül var, ayar kapalı | Onur bilir |
| K6 | Kamu'da genel tarife ve alan tarifesi ekranları | A: kategorisiz tek satırla kalır · B: tümüyle gizlenir | A |
| K7 | Özel'de var olan 3 aylık/yıllık sözleşme | Mevcut kayıt korunur, yalnız yeni girişte reddedilir | Bu öneriyle ilerlenir (test DB'sinde yok; canlıda Onur kontrol eder) |

**Onur'un cevapları (2026-12-24):**
- K1 A: kurum kodu appsettings'te.
- K4 B: sınıf adları `Private…`/`Public…`.
- K5 B: Kamu'da online ödeme modülü var, ayarla kapalı. Bu yüzden F4'te ilk kapatılacak modül online ödeme olmaz. 404 mekaniği yine kurulur, ama ilk gerçek kullanımı S7+ kararlarını bekler.
- K6 A.
- K7: Özel'de 3 aylık veya yıllık sözleşme bulunmamalı. Test DB `DBTeknoPark_Test` kontrol edildi: 14 sözleşmenin hepsi aylık, silinecek kayıt yok.
- K2/K3: **DB damgası kalır.** Damga, veritabanının içindeki tek satırlık bir kayıttır; DB adından bağımsızdır. Kurum ve bağlantı appsettings ve launch profilinden gelir; damga yalnız ikisinin uyuştuğunu denetler. Ayrıntılar (Onur onayı):
  - K2 B: damga yoksa uygulama açılmaz. Her veritabanı için tek satırlık SQL'i Claude verir. Test veritabanlarına Claude yazar, canlıyı Onur çalıştırır.
  - K3 B: damga, içinde yalnız kurum kodu olan tek satırlık yeni bir tabloda durur.
- Launch profilleri (A): `launchSettings.json` git'ten çıkarılır. Profillerin yapısını Claude kurar; sunucu, kullanıcı ve şifreyi Onur girer. Yalnız test profilleri kurulur, canlı profil kurulmaz. Not: bu worktree'de dosya zaten `skip-worktree` işaretli; main'de izleniyor.
- Geçiş dönemi: `DBTeknoPark` ve `DBTeknoPark_Test` çalışmaya devam eder. Onur dalı main'e birleştirip kontrol ettikten sonra bu ikisini silmeyi düşünüyor. O zamana kadar koruma eski adları da kabul eder. Tüm kurumların DB adı aynı: `DBMulkYonetim`, testte `DBMulkYonetim_Test`. Kurumları sunucu ayırır. Varsayılan kurum `EgeTeknopark`. Geliştirme için her kurumun launch profili olacak (EgeTekno, EgeTeknoTest, EgeKamu, EgeKamuTest …).
- Sonuç: DB koruması (`BranchDatabaseGuard`, test fixture kilidi) ad üzerinden canlıyı ve testi ayıramaz, yalnız `_Test` son ekine bakabilir. F1'de ele alınacak.

Bilinçli olarak **ertelenen** sorular (S7+ ile gelecek):
- Kamu'da grup sözleşme, kiracı portalı ve rezervasyon olacak mı?
- Ek onay adımı veya belge (encümen, ihale) gerekiyor mu?
- Teminat zorunlu mu?
- TÜFE serisi farklı mı?
- Sözleşme no biçimi farklı mı?
- Marka ve ürün adı kuruma göre değişecek mi?
- Banka mutabakatı kamuda POS olmadan isteniyor mu?
