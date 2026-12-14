# Faz 2 Raporlama ve Ana Sayfa DTO dönüşüm planı

Uygulama tabanı `1dcd198` (`alan-hiyerarsisi`). Tahakkuk ve Katalog paketi Claude uygulama denetiminden **ONAY** aldı. Bu pakette geçici listedeki 29 imzanın 8'i tek DTO'ya taşındı. Claude planı, Onur uygulamayı onayladı. Claude uygulama denetimi bekleniyor.

| Adım | Kapsam | Dönüşen imza | Kalan geçici kayıt |
|---|---|---:|---:|
| A | Sözleşme tutarları | 4 | 25 |
| B | Sözleşme durum ve süre bilgileri | 3 | 22 |
| C | Ana sayfa | 1 | 21 |

## DTO eşlemeleri

| Mevcut Application imzası | Önerilen DTO |
|---|---|
| `IStatisticsService.GetMonthlyAmountAsync(Lease lease)` | `GetLeaseMonthlyAmountInput(LeaseAmountContextDto Lease)` |
| `IStatisticsService.GetMonthlyAmountAsync(Lease lease, DateTime month)` | `GetLeaseMonthlyAmountAtMonthInput(LeaseAmountContextDto Lease, DateTime Month)` |
| `IStatisticsService.GetMonthlyAmountsAsync(IReadOnlyCollection<Lease> leases)` | `GetLeaseMonthlyAmountsInput(IReadOnlyCollection<LeaseAmountContextDto> Leases)` |
| `IStatisticsService.GetAnnualAmountAsync(Lease lease)` | `GetLeaseAnnualAmountInput(LeaseAmountContextDto Lease)` |
| `IStatisticsService.IsActive(Lease lease)` | `GetLeaseActiveStateInput(LeaseStatus Status, DateTime StartDate, DateTime EndDate)` |
| `IStatisticsService.GetRemainingDays(Lease lease)` | `GetLeaseRemainingDaysInput(DateTime EndDate)` |
| `IStatisticsService.GetDurationPercentage(Lease lease)` | `GetLeaseDurationPercentageInput(DateTime StartDate, DateTime EndDate)` |
| `IHomeDashboardService.GetDashboardAsync(bool includePayment)` | `GetHomeDashboardInput(bool IncludePayment)` |

Yeni tipler `sealed record` olarak tanımlanır. Sözleşme tipleri `KiraTakip.Models.Dtos.Lease`, ana sayfa girdisi `KiraTakip.Models.Dtos.Home` altında yer alır. Mevcut `GetLeaseSummaryInput` kiracı detayındaki kendi hesaplama yolunu sürdürür.

## A · Sözleşme tutarları

