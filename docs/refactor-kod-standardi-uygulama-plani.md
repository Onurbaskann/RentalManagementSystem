# KiraTakip kod standardı uygulama planı

**Durum:** Revizyon 2, Claude 2026-12-08 yeniden denetiminde **ONAY** verdi. Onur'un onayladığı Faz 1 uygulandı ve doğrulandı.  
**Dal:** `alan-hiyerarsisi`. Başlangıç referansı `ca165c2` ve çalışma kopyasındaki Onur değişiklikleri.  
**Hedef:** MVC yazma akışları, servis sözleşmeleri ve ortak kurallar için proje genelinde tutarlı ve test edilebilir standartlar.

## Kapsam ve sıra

İlk denetim `f023cba..ca165c2` arasındaki net değişiklikleri kapsadı. 59 yeni veya değişmiş ve 17 devralınmış DTO imzası bulundu. Proje geneli sayımı Faz 2'de alınacak. Excel aracının canlı DB'ye erişim bulgusu çalışma kopyasında doğrulanarak kapatıldı. Guard testleri 10/10 geçti. Mevcut çalışma kopyası değişiklikleri başlangıçta kaydedilecek ve korunacak.

| Faz | Çıktı | Tamamlanma ölçütü |
|---|---|---|
| 1 | MVC ve servis validasyonu | Bulgulu yazma yolları geçersiz veride yazmaz, geçerli akışlar çalışır. |
| 2 | Servislerde tek DTO | Tüm uygulama servisleri envanterde, kapsam içindeki ihlal sayısı sıfır, architecture testi devrede. |
| 3 | Karma tarife kaynağı | Liste ve detay doğru kaynak gösterir. Mevcut kalem gruplaması ve finansal sonuçlar korunur. |
| 4 | Belge izinleri, ortak sabitler ve UI | Yetki kararı belgelenir, doğrulanan token ve sabit tekrarları kapatılır. |
| 5 | Proje geneli kapanış | Tüm kontrol sonuçları ve alınan kararlar kayıtlı. Kalan her bulgunun kapsamı ve durumu görünür. |

Claude ilk denetimdeki dört şartın da karşılandığını doğruladı. Son denetimdeki iki öneri Faz 4'e eklendi. Onur Faz 1'i onayladı. Uygulama paketleri ayrı diff ve test kanıtıyla sunulacak. Faz 3'te kalıcı model değişikliği gerekirse karar, Faz 4'te ise izin alacak rol listesi Onur'a sunulacak.

## Faz 1 · MVC ve servis validasyonu

### 1A · Hatalı model binding sonrası yazmayı engelle

| Dosya ve akış | Uygulama | Kabul testi |
|---|---|---|
| [SpaceController](../src/KiraTakip.Web/Controllers/SpaceController.cs) — Create, Edit | DTO oluşturmadan önce `ModelState.IsValid` kontrolü. Hatalı girişte mevcut `BuildCreateAsync` veya `BuildEditAsync` ile doğru form ve seçenekler geri yüklenir. | Yazma servisi çağrılmaz. Hata, gönderilen değer ve form seçenekleri korunur. Geçerli form aynı hedefe redirect eder. |
| [SpaceController](../src/KiraTakip.Web/Controllers/SpaceController.cs) — EditRate | Kaydet ve sil dalları için yazmadan önce binding hataları kontrol edilir. İşlem adı yalnız mevcut Save/Delete seçeneklerinden biri olmalı. Silme formunda gönderilmeyen kaydet alanları zorunlu tutulmaz. Hata tarife sekmesinde görünür. | Geçersiz hesaplama yöntemi `Fixed` olarak kaydedilmez. Geçersiz silme girdisi silme veya kaydetmeye dönüşmez. İki geçerli işlem de çalışır. |
| [SpaceController](../src/KiraTakip.Web/Controllers/SpaceController.cs) — EditAddress, EditAttributes | Aynı yazma ön koşulu uygulanır. Adres ve özellik değerleri, mevcut sekme ve alan bazlı hata akışıyla birlikte geri yüklenir. | Örneğin geçersiz özellik tanımı ID'si koleksiyonda yazma çağrısına ulaşmaz. Geçerli form korunur. |
| [AdminSpaceTypeController](../src/KiraTakip.Web/Controllers/AdminSpaceTypeController.cs), [AdminSpaceAttributeController](../src/KiraTakip.Web/Controllers/AdminSpaceAttributeController.cs) — Create, Edit | Hatalı ModelState ile servis çağırmadan mevcut form hazırlama yoluna dön. Servisten gelen `BusinessValidationException` aynı alan anahtarına bağlanmaya devam eder. | Sıralama sırası veya enum bind edilemediğinde varsayılan değer yazılmaz. Create/Edit seçenekleri ve geçerli başarı akışı korunur. |

