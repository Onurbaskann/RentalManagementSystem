# Faz 2 Tahakkuk ve Katalog DTO dönüşüm planı

Ödeme ve Mağaza paketi `64d9bf9` ile tamamlandı. Bu pakette mevcut 38 imzanın **9’u** tek DTO’ya taşındı. Uygulama tabanı `64d9bf9`. Claude planı, Onur uygulamayı onayladı. Claude uygulama denetimi bekleniyor.

| Adım | Application arayüzü | Dönüşüm | Kalan geçici kayıt |
|---|---|---:|---:|
| A · Yeniden üretim önizlemesi | `IChargeGenerationService` | 1 | 37 |
| B · Borç tipi | `IChargeTypeService` | 4 | 33 |
| C · Belge tipi | `IDocumentTypeService` | 4 | 29 |

## DTO eşlemeleri

| Mevcut imza | Önerilen DTO |
|---|---|
| `IChargeGenerationService.GetRegenerationPreviewAsync(int leaseId, DateTime startDate)` | Mevcut `GetRegenerationPreviewInput(int LeaseId, DateTime StartDate)` |
| `IChargeTypeService.GetByIdAsync(int id)` | `GetChargeTypeByIdInput(int ChargeTypeId)` |
| `IChargeTypeService.UpdateAsync(int id, EditInput input)` | `ChargeType.EditInput(int ChargeTypeId, string Name, ChargeTypeBehavior Behavior, int SortOrder, bool IsActive)` |
| `IChargeTypeService.ToggleStatusAsync(int id)` | `ToggleChargeTypeStatusInput(int ChargeTypeId)` |
| `IChargeTypeService.ChangeSortOrderAsync(int id, int newSortOrder)` | `ChangeChargeTypeSortOrderInput(int ChargeTypeId, int NewSortOrder)` |
| `IDocumentTypeService.GetByIdAsync(int id)` | `GetDocumentTypeByIdInput(int DocumentTypeId)` |
| `IDocumentTypeService.UpdateAsync(int id, EditInput input)` | `DocumentType.EditInput` başına `int DocumentTypeId` ekle, mevcut alanların tip ve sırasını koru |
| `IDocumentTypeService.ToggleStatusAsync(int id)` | `ToggleDocumentTypeStatusInput(int DocumentTypeId)` |
| `IDocumentTypeService.DeleteAsync(int id)` | `DeleteDocumentTypeInput(int DocumentTypeId)` |

Borç ve belge tipi için mevcut `KiraTakip.Models.Dtos.ChargeType` ve `KiraTakip.Models.Dtos.DocumentType` namespace’lerini kullan. İki `EditInput` zaten Application servisi için oluşturuluyor. Controller’ın doğruladığı route kimliği DTO’ya taşınır. MVC action imzaları, form modelleri, binding ve policy’ler korunur.

## Uygulama ve kabul ölçütleri

### A · Tahakkuk yeniden üretim önizlemesi