- Ortak `LeaseAmountContextDto(int LeaseId, int TenantId, bool IsRentFree, DateTime StartDate, bool IsInLeaseGroup, LeaseAmountPrimaryAreaDto? PrimaryArea)` ile `LeaseAmountPrimaryAreaDto(int LeaseAreaId, int SpaceId, decimal SpaceArea, decimal RentedArea)` kullanılır. Bir Application eşlemesi veriyi çağıranın zaten yüklediği sözleşmeden çıkarır. Birincil alan mevcut `Areas.OrderBy(area => area.Id).FirstOrDefault()` seçimiyle belirlenir. Alan yoksa `PrimaryArea` null, `Space` yüklenmediyse `SpaceArea` sıfırdır. Bu seçimler repository'nin alan bilgisi dönmediği durumda kullanılan fiyatlandırma yolunu korur. [Mevcut fiyatlandırma](../src/KiraTakip.Application/Services/Reporting/StatisticsService.cs#L28)
- Bugünkü aylık tutar `clock.Today` ve `clampToLeaseStart: true` kullanır. Verilen aya göre tutar `Month` ve `clampToLeaseStart: false` kullanır. Dondurulmuş tarife için ay başı normalizasyonu mevcut yardımcıda kalır. Yıllık tutar bugünkü aylığın 12 katıdır. Dondurulmuş tarife önceliğini, bedelsiz sözleşme filtresini, repository alan verisi ve fallback sırasını, metrekare/grup hesaplarını koru.
- Toplu çağrıda boş koleksiyon boş sözlük döndürür. Dondurulmuş tutarlar toplu okunur. Kalan sözleşmelerde mevcut `ResolveManyAsync` ve toplu alan sorgusu sürer. Sonuç anahtarı `LeaseId` kalır. Çağıranların DTO oluşturması ek veri erişimi gerektirmez. [Toplu hesaplama](../src/KiraTakip.Application/Services/Reporting/StatisticsService.cs#L117)
- `LeaseController.Details` aylık ve yıllık tutarları doğrudan `LeaseDetailDto` alanlarından eşler. `BuildLeaseForStatistics` tarafından üretilen fallback değerleri `LeaseAreaId = 0`, `RentedArea = details.RentedArea ?? details.SpaceArea` ve `IsInLeaseGroup = false` olarak korunur. Repository'den dönen gerçek alan bilgileri yine önceliklidir. `LeaseService` liste dönüşümü toplu tutarları, `LeaseService` ve `LeaseGroupService` uzatma akışları belirli aya ait tutarları yeni girdilerle çağırır. Uzatmada eski tutar tarife yazımından önce, yeni tutar mevcut `SaveChangesAsync` sonrasında ve aynı efektif ay ile okunur. Lock, kapsam, transaction ve activity log sırası korunur.
- Kabul testleri `FrozenMonthlyAmountTests`, `LeaseAreaChargeGenerationTests`, `LeaseExtensionTests`, `LeaseGroupLifecycleTests` ve `LockOrderArchitectureTests`. Birincil alan eşlemesinin alan sırası, boş alan ve yüklenmemiş `Space` davranışı için hedefli regresyon ekle. Mevcut testlerde tekli, ay bazlı ve toplu tutar eşitliğini koru.

## B · Sözleşme durum ve süre bilgileri

- `LeaseController.Details` durum ve tarih alanlarını doğrudan `LeaseDetailDto` üzerinden üç DTO ile iletir. Bu adımda son tüketicisi taşınan `BuildLeaseForStatistics` kaldırılır. `StatisticsService` her çağrıda mevcut `LeaseSchedulePolicy` metoduna ve `clock.Now` kaynağına başvurur. Detay ekranındaki çağrı sırası, `SpaceStatus` hesabı ve MVC sözleşmesi korunur. [Detay action](../src/KiraTakip.Web/Controllers/LeaseController.cs#L64)
- `LeaseSchedulePolicyTests` ve `BusinessTimeArchitectureTests` çalıştırılır. DTO alanlarıyla servis seviyesinde sabit saat kullanarak aktiflik sınırını, kalan gün ve geçen süre yüzdesini doğrula. Kiracı detayında mevcut `GetLeaseSummaryAsync` kullanımını kaynak farkıyla kontrol et.

## C · Ana sayfa

- `HomeController.Index`, mevcut `PermissionCatalog.Payment.Module` sonucunu `GetHomeDashboardInput.IncludePayment` ile iletir. Kimlik doğrulama, kiracı yönlendirmesi ve ödeme izni kararının konumu korunur. `HomeDashboardService` kapsamı alt servislerin sonuçlarından almaya devam eder. Ödeme verisi okuyan dal aynı izin sonucuna bağlı kalır. [Controller](../src/KiraTakip.Web/Controllers/HomeController.cs#L21) · [Ödeme dalı](../src/KiraTakip.Application/Services/Home/HomeDashboardService.cs#L144)
- `HomeDashboardOccupancyTests` içindeki altı çağrıyı taşı ve `PermissionScopeArchitectureTests` çalıştır. Mevcut ödeme servisi çağrılarında hata atan test doubles, `IncludePayment: false` senaryosunu korur. İzinli dal için hedefli bir test ekle ve pozitif girdide `HasPaymentAccess` ile ödeme servisinin çağrıldığını doğrula.

## Paket kapanışı

1. Her adımda yalnız tablodaki ilgili legacy imzalarını çıkar ve çözümü derle. Adımın kabul testlerini `ServiceInputArchitectureTests` ile birlikte çalıştır. DI, transactional proxy ve audit kontrollerini kapanışa ekle. Entegrasyon testleri `DBTeknoPark_Test` guard'ı üzerinden koşar.
2. Çağıranları derlemeyle ve isim taramasıyla doğrula. `TenantLeaseController` mevcut özeti çağırır. `IStatisticsService` DI kayıt testi ve ana sayfa test doubles için dönüş tiplerini kontrol et. Controller action imzaları, route, policy, repository imzaları ve iş kuralları taban commit ile karşılaştırılır.
3. Test filtrelerini, geçen/düşen sayısını ve geçici listenin `29 → 25 → 22 → 21` ilerleyişini bu dosyaya ekle. Claude uygulama denetimine bu kayıt üzerinden geçilir.

## Claude plan denetimi (2026-12-14) · ONAY

Taban `1dcd198`. Sekiz imza geçici listedeki kayıtlarla birebir eşleşiyor. DTO alanları `StatisticsService` fallback yolunun kullandığı her değeri karşılıyor (`primary.Id`, `Space?.Area ?? 0`, `RentedArea`, `StartDate`, `SpaceId`, `LeaseGroupId != null`). Çağıran listesi tam: `LeaseController.Details`, `LeaseService` uzatma ve `PopulateMonthlyAmountsAsync`, `LeaseGroupService` uzatma, `HomeController.Index`. Başka `IStatisticsService` uygulaması yok. Namespace'ler mevcut klasörlerle uyumlu. Bloklayan bulgu yok. Uygulamada iki öneri işlenmeli:

1. **Eşleme yeri belirsiz.** "Bir Application eşlemesi" yerine `Lease → LeaseAmountContextDto` dönüşümünü Application katmanında tek bir statik yardımcıda topla. `LeaseService`, `LeaseGroupService` ve `Lease` entity'si geçen entegrasyon testleri (`FrozenMonthlyAmountTests`, `LeaseAreaChargeGenerationTests`) aynı yardımcıyı kullansın. Birincil alan seçimi (`OrderBy(Id).FirstOrDefault()`) yalnız orada yaşasın. Web katmanı bu yardımcıyı kullanmaz, `LeaseDetailDto`'dan doğrudan eşler.
2. **Liste yolunun fallback değerleri yazılmamış.** `PopulateMonthlyAmountsAsync` bugün sahte `Lease` üretiyor: `LeaseAreaId = 0`, `RentedArea = item.RentedArea`, `SpaceArea = item.SpaceArea`, `IsInLeaseGroup = false`, `StartDate` atanmıyor. Sahte entity kaldırılıp DTO doğrudan `LeaseListItemDto`'dan kurulur. Bu dört değer korunur. `StartDate` için `item.StartDate` verilebilir, fallback taban tutar hesabında kullanılmadığı için sonuç değişmez. Bu seçim paket kaydına yazılır.

## Uygulama doğrulaması

Çözüm her adımda `dotnet build KiraTakip.slnx --no-restore -m:1 -v:q` ile derlendi. Test filtreleri tablodaki sınıflar için `FullyQualifiedName~<sınıf>` ifadelerinin `|` ile birleştirilmesiyle oluşturuldu. Entegrasyon testleri `DBTeknoPark_Test` guard kontrolünden geçti. B’nin ilk derlemesinde A testlerinin DLL kilidi oluştu. Geçici çıktı klasöründeki ilk B koşusunda bir mimari test depo kökünü bulamadı. Tablo standart çıktı klasöründeki tekrar koşusunu gösterir.

| Adım | Geçen | Düşen | Filtredeki test sınıfları |
|---|---:|---:|---|
| A | 70 | 0 | `FrozenMonthlyAmountTests`, `LeaseAreaChargeGenerationTests`, `LeaseExtensionTests`, `LeaseGroupLifecycleTests`, `LockOrderArchitectureTests`, `LeaseAmountContextMapperTests`, `ServiceInputArchitectureTests` |
| B | 17 | 0 | `LeaseSchedulePolicyTests`, `BusinessTimeArchitectureTests`, `StatisticsServiceScheduleTests`, `ServiceInputArchitectureTests` |
| C | 92 | 0 | `HomeDashboardOccupancyTests`, `HomeDashboardPaymentTests`, `PermissionScopeArchitectureTests`, `ServiceInputArchitectureTests`, `DependencyInjectionArchitectureTests`, `TransactionalProxyResolutionTests`, `AuditArchitectureTests` |

- Geçici liste **29 → 25 → 22 → 21** kayda indi. `1dcd198` karşılaştırması yalnızca planlanan sekiz satırın çıkarıldığını doğruladı. `ServiceInputArchitectureTests` her adımda servis arayüzlerini gömülü listeyle eşleştirdi.
- `LeaseAmountContextMapper.FromLease` gerçek sözleşmelerin birincil alanını seçen tek eşlemedir. Tekli ve grup uzatma akışları ile sözleşme entity'si kullanan iki entegrasyon testi aynı yardımcıyı kullanır. Yeni testler alan sırasını, boş alanı ve yüklenmemiş `Space` durumunu doğrular.
- `PopulateMonthlyAmountsAsync` liste DTO'sundan `LeaseAreaId = 0`, `RentedArea = item.RentedArea`, `SpaceArea = item.SpaceArea` ve `IsInLeaseGroup = false` ile eşler. `StartDate` için `item.StartDate` kullanıldı. Fallback taban tutarı bu tarihi kullanmaz. Detay yolu mevcut fallback değerlerini `LeaseDetailDto` üzerinden taşır.
- Controller action imzaları ve yetkilendirme attribute'ları kaynak karşılaştırmasıyla doğrulandı. Uzatmanın tarife yazım ve tutar okuma sırası, repository imzaları ve kiracı özet akışı korundu. Yeni testler sabit iş saatiyle sözleşme durum ve süre hesaplarını, ana sayfada her iki ödeme izni durumunu doğrular.

**Claude uygulama denetimi (2026-12-14) · ONAY.** Kaynak farkı planla ve iki öneriyle birebir uyumlu. `LeaseAmountContextMapper` birincil alan seçiminin tek yeri. Detay ve liste yollarındaki fallback değerleri eski sahte entity'lerle aynı. Uzatmada tutar okuma sırası değişmedi. Geçici listeden yalnız sekiz satır çıktı. Bağımsız tam koşu 2993/2993, düşen yok. Bloklayan veya öneri niteliğinde bulgu yok.