`ValidationActionFilter` mevcut davranışıyla ModelState'i doldurur. İlgili action, kendi formunu hazırlayıp geri döner. Formda `name` ve `Html.ValidationMessage` ile kullanılan alan anahtarları kontrol edilecek. Özellikle elle yazılmış Razor input'larında ModelState'deki ham değerin ekranda korunması doğrulanacak. Hatalı hedef kimliğinde güvenli yeniden gösterim veya mevcut 404 davranışı korunacak. GET ve POST izinleri ile antiforgery kontrolleri aynı kalacak.

### 1B · Girdi kurallarını Web ve serviste eşleştir

| Akış | Uygulama | Kabul testi |
|---|---|---|
| Ön tahsis oluşturma | [PreAllocationController](../src/KiraTakip.Web/Controllers/PreAllocationController.cs) içindeki saf alan kontrolleri proje `IValidator<CreatePreAllocationViewModel>` akışına alınır. Başlangıç ve bitiş için boş/default tarih ortak saf kuralla reddedilir. [PreAllocationService](../src/KiraTakip.Application/Services/Spaces/PreAllocationService.cs) aynı kuralı yazmadan önce alan hatasına çevirir. Alan/kiracı kapsamı, uygunluk ve tutma süresinin gelecekte olması mevcut servis ve policy yolunda kalır. | Formda null ve default tarih, doğrudan servis çağrısında iki tarih alanının ayrı ayrı default olması reddedilir. Hata doğru alanda, yeni ön tahsis satırı yok. Mevcut ters aralık ve eşit tarih davranışları korunur. |
| Grup sözleşmesi oluşturma ve düzenleme | [LeaseGroupViewModelValidators](../src/KiraTakip.Web/Validators/LeaseGroupViewModelValidators.cs) ve [LeaseGroupService](../src/KiraTakip.Application/Services/Leases/LeaseGroupService.cs) mevcut `LeaseInputRules.IsStartDateProvided` ve tarih aralığı kuralını kullanır. Başlangıç alanına boş tarih hatası verilir. Ortak `ValidateGroupAsync` metodunun yeniden yapılandırma çağrısı ayrıca incelenir. Kullanım ortaksa mevcut fesih ve ardıl başlangıç kuralları korunur. | Bitiş geçerliyken varsayılan başlangıç hem validator hem doğrudan Create/Update servis çağrısında reddedilir. Grup, üye, ön tahsis ve geçmiş yazımları değişmez. Geçerli oluşturma, düzenleme ve ilgili yeniden yapılandırma testleri geçer. |
| Alan ve alan türü kullanımı | [SpaceService](../src/KiraTakip.Application/Services/Spaces/SpaceService.cs) ve [SpaceTypeService](../src/KiraTakip.Application/Services/Spaces/SpaceTypeService.cs), `Usage` ve `DefaultUsage` için mevcut `FieldRules.IsDefinedEnum` doğrulamasını yazmadan önce uygular. Hata doğru alan adıyla döner. Aktiflik, bayrak uyumu, alan kapsamı ve eşzamanlılık kontrolleri mevcut yerlerinde kalır. | Dört servis yolunda (alan Create/Update, tür Create/Update) tanımsız enum reddedilir. Bayraklar kapalıyken de ret doğrulanır. Alan/tür ve geçmiş kayıtları değişmez. Geçerli enum değerleri mevcut iş kurallarına göre kabul edilir. |

