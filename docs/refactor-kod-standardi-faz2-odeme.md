# Faz 2 Ödeme ve Mağaza DTO dönüşüm planı

Sözleşme / Tarife paketi `f81363c` ile tamamlandı. Onur’un uygulama talimatıyla, o paketten Ödeme’ye bırakılan resolver dahil üç Application arayüzündeki **9 imza** tek DTO’ya taşındı.

## Kalan Faz 2 paketleri

| Önerilen sıra | Kapsam | İmza | Paket sonrası geçici kayıt |
|---|---|---:|---:|
| 1 | Ödeme, mağaza ve yönlendirme | 9 | 38 |
| 2 | Tahakkuk ve katalog servisleri (`Charges`, `Documents`) | 9 | 29 |
| 3 | Raporlama ve ana sayfa (`Reporting`, `Home`) | 8 | 21 |
| 4 | Davet ve parola sıfırlama | 6 | 15 |
| 5 | Rol, izin ve kiracı (`Identity` 12, `Tenants` 2) | 14 | 1 |
| 6 | Audit | 1 | 0 |

Ödeme ilk sırada gelir çünkü üç arayüz aynı mağaza ve yönlendirme akışına ait. Kimlik ve kiracı paketlerinin çağıranları planlanırken devam eden sözleşme onaycı değişikliklerinin son hali baz alınır. Sayılar mevcut [geçici imza listesine](../tests/KiraTakip.Tests/Architecture/LegacyServiceInputSignatures.txt) dayanır.

## A · Ödeme mağazası çözümleme

| Mevcut işlem | Önerilen Application imzası |
|---|---|
| `IPaymentStoreResolver.ResolveAsync(int chargeTypeId, int? spaceId, CancellationToken cancellationToken = default)` | `ResolveAsync(ResolvePaymentStoreInput input, CancellationToken cancellationToken = default)` ve `ResolvePaymentStoreInput(int ChargeTypeId, int? SpaceId)` |

