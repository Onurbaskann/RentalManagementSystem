# Faz 2 · Servis sözleşmeleri ve Alan / Ön Tahsis pilotu

**Durum:** Pilot uygulandı. Claude uygulama denetimi **ONAY** (2026-12-08).

**Kaynak:** Envanter `ca165c2` ve Faz 1 çalışma kopyasından çıkarıldı. Pilot `alan-hiyerarsisi` dalında `3d6109b` temelinde uygulandı.

**Ana plan:** [Kod standardı uygulama planı](refactor-kod-standardi-uygulama-plani.md#faz-2--uygulama-servislerinde-tek-dto).

## Proje geneli envanter

[CSV envanteri](refactor-kod-standardi-faz2-envanter.csv), incelenen 76 arayüzün 74'ünde bulunan 417 metot imzasını içeriyor. `ICurrentUserContext` ve `ISmtpConfigurationValidator` yalnız property bildirdiği için CSV'de satırları yok. Her imzada kaynak ve satır, kapsam kararı, pilot DTO önerisi ve paket sırasında incelenecek referans adayı dosyalar var.

| Durum | İmza |
|---|---:|
| Tek iş girdisi DTO ile uyumlu | 183 |
| İş girdisi yok, onaylı istisna | 41 |
| Dönüşüm gerekli | 110 |
| Teknik sözleşme, kapsam dışı | 83 |
| **Toplam** | **417** |

- Kapsamda 49 arayüz ve 334 imza var. Uygulama servislerine dört tarife/mağaza resolver'ı dahil. JSON, MVC, EF ve HTTP çıktıları envanter ölçütüne dahil edilmedi.
- Repository, domain policy, iç `*BusinessRules`, kullanıcı bağlamı, clock, provider, cache ve bootstrap sözleşmeleri ayrı katmanlarda kalır. `IMailService`, `IMaskingService`, `ISecureTokenService` ve `IUserSecurityService` mevcut uygulamada sırasıyla taşıma, maskeleme, token ve Identity security stamp teknik adaptörleridir. Bunlar kapsam dışı olarak işaretlendi. `ISpaceScopeService` ise alan kimliklerinden hedef atama bağlamı oluşturan uygulama servisi olarak kapsamda.
- Sayım, interface metot bildirimlerini Roslyn sözdizimi ağacından alır. Girdi tipi doğrulamasında Application DTO tip bildirimleri ve mevcut sayfalama sözleşmesi `TableQuery` kullanıldı. `CancellationToken` iş girdisi sayılmaz. Tek entity veya çıplak koleksiyon bir işlem DTO'su olarak kabul edilmedi. Kapsamdaki 183 uyumlu imzanın yanı sıra 41 girdi gerektirmeyen çağrı var.
- Referans sütunu arayüz veya uygulama sınıfı adını taşıyan kaynak dosyalarını listeler. Üye çağrısına göre kesin tüketici eşleşmesi dönüşüm paketinde derleyici ve hedefli aramayla tamamlanacak. Özellikle inference ile kurulan test yardımcıları ve DI factory'leri kontrol edilecek. Önceki 76 bulgu, yalnızca önceki denetimin değişen yollarındaki farklı kapsamla elde edilmişti.

## Pilot DTO listesi

Pilot sekiz servis arayüzünü kapsıyor. **47 imzanın 33'ü değişecek.** Yedi imza zaten DTO kullanıyor, yedisi girdi almıyor. Yeni DTO'lar mevcut `KiraTakip.Models.Dtos.Space` namespace'inde tutulacak. Aşağıdaki içerikler taslaktır.

| Arayüz / işlem | Yeni giriş DTO'su |
|---|---|
| `ISpaceService.GetTreeAsync` | `GetSpaceTreeInput(int SpaceId)` |
| `ISpaceService.GetDetailAsync` | `GetSpaceDetailInput(int SpaceId)` |
| `ISpaceService.GetReservationRuleAsync` | `GetSpaceReservationRuleInput(int SpaceId)` |
| `ISpaceService.GetDescendantReservationRulesAsync` | `GetSpaceDescendantReservationRulesInput(int SpaceId)` |
| `ISpaceService.GetEditLockInfoAsync` | `GetSpaceEditLockInfoInput(int SpaceId)` |
| `ISpaceService.GetHistoryAsync` | `GetSpaceHistoryInput(int SpaceId)` |
| `ISpaceService.GetAddressAsync` | `GetSpaceAddressInput(int SpaceId)` |
| `ISpaceService.UpdateAddressAsync` | `UpdateSpaceAddressInput(int SpaceId, SpaceAddressInput Address)` |
| `ISpaceService.DeactivateAsync` / `ActivateAsync` | `DeactivateSpaceInput(int SpaceId)` / `ActivateSpaceInput(int SpaceId)` |
| `ISpaceService.GetDeletePreviewAsync` / `DeleteAsync` | `GetSpaceDeletePreviewInput(int SpaceId)` / `DeleteSpaceInput(int SpaceId)` |
| `ISpaceTypeService.UpdateAsync` | `UpdateSpaceTypeInput(int Id, SpaceTypeInput Values)` |
| `ISpaceTypeService.ToggleStatusAsync` / `DeleteAsync` | `ToggleSpaceTypeStatusInput(int Id)` / `DeleteSpaceTypeInput(int Id)` |
| `ISpaceAttributeService.UpdateAsync` | `UpdateSpaceAttributeInput(int Id, SpaceAttributeInput Values)` |
| `ISpaceAttributeService.ToggleStatusAsync` / `DeleteAsync` | `ToggleSpaceAttributeStatusInput(int Id)` / `DeleteSpaceAttributeInput(int Id)` |
| `ISpaceAttributeService.GetValuesAsync` / `SaveValuesAsync` | `GetSpaceAttributeValuesInput(int SpaceId)` / `SaveSpaceAttributeValuesInput(int SpaceId, IReadOnlyList<SpaceAttributeValueInput> Values)` |
| `ISpaceAttributeService.GetTypeSuggestionsAsync` | `GetSpaceTypeAttributeSuggestionsInput(int SpaceTypeId)` |
| `ISpaceRateService.GetListAsync` / `GetDescendantRatesAsync` | `GetSpaceRatesInput(int SpaceId)` / `GetSpaceDescendantRatesInput(int SpaceId)` |
| `ISpaceRateService.DeleteAsync` | `DeleteSpaceRateInput(int ExpectedSpaceId, int RateId)` |
| `IPreAllocationService.GetPageAsync` | `GetPreAllocationsPageInput(TableQuery Query, PreAllocationFilter Filter)` |
| `IPreAllocationService.GetByIdAsync` / `ExtendAsync` | `GetPreAllocationByIdInput(int Id)` / `ExtendPreAllocationInput(int Id, DateTime NewHoldUntil)` |
| `IPreAllocationService.CancelAsync` | `CancelPreAllocationInput(int Id, string? Reason)` |
| `IPreAllocationExpirationService.FindCandidatesAsync` / `ExpireAsync` | `FindPreAllocationExpirationCandidatesInput(int BatchSize)` / `ExpirePreAllocationInput(int PreAllocationId)` |
| `ISpaceOccupancyService.GetStatesAsync` — repository'den okuyan | `GetSpaceOccupancyStatesInput(IReadOnlyCollection<string> RootPaths)` |
| `ISpaceOccupancyService.GetStatesAsync` — hazır satır alan | `GetSpaceOccupancyStatesForRowsInput(IReadOnlyCollection<string> RootPaths, IReadOnlyList<SpaceOccupancyRow> Rows)`. Önerilen metot adı `GetStatesForRowsAsync`. |
| `ISpaceScopeService.BuildAsync` | `BuildTargetSpaceScopeInput(bool TargetHasGlobalAccess, IReadOnlyCollection<int> TargetSpaceIds)` ve ayrı `CancellationToken ct = default`. DTO hedef atamaları taşır. İşlemi yapan kullanıcının yetki kapsamı `IPermissionScopeReader` üzerinden alınır. |

Mevcut `TableQuery`, `CreateSpaceInput`, `UpdateSpaceInput`, `SpaceTypeInput`, `SpaceAttributeInput`, `SpaceRateInput` ve `CreatePreAllocationInput` tek başına girdileri karşılayan imzalarda kullanılmaya devam eder. `SpaceAddressInput`, `SpaceAttributeValueInput` ve `PreAllocationFilter` yeni kapsayıcı DTO'larda yeniden kullanılır. Mevcut null varsayılanları ve koleksiyon tipleri korunur. Örneğin occupancy'de hazır boş satır listesi repository'den yeniden okuma başlatmaz.

## Uygulama paketleri ve kabul

| Paket | İmza | Birlikte değişecek üretim/test noktaları |
|---|---:|---|
| A · Alan | 12 | `SpaceService`, `SpaceController`, ilgili kullanıcı alan ağacı ve katalog tüketicileri, `SpaceServiceTests` ve controller fake'leri |
| B · Tür / özellik / tarife | 12 | Katalog ve tarife servisleri, `AdminSpaceTypeController`, `AdminSpaceAttributeController`, `SpaceController`, `SpaceCatalogServiceTests`, `AdminSpaceFormFieldTests` ve `SpaceRateBindingTests.RecordingRates` |
| C · Ön tahsis | 6 | Ön tahsis servisleri ve controller, süre dolumu hosted service'i, integration ve concurrency harness'leri |
| D · Doluluk / kapsam | 3 | `SpaceService`, `AdminUserService`, `TenantUserService`, Infrastructure `PermissionScopeCacheService` ve ilgili kapsam/doluluk testleri |

1. Her pakette eski imza, implementasyon ve tüm çağıranlar birlikte taşınır. Geçiş overload'u bırakılmaz. Excel aracının Alan ve Alan Türü oluşturma girişleri mevcut DTO'ları kullanıyor. Pilot sonunda Excel aktarım projesi ve testleriyle bu girişlerin bağlandığı doğrulanır.
2. `PreAllocationService` ve `PreAllocationExpirationService` bugün `ITransactionalService` işaretçisiyle proxy kullanıyor. Alan ve katalogdaki mevcut `IUnitOfWork.ExecuteInTransactionAsync` sınırları ayrıca korunur. Paket başı ve sonunda işaretçi, `[Transactional]` ve explicit UoW akışlarını karşılaştır. Alan/kiracı kilit sırasını, readerless süre dolumunu ve repo kapsam parametrelerini doğrula.
3. Her pakette değişen metot adlarıyla birlikte testlerde `DispatchProxy`, `IInterceptor`, reflection ve `args[n]` gibi konuma göre argüman okuyan kullanımlar taranır. Eşleşen fake'ler argümanları yeni DTO üzerinden okur. Paket A'da `SpaceControllerTabRedirectTests` içindeki adres fake'i `GetSpaceAddressInput.SpaceId` üzerinden eşleşir. Controller testi doğru kimlik için fake'in döndürdüğü dolu adresin view model'e taşındığını doğrular.
4. Pilotla birlikte DTO kuralı `CLAUDE.md` Mimari Sabitler bölümüne yazılır. Aynı bölümdeki row-level kapsam maddesi, `ISpaceScopeService` girdisini çağıran kodun hazırladığı hedef atamalar olarak açıklar. `PermissionScopeCacheService` bu girdiyi scope reader'ın kullandığı kapsamı oluştururken hazırlamaya devam eder. İşlemi yapan kullanıcının kapsamı `IPermissionScopeReader` üzerinden alınır ve DTO ile aktarılmaz. Web katmanındaki `ICurrentUserPermissionService`, Application servis sözleşmesi kapsamının dışındadır.
5. Architecture testi tek sözleşme girdisini, DTO tipini ve iki istisnayı denetler. Pilot sonunda kalan **77** ihlalin anahtarları arayüz, metot ve sıralı parametre tiplerinden oluşur. Test güncel ihlal kümesiyle geçici listeyi iki yönde karşılaştırır. Listesiz bir ihlal de silinmiş veya uyumlu hale gelmiş bir imzanın listede kalması da testi düşürür. Sonraki paketlerde liste önceki onaylı listenin alt kümesi olur. Yeni, geri dönen veya başka imzayla değiştirilen ihlal kaydı kabul edilmez.
6. Her paket derlenir ve ilgili controller/servis testleri, DI/proxy ve yetki kapsamı testleri çalıştırılır. Pilot kapanışında sekiz arayüzdeki 33 sapmanın giderildiği ve HTTP route, binder, scope, hata kodu, `BusinessValidationException.Field` anahtarının yazımı ve harf büyüklüğü, varsayılan değer ile çıktının korunduğu doğrulanır. Örneğin Sözleşme paketinde `LeaseGroupService` içindeki `spaceId` anahtarı DTO property adına dönüşmemelidir. DB gereken testler proje guard'ı üzerinden yalnız test DB ile çalışır. Şema, migration veya seed değişikliği gerekmiyor.

## Uygulama doğrulaması

- Sekiz arayüzdeki 47 metot yeniden sayıldı ve CSV'de planlanan 33 DTO imzası kaynak kodla eşleştirildi. Scope DTO alan adları, ayrı `CancellationToken` ve hazır doluluk satırlarına ait `GetStatesForRowsAsync` dahil.
- Dört controller dosyasındaki action imzaları, HTTP attribute'ları ve yetki politikaları başlangıç commit'iyle aynı. `SpaceService` (6), `SpaceTypeService` (3) ve `SpaceAttributeService` (1) explicit UoW çağrıları ile iki ön tahsis servisinin `ITransactionalService` işaretçisi korundu.
- `CLAUDE.md` Application servis girdisi ve row-level kapsam kurallarını içeriyor. [Architecture testi](../tests/KiraTakip.Tests/Architecture/ServiceInputArchitectureTests.cs) [77 eski imzayı](../tests/KiraTakip.Tests/Architecture/LegacyServiceInputSignatures.txt) iki yönlü doğruluyor. Adres ve yetki cache fake'leri yeni DTO argümanlarını kontrol ediyor.
- Paket A 160/160, Paket B 92/92, Paket C 215/215, Paket D 261/261. Test paketleri bazı ortak kontroller içerir. Son çözüm derlemesi başarılı. Excel aktarım projesi ve testleri bu doğrulamaya dahil.
- Son derlemede kiralama doluluğu, açık kayıtlar, rezervasyon kilidi, alan yaşam döngüsü ve eşzamanlılık regresyon koşusu 40/40 geçti. Tam test paketi bu pilotta yeniden çalıştırılmadı.

## Claude uygulama denetimi

- Claude 33 dönüşümü, 77 kayıtlık geçici listeyi ve plan denetimindeki üç şartı doğruladı. Derleme başarılı. Mimari, unit fake ve Excel aktarım testleri 153/153, test DB üzerindeki pilot entegrasyon testleri 484/484 geçti. Codex'in rapor sonrası mimari kural, adres fake'i ve yetki cache'i odaklı tekrar koşusu 75/75 geçti.
- Sonraki paketlerde geçici listenin önceki onaylı listenin alt kümesi olduğunu doğrula. Mimari test imzaları denetler. DTO alanları üzerinden çağıranın kapsamının taşınmadığı kod incelemesinde doğrulanır. Sözleşme paketinde `BusinessValidationException.Field` değerlerinin yazımını koru. `LeaseGroupService` içindeki `spaceId` buna örnek.

## İnceleme odakları

- Teknik kapsam dışı dörtlünün ve kapsama alınan dört resolver'ın sınıflandırılması.
- `TableQuery` ve iç içe kullanılan mevcut DTO'ların yeniden kullanımı.
- İki doluluk girişinin ayrılması, süre dolumu proxy davranışı ve hedef yetki kapsamının taşınma biçimi.
- Paket sınırları, çağıranların aynı diff içinde taşınması ve geçici mimari istisna listesinin kapatılma ölçütü.