Ön tahsis ve grup sözleşmesi farklı tarih aralığı kurallarına sahip. Ortaklaştırma yalnız tarihin verilmiş olması gibi aynı anlama gelen girdi kurallarını kapsar. Servis sınırlarında mevcut hata kodları korunur. Yeni zorunluluk için proje deseninde alan adı ve hata kodu eklenir. Geçmiş veriye müdahale veya şema değişikliği Faz 1 kapsamında yoktur. Mevcut bir tarih veya enum hatasının eski satırın düzenlenmesini etkilediği görülürse bulgu Onur'a sunulur.

### Faz 1 doğrulaması

- `SpaceControllerTabRedirectTests`, `AdminSpaceFormFieldTests`, `SpaceServiceTests`, `SpaceCatalogServiceTests`, `PreAllocationServiceTests`, `PreAllocationPolicyTests`, `LeaseGroupServiceTests` ve `LeaseGroupLifecycleTests` sınıfları başlangıç noktası. Mevcut yardımcılar kullanılır ve yalnız eksik regresyon senaryoları eklenir.
- Doğrudan controller testlerinde hatalı ModelState elle oluşturulur. İlgili fake üzerinde yazma çağrılarının yapılmadığı doğrulanır. `EditAttributes` testi için mevcut `ISpaceAttributeService` fake'ine çağrı kaydı eklenir.
- Tarife hesaplama yöntemi için [PipelineWebApplicationFactory](../tests/KiraTakip.Tests/Integration/Pipeline/ProductionErrorPipelineTests.cs#L122) test auth ve HTTP düzeni örnek alınır. Gerçek MVC binding ve antiforgery çalışır. İstek önce GET ile alınan token'ı ve cookie'yi kullanır. Sahte `ISpaceRateService` yazma çağrılarını kaydeder. Geçersiz seçimde `Fixed` ile kaydetme çağrısı yapılmadığı, geçerli seçimde ise fake'e doğru değerin ulaştığı doğrulanır.
- Binding testi `DBTeknoPark_Test`'e yazmaz. Uygulama başlangıcında [SeedAsync](../src/KiraTakip.Web/Hosting/SeedingExtensions.cs#L39) kimlik seed'ini de çalıştırdığı için yalnız tarife servisini fake etmek yeterli değildir. Başlangıç ve okuma bağımlılıkları da testte izole edilir. Tam Web host ile bu ayrım sağlanamazsa aynı MVC seçenekleri, gerçek action/filter, test auth ve antiforgery ile izole `TestServer` kullanılır. Bu test için canlı veya paylaşılan DB açılmaz.
- Önce hedefli unit ve integration testleri, ikisi geçerse ilgili mimari testler ve tam test paketi çalıştırılır. Başlangıç durumu kaydedilir. Önceden düşen testler aynı kurulumda yeniden doğrulanıp yeni regresyonlardan ayrılır.
- Integration testlerinde yalnız `DBTeknoPark_Test`, mevcut izole fixture ve rollback/temizlik desenleri kullanılır. Bu DB gerçek verinin kopyası olduğu için toplu seed temizliği yapılmaz. Canlı DB, eski DB ve bağlantı ayarları bu çalışma dışında.

**Faz 1 sonucu (2026-12-08):** Başlangıç koşusu 242/242, hedefli paket 363/363, son derlemede DB'siz kontroller 136/136. Tam paket 2914/2921 geçti. Windows Event Log erişiminden dolayı düşen altı test sandbox dışındaki koşuda geçti (`ProductionErrorPipelineTests` 7/7). Kalan `ServerSidePaginationRepositoryTests.RepositoryPages_ShouldExecuteCountSearchSkipAndTakeOnSqlServer` testi başlangıç kaynaklarıyla yeniden derlenip aynı DB'de çalıştırıldı. İki koşu da satır 200'de `LeaseAreas.FirstAsync()` için boş dizi hatası verdi. Bu test, mevcut DB verisine bağlı bir ayrı iş olarak kaldı.

**Claude Faz 1 uygulama denetimi (2026-12-08):** ONAY. Bağımsız hedefli koşu 99/99. İki takip notu var. Gerçek binding testinin kopyaladığı MVC seçenekleri uygun bir pakette Web ile ortaklaştırılabilir. Hatalı değerin ve tarife sekmesinin tarayıcıda yeniden gösterimi kullanıcı kabulünde kontrol edilecek.

## Faz 2 · Uygulama servislerinde tek DTO

Onur, Claude'un şartlı plan denetimindeki üç maddenin işlenmesinden sonra [Alan / Ön Tahsis pilotunu](refactor-kod-standardi-faz2-pilot.md) onayladı. Pilot, 110 mevcut sapmanın 33'ünü giderdi. Claude uygulama denetimi 2026-12-08'de onay verdi. Test kanıtı ve takip notları pilot dosyasındadır.

[Sözleşme ve Tarife paketinde](refactor-kod-standardi-faz2-sozlesme-tarife.md) Onur'un onayıyla 30 imza tek DTO'ya taşındı. Claude uygulama denetimi 2026-12-09 tarihinde onay verdi ve bağımsız hedefli koşu 111/111 geçti. Paket `f81363c` ile commit edildi.

[Ödeme ve Mağaza paketi](refactor-kod-standardi-faz2-odeme.md) Onur'un talimatıyla uygulandı. Dokuz imza tek DTO'ya geçti ve geçici liste 38 kayda düştü. Hedefli test koşuları 67/67, 50/50 ve 170/170. Claude uygulama denetimi 2026-12-14 ONAY verdi, bağımsız koşu 355/355. Paket `64d9bf9` ile commit edildi.

[Tahakkuk ve Katalog paketi](refactor-kod-standardi-faz2-tahakkuk-katalog.md) Onur’un onayıyla uygulandı. Dokuz servis imzası tek DTO’ya geçti ve geçici liste 29 kayda düştü. Hedefli koşular 71/71, 130/130 ve 173/173. Claude uygulama denetimi 2026-12-14 ONAY, bağımsız koşu 345/345. Paket `1dcd198` ile commit edildi.

[Raporlama ve Ana Sayfa paketi](refactor-kod-standardi-faz2-raporlama-ana-sayfa.md) Claude plan denetimindeki iki öneriyle uygulandı. Sekiz imza tek DTO alıyor ve geçici liste 21 kayda düştü. Hedefli koşular 70/70, 17/17 ve 92/92. Claude uygulama denetimi 2026-12-14 ONAY, bağımsız tam koşu 2993/2993. Paket `d5160d6` ile commit edildi.

[Davet ve Parola planı](refactor-kod-standardi-faz2-davet-parola.md) altı imzayı kapsıyor. Geçici liste hedefi 15 kayıt. Claude plan denetimi ve Onur’un uygulama onayı bekleniyor.

1. Tüm `KiraTakip.Application` servis sözleşmelerini ve çağıranları güncel ağaçtan envantere al. Tarife ve mağaza çözümleyen `IRateResolverService`, `ISpaceRateResolver`, `IBatchRateResolver` ve `IPaymentStoreResolver` iş girdisi aldığı için kapsama girer. Repository, domain policy, iç `*BusinessRules`, `IPermissionScopeReader`, scope/permission cache, `IBusinessClock` ve teknik bootstrap sözleşmeleri uygulama servis sözleşmesi kapsamı dışındadır. Envanterde yeni bir sınır durumu varsa dönüşüm öncesi sınıflandır ve gerekçesini kaydet. Başlangıç ve kapanış sayılarını aynı ölçütle karşılaştır.
2. Kuralı `CLAUDE.md` dosyasının “Mimari Sabitler” bölümünde kaydet. İş girdisi alan servis metodu tek bir Input/Query/Command DTO alır. Kimlikler ve diğer iş girdileri DTO'nun içindedir. **Onaylı iki istisna** (a) girdi gerektirmeyen servis metodu parametresiz kalabilir, (b) `CancellationToken` ayrı parametre olabilir. Row-level kapsam maddesinde `ISpaceScopeService` DTO'sunun hedef atamaları taşıdığını açıkla. İşlemi yapan kullanıcının kapsamı `IPermissionScopeReader` üzerinden alınır ve DTO ile aktarılmaz. Web katmanındaki `ICurrentUserPermissionService` kapsam dışındadır.
3. Önce Alan/Ön Tahsis gibi bir modülde pilot uygula. Sonra Sözleşme/Tarife ve kalan modüller. Her pakette interface, implementasyon, controller, background/CLI çağıranları, test fake'leri ve test çağrıları birlikte taşınır. `DispatchProxy` gibi runtime dispatch kullanan fake'ler ayrıca taranır ve DTO argümanlarını okudukları testle doğrulanır. Aynı sözleşmeyi karşılayan mevcut DTO yeniden kullanılır. Birbiriyle ilgisiz işlemler genel bir DTO'ya doldurulmaz.
4. DTO dönüşümü imza değişikliğidir. Interface, implementasyon ve bütün çağıranlar, Excel aktarım aracı dahil, aynı pakette taşınır. Eski imza o pakette kaldırılır ve geçiş overload'u bırakılmaz. Girdi varsayılanları, null semantiği, yetki, lock sırası, hata kodu, `BusinessValidationException.Field` anahtarının yazımı ve harf büyüklüğü, dönüş tipi ve HTTP sözleşmesi korunur. Harici .NET tüketicisi saptanırsa geçiş kararı önce Onur'a sunulur.
5. Her paket öncesi ve sonrası `[Transactional]` işaretli işlem envanteri çıkarılır. Eski imza yeni DTO imzasıyla eşleştirildiğinde işaret ekleme veya kaybı sıfır olmalı. Transaction girişleri proxy üzerinden çalışmaya devam eder. [AuditArchitectureTests](../tests/KiraTakip.Tests/Architecture/Auditing/AuditArchitectureTests.cs#L37) gibi reflection ile metot arayan testler parametre tipini de doğrular. `TransactionalProxyResolutionTests` ve ilgili rollback testleri paket geçiş ölçütüdür.
6. Architecture testi onaylı servis sözleşmelerinde sıfır veya bir iş girdisi parametresi, DTO tipi ve izin verilen `CancellationToken` biçimini kontrol eder. Tip kontrolü yalnız isim sonekine dayanmaz. Pilot sonunda kalan 77 ihlal geçici listede arayüz, metot ve sıralı parametre tipleriyle sabitlenir. Test güncel ihlal kümesiyle listeyi iki yönde karşılaştırır. Sonraki paketler yalnız çözülen ihlalleri listeden çıkarır. Dönüşüm kapanınca geçici liste kaldırılır.

Örnek hedefler `GetTreeAsync(GetSpaceTreeInput input)`, `UpdateAsync(UpdateSpaceTypeInput input)` ve `DeleteAsync(DeleteSpaceRateInput input)`. DTO'ların kesin isimleri ve alanları modül paketi hazırlanırken mevcut tiplerle karşılaştırılır.

## Faz 3 · Karma tarife kaynağı

[ChargeCompositionPolicy](../src/KiraTakip.Domain/Charges/ChargeCompositionPolicy.cs) kaynakları aynı borç tipi ve KDV ile tek kalemde topluyor. [ChargeGenerationService](../src/KiraTakip.Application/Services/Charges/ChargeGenerationService.cs) karma durumda ilk detayın kaynağını seçiyor. Öneri, liste ve detayda “Karma” göstermek ve her alanın kaynağını dondurulmuş `LeaseRate` ilişkisiyle detayda sunmak.

- Önce `SourceType` tüketicilerini listele. Filtre, rapor, yeniden üretim, e-posta ve JSON kullanımının gösterimden etkilenip etkilenmediğini ayır. İlk tercih, DTO/repository projection ile gösterim bilgisini üretip saklanan enum ve mevcut gruplama semantiğini korumak. Kalıcı enum veya migration gerekirse ayrı karar istenecek.
- K39/K40 gruplaması, tutar/KDV toplamı ve ödeme eşleştirmesi korunur. Tek kaynak, karma kaynak, bağlantısı olmayan eski/manuel kalem ve yeniden üretim senaryoları doğrulanır. Eski karma satırlarda dondurulmuş kaynak okunabiliyorsa ekran doğru etiketi üretir. Liste projection'ı ek sorgu veya kapsam sızıntısı oluşturmamalı.

## Faz 4 · Belge izni ve ortak kaynaklar

- Belge yükleme ve silme iki ayrı endpoint izni alır. İzinler mevcut sahip türü ve row-level scope kontrollerine ek olarak uygulanır. UI ve backend ayrı doğrulanır. Mevcut `CLAUDE.md` kuralı uygulanır. İstisna değerlendirmesi ancak Onur kuralı açıkça değiştirirse gündeme gelir.
- İzinler yayımlanmadan önce yeni izinleri alacak mevcut rol listesi Onur tarafından onaylanır. Otomatik backfill yapılmaz. Release adımına yalnız onaylı rol ve izinleri kapsayan, yeniden çalıştırılabilir rol–izin SQL script'i ile kontrol sorgusu ve uygulama sırası eklenir. Onur script'i canlıda çalıştırır. Doğrulanan izin ataması deploy ön koşuludur. Geliştirme araçları canlıya bağlanmaz.
- Süper admin bilinen izinleri `AdminBypassHandler` üzerinden karşılar. Script onaylı normal rollerle sınırlı tutulur. Eski sürüm rol izinlerini seçilen listeyle değiştirebildiği için script deploy'dan hemen önce çalıştırılır ve arada rol düzenlemesi yapılmaz. Kontrol sorgusu deploy'dan sonra tekrar çalıştırılır.
- Faz 4 kabul testinde, yeni yazma izinleri verilmeyen oturum açmış kiracı kullanıcısı için geçerli antiforgery ile `POST Document/Upload` ve `POST Document/Delete` çağrıları 403 döndürür. Yazma servisinin çağrılmadığı doğrulanır.
- Excel alan/kiracı çıktı sınırları için mevcut domain sabitleri kullanılır. Excel dosya formatına özgü normalizasyon araçta kalır. Canlı DB guard'ı korunur. Import mapping ve sınır testleriyle doğrulanır.
- Dashboard grafik renkleri `tokens.css` ve mevcut renk çözümleyiciden gelir. Enflasyon alanları `LeaseInputRules.InflationRateMin` kullanır. `View("Delete", …)` uygun `nameof` ile değiştirilir. Scope, zaman, repository ayrımı ve UI token kuralları proje genelinde mevcut mimari testler ve hedefli kontrolle gözden geçirilir. Kırılgan proje geneli literal yasağı eklenmez.

## Faz 5 · Kapanış

- Proje genelindeki servis, write endpoint ve ortak kural envanterlerini yeniden al. Her bulgu için kaynak, düzeltme paketi ve test kanıtı kaydet. Eski verinin ayrı taşıma betiğiyle işlenmesi gibi kapsam dışı kararları mevcut planlarına bağla.
- İlgili mimari testler, tüm test paketi ve değişen ekranların kullanıcı senaryoları doğrulanır. Çözülemeyen veya bağımsız proje kararına bağlı maddeler ayrı kayıtla Onur'a sunulur. Sadece onaylı paketler uygulanır.

## Claude yeniden denetimi için istek

Bu revizyonu `CLAUDE.md`, `PROGRESS.md`, ilk denetimdeki dört şart ve ilgili kodla salt okunur karşılaştır. Özellikle şu maddeleri doğrula.

1. Faz 1'in action ve servis listesi doğru mu? `EditRate` silme dalı, form değerlerinin yeniden gösterimi ve grup yeniden yapılandırma yolu plan tarafından korunuyor mu?
2. No-write testleri ilgili servis çağrısını veya DB yazımını gözlüyor mu? Binding testi gerçek antiforgery ve MVC doğrulamasını çalıştırırken startup dahil DB'den izole mi?
3. Resolver kapsamı ve iki DTO istisnası açık mı? Aynı pakette eski imzanın kaldırılması ve önce/sonra transaction envanteri proxy davranışını koruyor mu?
4. Belge endpoint izinleri ve canlı rol ataması için yayın sırası mevcut kuralı ve erişimi koruyor mu? Karma kaynak gösterimi mevcut tahakkuk gruplamasını ve eski satırları destekliyor mu?
5. Bulgu veya öneri varsa dosya ve satır, etkisi ve plan düzeltmesini yaz. Genel sonuç olarak `ONAY`, `ŞARTLI ONAY` veya `RED` ver.