- DTO’yu `KiraTakip.Models.Dtos.PaymentStoreRouting` altında tanımla. `PaymentStoreResolver`, `PaymentService`, `OnlinePaymentService`, `FixedPaymentStoreResolver` ve doğrudan resolver test çağrıları birlikte taşınır. `IPaymentStoreRoutingRepository` çağrısı nullable `SpaceId` ve mevcut token’ı almaya devam eder.
- `SpaceId == null` genel yönlendirme akışını, alan verildiyse en yakın eşleşme sırasını koru. Resolver mevcut hata kodlarını ve dönen mağaza/hesap kimliklerini korur. Çevrimiçi ödeme kapalıyken manuel akış resolver’a çağrı yapmadan `null` hesap kimliğiyle ilerler. POS başlatmada cancellation token iletilir.
- Kabul koşusu `PaymentStoreResolverTests`, `PaymentInputRulesServiceTests`, `PaymentReceiptRollbackTests`, `OnlinePaymentServiceTests`, `OnlinePaymentDisabledPaymentTests`. Null alan ve token aktarımı mevcut testlerde doğrudan sınanmıyorsa bunları hedefli testle sabitle. [Üretim çağrısı](../src/KiraTakip.Application/Services/Payments/PaymentService.cs#L298) · [Resolver](../src/KiraTakip.Application/Services/Payments/PaymentStoreResolver.cs#L12)

## B · Ödeme mağazası yönlendirmesi

| Mevcut `IPaymentStoreRoutingService` işlemi | Önerilen DTO |
|---|---|
| `DeactivateOverrideAsync(int id)` | `DeactivatePaymentStoreOverrideInput(int RoutingId)` |
| `GetOverrideChargeTypeIdAsync(int id)` | `GetPaymentStoreOverrideChargeTypeInput(int RoutingId)` |
| `GetDefaultStoreIdAsync(int chargeTypeId)` | `GetDefaultPaymentStoreInput(int ChargeTypeId)` |
| `HasUsableDefaultAsync(int chargeTypeId)` | `CheckUsableDefaultPaymentStoreInput(int ChargeTypeId)` |

- DTO’ları `KiraTakip.Models.Dtos.PaymentStoreRouting` altında tut. Yönetim controller’ında route kimliğini ilgili DTO’ya taşı. Hata dönüşünde kaydın kapsam dışında kalması durumunda `GetOverrideChargeTypeIdAsync` yine `null` verir ve controller borç tipi route değeri eklemeden listeye döner. Başarıda borç tipi kimliği korunur. Mevcut controller fake’i, pasifleştirme ve hata sonrası okuma için aynı `RoutingId` ile çağrıldığını doğrular.
- `ITransactionalService` işaretçisini ve pasifleştirme sırasını koru. `EnsureOnlinePaymentEnabled` ardından exclusive ödeme yönlendirme lock’u, aktif kaydı yükleme, sözleşme mağaza ayrışması kontrolü ve yazma gelir. Repository ve iç `PaymentStoreRoutingBusinessRules` imzaları mevcut yerlerinde kalır. `ChargeTypeService` ve `SystemSettingService` içindeki `HasUsableDefaultAsync` çağrıları repository’ye gider. `GetDefaultStoreIdAsync` Application sözleşmesi bu paket kapsamında DTO alır ve mevcut repository’ye yönlendirir.
- Kabul koşusu `AdminPaymentStoreRoutingControllerTests`, `PaymentStoreRoutingManagementTests`, `PaymentStoreRoutingLeaseSplitTests`, `PaymentStoreRoutingArchitectureTests`, `ChargeTypeDefaultRoutingTests` ve `LockOrderArchitectureTests`. [Controller hata akışı](../src/KiraTakip.Web/Controllers/AdminPaymentStoreRoutingController.cs#L59) · [Pasifleştirme sırası](../src/KiraTakip.Application/Services/Payments/PaymentStoreRoutingService.cs#L80)

## C · Mağaza ve hesap yönetimi

| Mevcut `IStoreService` işlemi | Önerilen DTO |
|---|---|
| `GetDetailAsync(int id)` | `GetStoreDetailInput(int StoreId)` |
| `UpdateAsync(int id, UpdateStoreInput input)` | Mevcut DTO’yu `UpdateStoreInput(int StoreId, string Name, string? Description, bool IsActive)` olarak güncelle |
| `ToggleStatusAsync(int id)` | `ToggleStoreStatusInput(int StoreId)` |
| `DeactivateAccountAsync(int storeId, int accountId)` | `DeactivateStoreAccountInput(int StoreId, int AccountId)` |

- DTO’ları `KiraTakip.Models.Dtos.Store` altında tut. `AdminStoreController` mevcut route kimliğini DTO’ya geçirir. `UpdateStoreInput.Name` alan adı aynı kalır. `ParameterControllerErrorMappingTests` içindeki `ThrowingStoreService`, `StoreManagementTests` ve `ParameterInputRulesServiceTests` birlikte güncellenir.
- Hesap pasifleştirmede mağaza ve hesap kimliği birlikte kontrol edilmeye devam eder. Girdi varsayılanları, hata alanı ve kodları, aktif hesap filtreleri ve saat kaynağı korunur. `StoreService` proxy işaretçisi ve hesap değiştirme transaction’ı aynı kalır.
- Kabul koşusu `StoreManagementTests`, `StoreValidationTests`, `ParameterInputRulesServiceTests`, `ParameterControllerErrorMappingTests`, `StoreArchitectureTests` ve `StoreReplaceAccountRollbackTests`. [Mağaza güncelleme ve hesap pasifleştirme](../src/KiraTakip.Application/Services/Payments/StoreService.cs#L55)

## Dönüşüm ve kapanış kontrolleri

1. Her adımda arayüzü, implementasyonu, derleyicinin bulduğu çağıranları ve fake’leri birlikte güncelle. `DispatchProxy`, `IInterceptor` ve reflection kullanan testleri ayrıca tara. Controller action imzası, binding, policy ve route farklarını kaynak üzerinden kontrol et.
2. DTO içindeki kimlikler işlem hedefini gösterir. İşlemi yapan kullanıcının row-level kapsamı mevcut `IPermissionScopeReader` üzerinden okunur. Transaction işaretçileri, `SaveChangesAsync`, lock ve audit çağrıları ile `BusinessValidationException.Field` anahtarlarını başlangıçla karşılaştır.
3. Geçici listeden A’da 1, B’de 4 ve C’de 4 kayıt çıkar. Sayılar sırasıyla **46 → 42 → 38** olmalı. Her fark yalnız ilgili imzaları çıkarmalı. `ServiceInputArchitectureTests` güncel ihlaller ile listenin iki yönlü eşitliğini doğrulamalı. Devam eden `ILeaseApproverPolicy` çalışmasının mimari test değişikliklerini uygulama başlangıcında yeniden kontrol et.
4. Her adımda çözümü derle ve hedefli koşuyu kaydet. Son adımda DI, transaction, audit ve lock kontrollerini de çalıştır. DB testleri proje guard’ıyla `DBTeknoPark_Test` üzerinde koşar. Sonuçta geçen/düşen sayılarını, filtreleri ve varsa önceki davranıştan sapmayı kaydet.

## Uygulama doğrulaması

- Geçici listede **38 kayıt** kaldı. Başlangıç listesinden yalnız `Payments` altındaki 9 kayıt çıkarıldı. Controller action imzaları, route ve policy attribute’ları ile transaction işaretçileri, lock ve yazma çağrıları başlangıçla eşleşti. Mağaza formundaki `Name` hata anahtarı korundu.
- **A · 67/67.** A kabul listesindeki sınıflar, `ServiceInputArchitectureTests`, `ManualChargeLeaseDetailTests` ve `LeaseChargeSpaceReadTests`. Null alan ve cancellation token kontrolleri `PaymentStoreResolverTests` içinde geçti.
- **B · 50/50.** B kabul listesindeki sınıflar ve `ServiceInputArchitectureTests`. Mevcut controller fake’i iki DTO’nun aynı route kimliğini taşıdığını doğruladı.
- **C ve kapanış · 170/170.** C kabul listesindeki sınıflara `ServiceInputArchitectureTests`, `DependencyInjectionArchitectureTests`, `TransactionalProxyResolutionTests`, `AuditArchitectureTests`, `LockOrderArchitectureTests`, `PaymentStoreResolverTests`, `PaymentStoreRoutingArchitectureTests` ve `AdminPaymentStoreRoutingControllerTests` eklendi. Yeni controller testi route kimliğinin güncelleme DTO’suna gittiğini ve `Name` hatasının formda eşlendiğini doğruladı.
- Üç adımda da çözüm derlendi. Son derleme sıfır hata verdi. Entegrasyon testleri `DBTeknoPark_Test` üzerinde geçti. Tam test paketi bu turda çalıştırılmadı. TRX dosyaları `%TEMP%/kiratakip-dto-odeme` altında.
- **Claude uygulama denetimi (2026-12-14) · ONAY.** Dokuz imza plandaki DTO adlarıyla taşındı; davranış, kapsam, transaction, lock ve hata alanı değişmedi. Geçici liste 38 kayıt. Bağımsız hedefli koşu (A, B, C kabul sınıfları ve kapanış kontrolleri, geniş `Store` filtresi) 355/355 geçti. Not: `IPaymentStoreRoutingService.GetDefaultStoreIdAsync` için `src` içinde çağıran yok; paketten önce de yoktu, kaldırılması ayrı karar.
