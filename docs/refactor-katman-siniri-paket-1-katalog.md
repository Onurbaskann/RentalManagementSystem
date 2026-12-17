# Katman sınırı Paket 1 · Sistem katalog kayıtları

**Durum: Claude planı onayladı. Onur’un onayıyla uygulandı. Uygulama denetimi bekleniyor.** Taban `934d46a` (`alan-hiyerarsisi`). Kapsam, katman sınırı denetiminde bulunan iki katalog düzenleme kuralı ve iki Edit POST action’ı. [Onaylanan analiz](analiz-katman-siniri-ve-api-hazirligi.md#kritik-riskler-ve-sınırları)

## Kaynak ve önerilen davranış

| Kayıt | Bugünkü davranış | Uygulama kararı |
|---|---|---|
| Sistem borç tipi | Web gelen `Behavior` değerini kayıtlı değerle değiştiriyor. Servis, yalnız kullanım varsa değişikliği engelliyor ve yazarken DTO’daki değeri alıyor. [AdminChargeTypeController.cs:74](../src/KiraTakip.Web/Controllers/AdminChargeTypeController.cs#L74) · [ChargeTypeService.cs:88](../src/KiraTakip.Application/Services/Charges/ChargeTypeService.cs#L88) | Servis etkin değeri `entity.IsSystem ? entity.Behavior : input.Behavior` olarak belirler. Hem kullanım guard’ı hem yazım etkin değeri kullanır. Sistem kaydında `Behavior` sabit kalır ve geçerli diğer alanlar kaydedilir. Kullanılan sistem dışı kayıtta mevcut `CHARGE_TYPE_BEHAVIOR_CHANGE_FORBIDDEN` sonucu korunur. |
| Sistem belge tipi | Web `TargetEntity` değerini değiştiriyor. Servis zaten `DocumentTypeLifecyclePolicy.ResolveTargetEntity` ile kayıtlı hedefi koruyor. [AdminDocumentTypeController.cs:81](../src/KiraTakip.Web/Controllers/AdminDocumentTypeController.cs#L81) · [DocumentTypeService.cs:89](../src/KiraTakip.Application/Services/Documents/DocumentTypeService.cs#L89) | Mevcut servis policy’sini kullan. Web’de yazıma giden değeri değiştiren tekrarı kaldır. Sistem dışı kayıtta seçilen hedef kaydedilir. |

Sessiz sabitleme mevcut MVC davranışını korur. Her iki kuralda karar sunucudan yüklenen `IsSystem` ile verilir. Arayüz ve tek DTO imzaları korunur. Borç tipinde `Code`, pasife alma, aktif rezervasyon kuralı ve varsayılan mağaza guard’ları mevcut davranışını sürdürür. Belge tipinde mevcut aktiflik, kod ve girdi kuralları korunur.

## Uygulama adımları

1. `ChargeTypeService.UpdateAsync` içinde etkin `Behavior` değerini kullanım guard’ından önce belirle. `IsChargeTypeUsedAsync` yalnız etkin değer değiştiğinde çalışsın. Mevcut hata sırasını ve `SaveChangesAsync` yolunu koru. [ChargeTypeService.cs:61](../src/KiraTakip.Application/Services/Charges/ChargeTypeService.cs#L61)
2. İki Edit POST action’ında geçerli `ModelState` ile bind edilen enum değerini DTO’ya aktar ve `UpdateAsync` çağır. Çağrıdan önce kayıt okuma. Kayıp borç tipini ve kayıp veya silinmiş belge tipini servis `Guard.NotFound` ile belirler. Controller yalnız `ErrorType.NotFound` sonucunu HTTP `404` olarak eşler. Bunun için iki Edit action’ında bu türe filtreli bir `BusinessException` catch’i kullan. Genel filtre `Accept: text/html` isteklerinde yönlendirme yaptığı için mevcut `404` sözleşmesini tek başına karşılamaz. Diğer hata türleri mevcut akışlarında kalır. `id != model.Id` için mevcut `400`, GET ve başarılı redirect korunur. [ChargeTypeService.cs:64](../src/KiraTakip.Application/Services/Charges/ChargeTypeService.cs#L64) · [DocumentTypeService.cs:69](../src/KiraTakip.Application/Services/Documents/DocumentTypeService.cs#L69) · [BusinessRuleExceptionFilter.cs:41](../src/KiraTakip.Web/Filters/BusinessRuleExceptionFilter.cs#L41)
   - POST yalnız iki form dönüşü dalında kayıt okur. `ModelState` geçersizse formu çizmeden önce, `BusinessValidationException` geldiğinde alan hatasını ekleyip formu yeniden çizmeden önce. Görüntülenecek kayıt yoksa veya belge tipi silinmişse `404` dön. Bu okuma form modelinde `IsSystem` ve sistem kaydının kilitli enum değerini doldurmak içindir.
   - Yeniden çizimde `IsSystem` ile kilitli `Behavior` veya `TargetEntity` alanının ModelState’teki attempted value’sini temizle ve alan hata mesajlarını koru. Hidden input ile devre dışı seçim kayıtlı değerleri göstersin. [Borç tipi Edit.cshtml](../src/KiraTakip.Web/Views/AdminChargeType/Edit.cshtml) · [Belge tipi Edit.cshtml](../src/KiraTakip.Web/Views/AdminDocumentType/Edit.cshtml)
3. `DocumentTypeService` içindeki mevcut policy’yi yeniden kullan. Koruma servis seviyesinde doğrulandığı sürece bu dosyada kod değişikliği gerekmiyor. [DocumentTypeLifecyclePolicy.cs](../src/KiraTakip.Domain/Documents/DocumentTypeLifecyclePolicy.cs)

## Kabul ve geri dönüş

| Kontrol | Beklenen sonuç |
|---|---|
| Sistem borç tipi, farklı geçerli `Behavior`, kullanım var/yok | Doğrudan servis çağrısıyla ikisinde de eski değer ve `Code` kalır, geçerli ad/sıra değişikliği kaydedilir. |
| Sistem dışı borç tipi, farklı `Behavior` | Kullanılan tip mevcut conflict koduyla reddedilir ve yazılmaz. Kullanılmayan tipte yeni değer kaydedilir. |
| Belge tipi | Sistem kaydında `TargetEntity` korunur ve geçerli diğer alanlar kaydedilir. Sistem dışı kayıtta hedef değişir. |
| Edit POST çağrı sırası | İki controller için recording fake, geçerli POST’ta bind edilen değerin `UpdateAsync` ile iletildiğini ve `GetByIdAsync` çağrısı yapılmadığını doğrular. Servis testleri kayıp borç tipi ile kayıp veya silinmiş belge tipi için `BusinessException.ErrorType == NotFound` bekler. MVC testi, bu servis sonucunu HTML POST’ta `404` olarak doğrular. |
| MVC form dönüşü | Geçersiz `ModelState` dalında yazma çağrısı yoktur. Servis alan hatası dalında kayıt yalnız `UpdateAsync` başarısız olduktan sonra okunur. İki dalda da form kaydı yoksa `404` döner. Sistem kaydında istemcinin gönderdiği `IsSystem=false` ve farklı enum değeri çizimi değiştirmez, form hata mesajlarını korur. Bozuk route `400`, başarılı POST mevcut redirect. |

Var olan `ChargeTypeDefaultRoutingTests`, `AdminChargeTypeControllerTests` ve `DocumentTypeLifecyclePolicyTests` kapsamına bu regresyonları ekle veya ilgili komşu test sınıfına yerleştir. `ServiceInputArchitectureTests` ile imzaların korunduğunu doğrula. Hedefli koşudan sonra tam test paketi. SQL kullanan testlerde proje DB guard’ı geçerli. Migration ve deployment adımı gerekmiyor. Geri dönüşte Paket 1 servis, iki controller ve regresyon değişikliklerini birlikte geri al.

## Plan revizyonu · 2026-12-16

- **Ş1** · İki Edit POST’un yazma yolundaki ön okuma kaldırılacak. Varlık kararı serviste, `404` eşlemesi controller’da. Formu yeniden çizmek için iki dalda okuma yapılacak. Çağrı sırası, servis hata türü ve MVC `404` ayrı kabul ölçütleri. Toggle, sıralama ve silme POST’ları bu paketin kapsamı dışında. [AdminChargeTypeController.cs:70](../src/KiraTakip.Web/Controllers/AdminChargeTypeController.cs#L70) · [AdminDocumentTypeController.cs:77](../src/KiraTakip.Web/Controllers/AdminDocumentTypeController.cs#L77)
- **N1** · Kilitli enum alanıyla birlikte `IsSystem` attempted value’si de temizlenecek. [AdminChargeType/Edit.cshtml:24](../src/KiraTakip.Web/Views/AdminChargeType/Edit.cshtml#L24) · [AdminDocumentType/Edit.cshtml:28](../src/KiraTakip.Web/Views/AdminDocumentType/Edit.cshtml#L28)

## Uygulama doğrulaması · 2026-12-17

| Dosya | Değişiklik |
|---|---|
| [ChargeTypeService.cs](../src/KiraTakip.Application/Services/Charges/ChargeTypeService.cs#L61) | Sistem tipi için kayıtlı `Behavior` kullanılıyor. Kullanım guard’ı ve yazım aynı değeri kullanıyor. Hata sırası korundu. |
| [AdminChargeTypeController.cs](../src/KiraTakip.Web/Controllers/AdminChargeTypeController.cs#L70) · [AdminDocumentTypeController.cs](../src/KiraTakip.Web/Controllers/AdminDocumentTypeController.cs#L77) | Edit POST yazma öncesi kayıt okumuyor. Yalnız servis `NotFound` hatası `404` olarak eşleniyor. Geçersiz form ve servis alan hatası dönüşünde kayıt okunuyor. `SetModelValue` kayıtlı `IsSystem` ve kilitli enum değerlerini yansıtırken alan hatalarını koruyor. |
| [ParameterInputRulesServiceTests.cs](../tests/KiraTakip.Tests/Integration/Parameters/ParameterInputRulesServiceTests.cs#L287) | Kullanılan ve kullanılmayan sistem ve sistem dışı borç tipleri, belge tipi hedefi ve eksik/silinmiş kayıt hata türü doğrulandı. |
| [AdminChargeTypeControllerTests.cs](../tests/KiraTakip.Tests/Unit/Parameters/AdminChargeTypeControllerTests.cs) · [AdminDocumentTypeControllerTests.cs](../tests/KiraTakip.Tests/Unit/Parameters/AdminDocumentTypeControllerTests.cs) | DTO ve çağrı sırası, route `400`, HTML `404`, conflict’in yayılması ve iki yeniden çizim dalı doğrulandı. |

- Hedefli testler **99/99 geçti**. Filtre `AdminChargeTypeControllerTests`, `AdminDocumentTypeControllerTests`, `ParameterInputRulesServiceTests`, `ChargeTypeDefaultRoutingTests`, `DocumentTypeLifecyclePolicyTests` ve `ServiceInputArchitectureTests` sınıflarını kapsadı.
- Sandbox içindeki tam koşu **2.983/3.030**. Başarısız 47 senaryo arasında 39 SQL deadlock, 7 Windows Event Log erişim hatası ve sözleşme yarış testinde bir `Lease.DraftNotFound` / `Lease.ConcurrencyConflict` farkı var. Paket 1 için eklenen regresyonların tamamı tam koşuda da geçti. `SpaceRateBindingTests` sandbox dışındaki ayrı tekrarda **1/1** geçti.
- Sandbox dışındaki ikinci tam koşu Onur’un talebiyle iptal edildi. Bu koşunun nihai test sayısı yok. Claude uygulama denetimi için hedefli sonuç ve tamamlanan ilk tam koşunun TRX kaydı (`%TEMP%/kiratakip-codex-denetim/paket1-test-sonuclari/paket1-full-verification.trx`) kullanılabilir.
- SQL kullanan testler `DBTeknoPark_Test` kontrolünden geçti. Belge tipi servisi, `Code` davranışı ve diğer POST girişleri kapsam dışında kaldı. Commit oluşturulmadı.
