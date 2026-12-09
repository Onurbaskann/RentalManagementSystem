# Faz 2 Sözleşme ve Tarife DTO dönüşüm planı

Pilot commit’i `fe1ad36` sonrasında kalan 77 imzanın **30’u** bu pakette tek DTO’ya taşındı. Sözleşme ve Tarife servislerindeki dokuz arayüz, çağıranlarıyla birlikte dört adımda dönüştürüldü. Onur, Claude’un plan denetimindeki üç şart işlendikten sonra uygulamayı onayladı.

## Kapsam ve sıra

| Adım | Arayüzler | Dönüşüm | Kalan geçici kayıt |
|---|---|---:|---:|
| A · Sözleşme | `ILeaseService`, `ILeaseGroupService`, `ILeaseExpirationService`, `IDepositRefundStatusService` | 10 | 67 |
| B · Yıllık tarife matrisi | `IRateScheduleService` | 3 | 64 |
| C · Tarife çözümleme | `IRateResolverService`, `ISpaceRateResolver`, `IBatchRateResolver` | 4 | 60 |
| D · Tarife dondurma | `ILeaseRateFreezeService` | 13 | 47 |

`IPaymentStoreResolver.ResolveAsync` Ödeme paketinde ele alınacak. İki üretim çağıranı `PaymentService` ve `OnlinePaymentService`. Tarife dondurmadaki ödeme mağazası tutarlılık kontrolleri ayrı bir akış ve D adımında doğrulanacak. Faz 3’teki karma tarife kaynağı ayrı bir davranış değişikliği olarak planlanmış durumda. [Ana uygulama planı](refactor-kod-standardi-uygulama-plani.md#faz-2--uygulama-servislerinde-tek-dto)

## A · Sözleşme

| Mevcut servis metodu | Önerilen Application DTO |
|---|---|
| `ILeaseService.GetSpaceOptionsAsync` | `GetLeaseSpaceOptionsInput(IReadOnlyCollection<int> SpaceIds)` |
| `ILeaseService.GetReviewHistoryAsync` | `GetLeaseReviewHistoryInput(int LeaseId)` |
| `ILeaseService.GetApprovalPreviewAsync` | `GetLeaseApprovalPreviewInput(int LeaseId)` |
| `ILeaseService.GetExtensionPreviewAsync` | `GetLeaseExtensionPreviewInput(int LeaseId, DateTime NewEndDate)` |
| `ILeaseGroupService.GetApprovalPreviewAsync` | `GetLeaseGroupApprovalPreviewInput(int GroupId)` |
| `ILeaseGroupService.GetGroupExtensionPreviewAsync` | `GetLeaseGroupExtensionPreviewInput(int GroupId, DateTime NewEndDate)` |
| `ILeaseGroupService.GetLinkByLeaseIdAsync` | `GetLeaseGroupLinkByLeaseIdInput(int LeaseId)` |
| `ILeaseExpirationService.FindCandidatesAsync` | `FindLeaseExpirationCandidatesInput(int BatchSize)` |
| `ILeaseExpirationService.ExpireAsync` | `ExpireLeaseInput(int LeaseId)` |
| `IDepositRefundStatusService.IsRefundedAsync` | `GetLeaseDepositRefundStatusInput(int LeaseId)` |

- DTO’ları `KiraTakip.Models.Dtos.Lease` altında mevcut ilgili dosyalara ekle. `LeaseController` ve `.Group` partial dosyasında Application DTO’larını oluştur. Route, binder ve policy ile `GetLeaseExtensionPreviewViewModel` ve `GetLeaseGroupExtensionPreviewViewModel` alanları korunur. `ILeaseGroupRepository.GetLinkByLeaseIdAsync(int leaseId)` ve `ILeaseApplicationRules` iç sözleşmeleri aynı kalır.
- `LeaseExpirationBackgroundService` aday sorgusu ile süre dolumu çağrısını DI’dan aldığı `ILeaseExpirationService` üzerinden sürdürür. `LeaseService`, `LeaseGroupService`, `LeaseExpirationService` üzerindeki `ITransactionalService` işaretçileri ve süre dolumunun readerless yolu korunur. `DummyDepositRefundStatusService` ve `LeaseGroupLifecycleTests` içindeki iade reddi fake’i yeni DTO’yu alır. Grup yeniden yapılandırmasında aynı sözleşme kimliğinin iletildiğini doğrula.
- `LeaseGroupService` içindeki `nameof(spaceId)` tarafından üretilen `spaceId` alan anahtarı korunur. Grup kapsamı, NotFound/Forbidden ayrımı, önizlemenin yazma yapmaması, seçicide kapsam filtresi ve boş sonuç davranışı karşılaştırılır. [Mevcut alan anahtarı](../src/KiraTakip.Application/Services/Leases/LeaseGroupService.cs#L636)
- Kabul testleri `LeaseApprovalServiceTests`, `LeaseGroupServiceTests`, `LeaseGroupLifecycleTests`, `LeaseSpaceTreeTests`, `LeaseLifecyclePreviewWebTests`, `LeaseGroupControllerArchitectureTests`, `LeaseExpirationServiceTests`, `ReaderlessPathTests` ve `TransactionalProxyResolutionTests`.

## B · Yıllık tarife matrisi

| Mevcut servis metodu | Önerilen Application DTO |
|---|---|
| `IRateScheduleService.GetMatrixAsync` | `GetRateMatrixInput(int Year)` |
| `IRateScheduleService.SaveMatrixAsync` | Mevcut `SaveRateMatrixInput` tipini `SaveRateMatrixInput(int Year, List<SaveRateCellInput> Cells)` olarak güncelle |
| `IRateScheduleService.ToggleStatusAsync` | `ToggleRateYearStatusInput(int Year)` |

- DTO’lar `KiraTakip.Models.Dtos.RateSchedule` altında kalır. `AdminRateController.UpdateLine` route ile form yılı uyuşmazlığında `BadRequest` döndürmeye devam eder. Geçersiz ModelState mevcut matrisi ve gönderilen değerleri kullanarak formu yeniden gösterir. Yazma DTO’sunun `Year` değeri doğrulanmış route yılından gelir. [AdminRateController](../src/KiraTakip.Web/Controllers/AdminRateController.cs#L28)
- Matris bulunamadığında mevcut sonuç korunur. Geçersiz kategori, borç tipi ve fiyat kuralları ile yıl seçimi değişmez. `RateScheduleInputRulesServiceTests` çalıştırılır. Yıl uyuşmazlığı ve geçersiz ModelState için mevcut Web kapsamı taranır ve çağrılar sınanmıyorsa controller testiyle doldurulur.

## C · Tarife çözümleme

| Mevcut servis metodu | Önerilen Application DTO |
|---|---|
| `IRateResolverService.ResolveAsync` | `ResolveRateInput(int? LeaseId, int? TenantId, int SpaceId, int ChargeTypeId, DateTime Period)` |
| `ISpaceRateResolver.ResolveAsync` | `ResolveSpaceRateInput(int SpaceId, int TenantCategoryId, int ChargeTypeId, DateTime Period)` |
| `ISpaceRateResolver.ResolveForFreezeAsync` | `ResolveSpaceRateForFreezeInput(int SpaceId, int TenantCategoryId, int ChargeTypeId, int FreezeYear)` |
| `IBatchRateResolver.ResolveManyAsync` | `ResolveRatesBatchInput(IReadOnlyCollection<RateResolutionRequest> Requests)` |

- Yeni resolver DTO’ları `KiraTakip.Models.Dtos.Pricing` altında tanımlanır. Toplu çözümlemede `RateResolutionRequest` satır tipi ve sözlük anahtarı korunur. Tekli resolver’daki eski `unitId` parametresi uygulamanın kullandığı `SpaceId` adını alır. Sözleşmeli çağrının repository’den aldığı alan, giriş alanının yerini mevcut akıştaki gibi alır. Sözleşmesiz çağrı nullable `TenantId` ve verilen alanla devam eder. [RateResolverService](../src/KiraTakip.Application/Services/Pricing/RateResolverService.cs#L16)
- `StatisticsService`, `ChargeGenerationService`, `SeedDataService`, `LeaseRateFreezeService` ve resolver’lar arası çağrılar aynı adımda taşınır. Seed çağrıları yalnız derleme ve mevcut testlerle kontrol edilir. Tarifede sözleşme override, alan, ata ve genel tarife sırası korunur. Döneme göre çözümlemede önceki yıla düşme, dondurmada yalnız `FreezeYear` kullanımı ve toplu çözümün tekliyle eşdeğerliği doğrulanır.
- Kabul testleri `SpaceRateResolverTests`, `BatchRateResolverTests`, `PricingArchitectureTests`, `SpaceRateScopeTests`, `FrozenRateChargeGenerationTests` ve `LeaseAreaChargeGenerationTests`. Override, alan, ata ve genel tarife sırasını `PricingArchitectureTests` sınar. Dondurma resolver çağrısının yıllara göre davranışı `LeaseRateFreezeTests` ile de sınanır.

## D · Tarife dondurma

| Mevcut `ILeaseRateFreezeService` metodu | Önerilen Application DTO |
|---|---|
| `BuildPlanAsync(int leaseId, …)` | `BuildLeaseRateFreezePlanByIdInput(int LeaseId, DateTime EffectiveFrom, int FreezeYear)` |
| `BuildPlanAsync(Lease lease, …)` | `BuildLeaseRateFreezePlanInput(Lease Lease, DateTime EffectiveFrom, int FreezeYear, bool ReuseDraftRows = true)` |
| `ValidateDecisions`, `EnsurePaymentStoresAsync`, `GetPaymentStoreMismatchesAsync`, `CalculateSummary`, `ApplyAsync` | `LeaseRateFreezePlanDecisionsInput(LeaseRateFreezePlan Plan, IReadOnlyList<LeaseRateFreezeDecision> Decisions)` |
| `GetStoreMismatchesAsync` | `GetLeaseRateStoreMismatchesInput(Lease Lease, DateTime EffectiveFrom, DateTime EndDate, IReadOnlyList<LeaseExtensionRateLineDto> Lines)` |
| `GetApprovalPreviewAsync` | `GetLeaseRateApprovalPreviewInput(Lease Lease)` |
| `GetExtensionPreviewAsync` | `GetLeaseRateExtensionPreviewInput(Lease Lease, DateTime NewEndDate)` |
| `GetRegenerationRatesAsync` | `GetLeaseRegenerationRatesInput(Lease Lease, DateTime StartMonth)` |
| `ApplyRegenerationAsync` | `ApplyLeaseRateRegenerationInput(Lease Lease, DateTime StartMonth, IReadOnlyList<LeaseRateFreezeDecision> Decisions, bool CanOverrideRate)` |
| `ApplyExtensionAsync` | `ApplyLeaseRateExtensionInput(Lease Lease, DateTime NewEndDate, IReadOnlyList<LeaseRateFreezeDecision> Decisions, bool CanOverrideRate)` |

- DTO’ları mevcut dondurma tipleriyle aynı `KiraTakip.Models.Dtos.Lease` alanında tut. Kimlikle yükleyen girişin adı `BuildPlanByIdAsync`, yüklü `Lease` alan girişin adı `BuildPlanAsync` olsun. Yüklü girişte çağıranın `Lease` örneği ve `Areas` koleksiyonu korunur. Kimlikle giriş mevcut `GetWithAreasAsync` yolunu ve `Lease.NotFound` kodunu sürdürür. Varsayılan `ReuseDraftRows = true` kalır. Uzatma ve yeniden üretimin iç planlaması açıkça `false` ile devam eder. [LeaseRateFreezeService](../src/KiraTakip.Application/Services/Pricing/LeaseRateFreezeService.cs#L41)
- Ortak plan ve karar DTO’su aynı plan üzerinde çalışan beş metoda verilir. Mevcut plan, karar ve sonuç tipleri korunur. `CanOverrideRate` mevcut akışta `LeaseController` içinde `PermissionCatalog.Lease.OverrideRate` izniyle üretilir, sözleşme input DTO'larıyla taşınır ve `LeaseApplicationRules` tarafından iletilir. Bu bir yetki bayrağıdır, row-level kapsam değildir. Taşıma yolu bu pakette değişmez. Çağıranın row-level kapsamı servis okuyucusundan alınır. `Apply*` metodlarında kaydetme sorumluluğu çağıranda kalır.
- `LeaseApplicationRules`, `SeedDataService`, `ApprovalDecisions`, `ExtensionDecisions` ve `LeaseRateFreezing` test yardımcıları ile servis içi çağrılar yeni girişlere bağlanır. Root lock ve shared ödeme yönlendirme lock sırası korunur. Mağaza ayrışması, kesilmeyecek ve özel fiyat kararları, mevcut ileri tarihli frozen satırlarla birleşim ve uzatma/yeniden üretim sınır ayları doğrulanır.
- Kabul testleri `LeaseRateFreezeTests`, `LeaseApprovalServiceTests`, `LeaseGroupLifecycleTests`, `PaymentStoreRoutingLeaseSplitTests`, `LeaseExtensionPaymentStoreTests`, `FrozenRateChargeGenerationTests` ve `LockOrderArchitectureTests`.

## Paket başına doğrulama

1. Arayüz, implementasyon, controller, hosted service, seed çağrısı ve test tüketicilerini aynı değişiklikte taşı. Aynı isimli repository ve business rules çağrılarını sembol üzerinden ayırt et. Derleme sonrasında `DispatchProxy`, `IInterceptor`, reflection ve konumsal argüman okuyan fake’leri ayrıca tara. İsme göre ayrışan veya DTO alanını kullanan fake’lerde değer aktarımını doğrula.
2. HTTP action imzaları, route ve yetki attribute’ları ile transaction işaretçisi, explicit UoW, audit ve lock çağrıları için başlangıç ve sonuç farkını kontrol et. `LockOrderArchitectureTests` kaynak metninde alıcı ve metot adlarını arar. DTO’ya geçerken `rateFreezeService.ApplyExtensionAsync(` ve `rules.ApplyExtensionRatesAsync(` gibi aranan çağrı biçimlerini koru. `BusinessValidationException.Field` anahtarlarının harf büyüklüğünü ve mevcut hata kodlarını koru. İşlemi yapan kullanıcının kapsamının servis okuyucusundan alındığını kod incelemesinde doğrula.
3. Geçici listeden adım tablosundaki kesin imzaları çıkar. Her adım sonunda çıkarılan anahtarları önceki listeyle karşılaştır. Mimari test güncel ihlal kümesi ile listeyi iki yönde eşit bulmalı. Kapanışta `Leases` ve `Pricing` kaydı sıfır, toplam 47 olmalı. [Geçici imza listesi](../tests/KiraTakip.Tests/Architecture/LegacyServiceInputSignatures.txt)
4. Her adımda çözümü derle, `ServiceInputArchitectureTests` ve ilgili hedefli testleri çalıştır. Adım kapanışında `AuditArchitectureTests`, `TransactionalProxyResolutionTests`, `LockOrderArchitectureTests` ve birleştirilmiş regresyon setini çalıştır. DB testlerinde proje guard’ı ile `DBTeknoPark_Test` kullan. Test filtrelerini, sayıları ve sonuçları denetim kaydına ekle.

## Claude plan denetimi

Claude 30 imzanın tam kapsamını, yüklü `Lease` ile kimlikle yükleme ayrımını, `SaveRateMatrixInput.Year` kaynağını, lock ve hata alanı korumasını ve 77’den 47’ye düşüşü doğruladı (2026-12-09). Sonuç şartlı onaydı. C kabul listesine `PricingArchitectureTests` ve `SpaceRateScopeTests`, D kabul listesine `LeaseExtensionPaymentStoreTests`, test yardımcılarına `ExtensionDecisions` eklendi. `CanOverrideRate` kaynağı düzeltildi. Onur güncel planı onayladı.

## Uygulama doğrulaması

- Dokuz arayüzdeki 30 yeni DTO imzası kaynakta eşleştirildi. Geçici listede `Leases` ve `Pricing` kaydı kalmadı. Listede başlangıca göre yalnız bu 30 kayıt çıkarıldı.
- Üç controller dosyasında HTTP action imzaları ve route/yetki attribute’ları, değişen Application servislerinde transaction ve ödeme yönlendirme lock satırları başlangıç commit’iyle karşılaştırıldı. `LeaseGroupService` içindeki `spaceId` alan anahtarı korundu.
- **A · 121/121.** `ServiceInputArchitectureTests` ve A kabul listesindeki tüm sınıflar.
- **B · 15/15.** `ServiceInputArchitectureTests`, `RateScheduleInputRulesServiceTests`, `AdminRateMatrixControllerTests`.
- **C · 65/65.** `ServiceInputArchitectureTests` ve C kabul listesindeki tüm sınıflar, `LeaseRateFreezeTests` dahil.
- **D ve birleşik regresyon · 193/193.** D kabul listesindeki sınıflara `ServiceInputArchitectureTests`, `AuditArchitectureTests`, `TransactionalProxyResolutionTests`, `LeaseGroupConcurrencyTests`, `LeaseExtensionTests`, `RegenerationEngineTests`, `PricingArchitectureTests`, `RateScheduleInputRulesServiceTests` ve `AdminRateMatrixControllerTests` eklendi.
- Son çözüm derlemesinde sıfır hata. Entegrasyon koşuları `DBTeknoPark_Test` üzerinde geçti.

### Tam test paketi

- 2026-12-09’da `dotnet test tests/KiraTakip.Tests/KiraTakip.Tests.csproj --no-build` filtresiz çalıştı. 2.915 test yürütüldü. 2.909 geçti, 6 test Windows Event Log yazma hatasıyla düştü. Süre yaklaşık 32 dakika 30 saniye.
- Aynı derlemede sandbox dışında `ProductionErrorPipelineTests` tekrar çalıştırıldı. **7/7 geçti.** TRX kayıtları karşılaştırıldı ve ilk koşuda düşen altı senaryonun tamamı tekrar koşusunda geçti. Önceki çalışmada veri nedeniyle düşen `ServerSidePaginationRepositoryTests.RepositoryPages_ShouldExecuteCountSearchSkipAndTakeOnSqlServer` bu tam koşuda geçti.
- Test kanıtı `%TEMP%/kiratakip-sozlesme-tarife-tam-1796801407182` altında `tam.trx` ve `eventlog-tekrar.trx` dosyalarında.

## Claude uygulama denetimi

**ONAY (2026-12-09).** Claude 30 DTO imzasını, kalan 47 kaydın pilot listesinin alt kümesi olduğunu ve HTTP, transaction, lock ve hata alanı sözleşmelerinin korunduğunu doğruladı. Derleme başarılı. Architecture, `LeaseRateFreezeTests`, `RateScheduleInputRulesServiceTests` ve `AdminRateMatrixControllerTests` koşusu **111/111** geçti.

Paket Onur’un commit’i için hazır. Faturalanan Alan F1 bu commit’i temel alacak.