- `LeaseService`, kapsam kontrolünden sonra elindeki `GetRegenerationPreviewInput` nesnesini doğrudan geçirir. `LeaseApprovalServiceTests` içindeki `FailingChargeGenerationService` aynı nesneyi iç servise iletir. `LeaseController` zaten bu DTO’yu kullanıyor. [Kapsam kontrolü ve çağrı](../src/KiraTakip.Application/Services/Leases/LeaseService.cs#L687)
- Önizleme ay başlangıcına normalizasyonu, tahakkuk sınıflandırmasını, tarife ve mağaza mesajlarını, okuma davranışını korur. Sözleşme kapsamı `LeaseService`’te doğrulanır. İç çağrı mevcut okuyucusuz ve locksuz davranışını sürdürür. `RegenerateAsync` yazma akışı kendi DTO’suyla devam eder.
- `RegenerationEngineTests`, `F3AcceptanceTests`, `LeaseLifecyclePreviewWebTests`, `LeaseApprovalServiceTests` ve `PermissionScopeArchitectureTests` ile kontrol et. Kapsam dışı erişim, korunan tahakkuklar ve birden çok alan için önizleme senaryoları mevcut regresyon kapsamına dahildir.

### B · Borç tipi

- `AdminChargeTypeController` okuma, güncelleme, durum ve sıra çağrılarını taşır. Sıra değişikliğinin bulunamayan kayıtta sessiz dönüşü ve mevcut `SortOrder` doğrulaması korunur. `Name` ve `SortOrder` ModelState alanları mevcut yazımlarıyla kalır. [Borç tipi servisi](../src/KiraTakip.Application/Services/Charges/ChargeTypeService.cs#L60)
- Sistem kaydı koruması, kullanılan tipte davranış kilidi ve aktif rezervasyon kuralı kontrolü korunur. Çevrimiçi ödeme açıkken aktifleştirmeden önce kullanılabilir genel yönlendirme kontrolü aynı repository çağrısıyla sürer. Durum güncellemesindeki geri dönüş değeri ve controller’ın 404/redirect akışı korunur.
- `ChargeTypeDefaultRoutingTests`, `ParameterInputRulesServiceTests` ve `ParameterInputRulesArchitectureTests` çalışır. Rotaların korunduğunu ve `SpaceControllerTabRedirectTests`/`SpaceRateBindingTests` içindeki `IChargeTypeService` proxy’lerinin kullandığı metotları doğrula.

### C · Belge tipi

- `AdminDocumentTypeController` okuma, güncelleme, pasifleştirme ve silme çağrılarını taşır. Sistem tipinin hedef entity ve durum kuralları, sistem tipi silme yasağı ve soft-delete davranışı korunur. Mevcut `Name`, `Description`, `AllowedExtensions`, `MaxSizeMb` ve `SortOrder` hata alanlarını ve kodlarını başlangıçla karşılaştır. [Belge tipi servisi](../src/KiraTakip.Application/Services/Documents/DocumentTypeService.cs#L64)
- `DocumentTypeLifecyclePolicyTests`, `ParameterInputRulesServiceTests`, `ParameterInputRulesArchitectureTests` ve `DocumentAccessTests` çalışır. En az bir servis veya controller testi doğru belge tipi kimliğinin DTO ile iletildiğini ve durum veya silme davranışının korunduğunu doğrulamalı. Mevcut kapsam bunu göstermiyorsa hedefli bir regresyon ekle.

## Paket kapanışı

1. Derleyiciyle çağıranları bul ve `DispatchProxy`, interceptor ile reflection kullanımlarını ayrıca tara. Application arayüzü, implementasyon, çağıran ve test fake’i aynı adımda taşınır. Repository imzaları korunur.
2. Her adımda mevcut alan anahtarlarını, UoW, transaction, audit ve lock davranışını başlangıçla karşılaştır. Web route, action, policy ve antiforgery attribute’larını kaynakta karşılaştır. Geçici listeden yalnız ilgili adımın imzalarını çıkar. Mimari test ihlallerle listeyi iki yönde eşleştirmeli. [Geçici liste](../tests/KiraTakip.Tests/Architecture/LegacyServiceInputSignatures.txt)
3. Her adımda çözümü derle ve `ServiceInputArchitectureTests` ile adımın kabul testlerini çalıştır. Kapanışta DI, proxy ve audit kontrollerini ekle. DB’li testlerde proje guard’ı üzerinden `DBTeknoPark_Test` kullan. Sonuçlara geçen/düşen sayılarını, kullanılan filtreleri ve geçici listenin 38’den 29’a indiğinin kanıtını ekle.

## Claude plan denetimi (2026-12-14) · ONAY

Dokuz imza geçici listede birebir var (38 kayıt). Mevcut DTO’lar (`GetRegenerationPreviewInput`, iki `EditInput`), çağıranlar (iki admin controller, `LeaseService`, `FailingChargeGenerationService`, `ChargeTypeDefaultRoutingTests`, `ParameterInputRulesServiceTests`) ve adı geçen tüm test sınıfları kaynakta doğrulandı. `SpaceController` `IChargeTypeService` alıyor ama bu metotları çağırmıyor; stub’lar `DispatchProxy` olduğu için etkilenmez. Tek öneri: C’deki “kimliğin DTO ile iletildiğini gösteren test” şartı B için de geçerli olsun (`AdminChargeTypeController` güncelleme ve sıra değişikliği), Ödeme paketindeki `AdminStoreController` testi gibi.

Sonraki paket Raporlama ve Ana Sayfa’daki 8 imzayı kapsıyor. [Faz 2 paket sırası](refactor-kod-standardi-faz2-odeme.md#kalan-faz-2-paketleri)

## Uygulama doğrulaması

Her adımda `dotnet build KiraTakip.slnx --no-restore -m:1 -v:q` tamamlandı. Test filtreleri aşağıdaki sınıflar için `FullyQualifiedName~<sınıf>` ifadelerinin `|` ile birleştirilmesiyle çalıştırıldı. Entegrasyon testlerinde `DBTeknoPark_Test` guard’ı kullanıldı.

| Adım | Geçen | Düşen | Test filtresindeki sınıflar |
|---|---:|---:|---|
| A · Tahakkuk önizlemesi | 71 | 0 | `ServiceInputArchitectureTests`, `RegenerationEngineTests`, `F3AcceptanceTests`, `LeaseLifecyclePreviewWebTests`, `LeaseApprovalServiceTests`, `PermissionScopeArchitectureTests` |
| B · Borç tipi | 130 | 0 | `ServiceInputArchitectureTests`, `ChargeTypeDefaultRoutingTests`, `ParameterInputRulesServiceTests`, `ParameterInputRulesArchitectureTests`, `SpaceControllerTabRedirectTests`, `SpaceRateBindingTests`, `AdminChargeTypeControllerTests` |
| C · Belge tipi ve kapanış | 173 | 0 | `ServiceInputArchitectureTests`, `DocumentTypeLifecyclePolicyTests`, `ParameterInputRulesServiceTests`, `ParameterInputRulesArchitectureTests`, `DocumentAccessTests`, `DependencyInjectionArchitectureTests`, `TransactionalProxyResolutionTests`, `AuditArchitectureTests` |

- Geçici liste adımlarda **38 → 37 → 33 → 29** kayda indi. `64d9bf9` ile sıralı karşılaştırma yalnızca tablodaki dokuz imzanın çıkarıldığını gösterdi. `ServiceInputArchitectureTests` her aşamada servis imzaları ile gömülü listeyi iki yönde eşleştirdi.
- Servis gövdeleri `64d9bf9` ile karşılaştırıldı ve değişiklikler DTO imzası, alan okuma ve iletimle sınırlı kaldı. Bu karşılaştırma kapsam kontrolünün, önizleme ve sıra doğrulaması sırasının, hata alanları ile kodlarının, UoW, transaction, audit ve lock akışının korunduğunu doğruladı. Controller action imzaları, route, policy ve antiforgery attribute’ları başlangıç ile aynı. Repository dosyaları karşılaştırmada fark vermedi.
- Borç tipi testleri route kimliği ile güncelleme DTO’sunu ve yeni sıra değerini doğruladı. Belge tipi entegrasyon testi hedef kimliği ile yalnız ilgili kaydın soft-delete edildiğini doğruladı.
- **Claude uygulama denetimi (2026-12-14) · ONAY.** Dokuz imza plandaki DTO adlarıyla taşındı; servis gövdelerinde yalnız girdi okuma değişti, kapsam/sıra/hata alanı/UoW akışı aynı. Denetim önerisi (borç tipi controller kimlik testi) `AdminChargeTypeControllerTests` ile karşılandı. Geçici liste 29. Bağımsız hedefli koşu 345/345.
