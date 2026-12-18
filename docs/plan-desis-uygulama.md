# DESİS genişletme — Uygulama planı

> Kararların kaynağı: `docs/plan-desis-genisletme.md` (T, A, H, S, G, B, Y, U kodları). Bu dosya yalnız **nasıl ve hangi sırayla** yapılacağını tutar; bir madde kararla çelişirse karar dosyası geçerlidir.
> Durum: **Onaylandı (Onur, 2026-12-17); uygulama dalgalar halinde sürüyor.** Kararlar U1–U7 dahil işlendi.
> Satır numaraları 2026-12-17 okumasından; çalışma ağacında commit edilmemiş değişiklikler olduğundan her paket başında Grep ile yeniden doğrulanır.

## Genel kurallar

1. **Teknopark değişmez.** Her yeni alanın varsayılanı bugünkü davranışı verir: `TenantType = Tuzel`, `BillingPeriod = 1` (takvim ayı, ÷30 kıst), `IsTufeIncreaseEnabled = false`, belge türü `Hepsi`. Her pakette mevcut testler değiştirilmeden geçmelidir; değişmesi gereken test pakette gerekçesiyle yazılır.
2. **Paket = tek iş, tek doğrulama; dalga = tek commit (Onur, 2026-12-17, yalnız bu iş için).** Birbirinin dosyasına dokunmayan paketler aynı dalgada paralel yapılır (dalga tablosu "Sıra özeti"nde). Her paketin hedefli testleri ayrı koşulur ve ayrı denetlenir. Dalgalarda yalnız hedefli testler koşulur; tam test paketi tüm dalgalar bittikten sonra bir kez koşulur (Onur, 2026-12-17, hız için). Dalga sonunda Claude dalga başına bir commit atar (Onur'a sormadan, mesajda `Co-Authored-By` satırı olmadan). Bir dalga bitmeden sonraki başlamaz.
3. **Proje kuralları** (`CLAUDE.md`): her yeni POST endpoint'e kendi 3. seviye izni; controller yalnız iletir; Application servis metodu tek Input DTO; kapsam serviste (`IPermissionScopeReader`); zaman `IBusinessClock`; entity view/DTO'ya çıkmaz; formdaki kural serviste de zorunlu.
4. **Migration:** geliştirmede yalnız `DBTeknoPark_Test`'e uygulanır (`dotnet ef database update …`); tek istisna Y1: D1 sonrası runbook'ta boş `DBMulkYonetim_Test`. Canlı `DBTeknoPark` için `dotnet ef migrations script` çıktısını Onur çalıştırır. Her migration canlıdaki gerçek veriyi korur (varsayılan değerli kolon, veri devri migration'ı).
5. **Akış (orchestration; Onur, 2026-12-17, yalnız bu iş için):** okuma ve yazma ajanı sayısında sınır yoktur. Her paket bir yazma ajanı (sonnet) + ayrı opus denetçi, en fazla 2 düzeltme turu. Aynı dosyaya dokunan paketler aynı dalgaya konmaz; dalga başında paketlerin dosya listesi Grep ile çıkarılıp çakışma kontrol edilir, çakışan paket sonraki dalgaya kayar. Yazma ajanları `dotnet` komutu çalıştırmaz (ortak `obj` kilidi ve ortak test DB'si); derleme, `migrations add` (sırayla, tek tek), `database update` (`DBTeknoPark_Test`) ve testleri ana oturum dalga sonunda koşar, hataları ilgili yazma ajanına iletir.
6. **Ön koşul (P0):** Aynı dalda süren kod standardı Faz 2 "Davet ve Parola" paketi bitirilip commit edilir; çalışma ağacı temiz olmalı. `LegacyServiceInputSignatures.txt` içinde `ITenantService.DeleteAsync(System.Int32)` kaydı duruyor; K5 bu servise dokunduğundan sıra çakışması olmasın.

## Sıra özeti

| Grup | Paketler | Bağımlılık |
|---|---|---|
| O — Ortak altyapı | O1 ondalık ayrıştırıcı, O2 Oranlar tablosu, O3 KDV varsayılanı | O3 → O2 |
| K — Kiracı (Faz 1) | K1 … K7 | K5 → K1, K2; K6 → K4, K5 |
| S — Sözleşme ve tahakkuk (Faz 3) | S1 … S8 | S2 → S1; S3 → S2; S4 → S3; S6 → S3; S7 → S6; S8 → S4 + O2 |
| D — DESİS aktarım aracı (Faz 2/4/5/6) | D1 … D6 | Tüm O, K, S paketleri bitmiş olmalı (YR3) |
| R — Çalıştırma | Runbook | D6 |

O ve K grupları birbirinden bağımsızdır; S grubu K'dan bağımsızdır, S8 O2'yi bekler. K2, K1'in `TenantType` enum'una ihtiyaç duyar (K2 → K1).

**Dalgalar (aynı satırdakiler paralel; Onur, 2026-12-17):**

| Dalga | Paketler | Migration sırası |
|---|---|---|
| 1 | O1, O2, K1, S1 | O2 → K1 → S1 |
| 2 | O3, K2, K3, S2 | — |
| 3 | K4, S3 | K4 |
| 4 | K5, S4, S6 | K5 |
| 5 | K6, S5, S7 | S5 (gerekirse) |
| 6 | K7, S8 | S8 (gerekirse) |
| 7 | D1, D2, D3 | — |
| 8 | D4, D6 | — |
| 9 | D5 | — |

---

## O — Ortak altyapı

### O1 — Esnek ondalık ayrıştırıcının ortaklaştırılması (A5, AR12)
- `src/KiraTakip.Web/ModelBinding/InvariantDecimalModelBinder.cs:48` `TryParseFlexibleDecimal` Domain'e taşınır: yeni `src/KiraTakip.Domain/Common/FlexibleDecimalParser.cs` (son virgül/nokta ondalık ayracı). Binder bunu çağırır.
- `src/KiraTakip.Application/Services/Spaces/SpaceAttributeService.cs:~144-150` `Normalize` Number dalı ortak ayrıştırıcıyı kullanır; kayıt biçimi invariant (`12.5`) kalır.
- Gösterim tr-TR: `Views/Space/Edit.cshtml:~118`, `Views/Space/Tree.cshtml:~437-442`.
- Migration yok.
- Testler: `Unit/Common/InvariantDecimalParsingTests.cs` yeni yere uyarlanır; yeni `Unit/Spaces/SpaceAttributeNormalizeTests.cs`: "12,5"→12.5, "12.5", "1.234,56"→1234.56, "1,234.56", geçersiz metin reddi.
- Kabul: "12,5" girilen özellik 12.5 kaydedilir, ekranda "12,5" görünür; mevcut değerler değişmez.

### O2 — Oranlar tablosu ve yönetim ekranı (S10, S30, U1, U4)
- Domain: `ReferenceRate` entity (tablo `Oranlar`): `Id`, `RateType` (enum `ReferenceRateType { Kdv = 1, TufeOrtalama12 = 2 }`), `Year` (int?), `Month` (int?), `Value` (decimal(9,4)), audit alanları. Tasarım kararı (ana oturum): KDV tek satır (Year/Month null); TÜFE yıl+ay başına tek satır.
- Migration: tablo + `HasComment`; tekil indeks `(RateType, Year, Month)`; KDV için filtreli tekil indeks (tek kayıt); CHECK: KDV'de Year/Month null ve 0 ≤ Value ≤ 100, TÜFE'de Year/Month dolu ve 1 ≤ Month ≤ 12. Migration KDV %20 kaydını ekler (U5); kayıt silinirse alanlar boş gelir (U4).
- Application: `IReferenceRateService` (Get/List/Save/Delete; tek Input DTO; `GetKdvRateAsync`, `GetTufeRateAsync(year, month)`), repository.
- İzinler (`src/KiraTakip.Application/Authorization/PermissionCatalog.cs`, "Parametreler" grubu, varsayılan admin listesi ~397-416): modül görüntüleme + `Internal.ReferenceRate.Save`, `Internal.ReferenceRate.Delete`. Seed izin listesi güncellenir.
- Web: `AdminReferenceRateController` (`AdminRateController` adı dolu) — Index (tür filtresi), tek Form (Save), Delete; kenar çubuğu girişi.
- Testler: `SidebarArchitectureTests`, `Unit/Authorization/PermissionTests`, kontrolcü/servis mimari testleri güncellenir; yeni servis testleri (KDV tek kayıt, TÜFE ay tekilliği, CHECK ihlalleri, izin).
- Kabul: yönetici KDV ve aylık TÜFE oranlarını girip düzeltebilir; aynı ay iki kez girilemez.

### O3 — KDV varsayılanı Oranlar'dan (S30, S30a, U4)
- `src/KiraTakip.Domain/Financial/VatPolicy.cs:12` `DefaultRate` sabiti kaldırılır. Kullanan yerlerin tamamı (Grep, denetimde doğrulandı): `RateScheduleService.cs:69` (genel tarife formu varsayılanı), `RateScheduleService.cs:188` (`CreateYearAsync`, DB'ye doğrudan KdvRate yazar), `ReservationRateOverrideViewModel.cs:14` (rezervasyon), `Views/Space/Tree.cshtml:859` (alan tarifesi JS `fill()`).
- Sözleşme formunda ayrı KDV alanı yok; sözleşmenin KDV'si onayda dondurulan tarifeden gelir. Bu yüzden S30'daki "sözleşme formu varsayılanı" alan/genel tarife varsayılanıyla karşılanır, ayrı kod gerekmez.
- `CreateYearAsync` (:188) Oranlar KDV kaydını kullanır; kayıt yoksa "Oranlar'da KDV tanımlı değil" ile reddeder (U5).
- Alan tarifesi öncelik (S30a): aynı kategori + borç türü hücresinde üst alan tarifesinin KDV'si (`cell.own || cell.parent`, Tree.cshtml:~857) → yoksa Oranlar KDV → yoksa boş.
- Varsayılan değer servisten gelir (`SpaceRateService`/`ISpaceRateQuery`), ViewModel'e taşınır (`SpaceViewModels.cs:58`, `SpaceRateFormViewModel`); controller yalnız iletir.
- `SpaceRateService.SaveAsync` (`:52-96`) değişmez: KDV zorunlu, 0 dahil elle girilebilir.
- Testler: `Unit/Financial/VatPolicyTests.cs` güncellenir; yeni öncelik testleri (üst alan var / yok + Oranlar var / ikisi yok → boş); genel tarife, `CreateYearAsync` ve rezervasyon varsayılanı testleri.
- Kabul: Oranlar'da KDV 20 iken yeni alan tarifesi, genel tarife ve rezervasyon formu 20 getirir; kayıt silinince boş gelir; kullanıcı 0 girebilir.

---

## K — Kiracı (Faz 1)

### K1 — Kiracı türü alanı (T1, T4, T5)
- Yeni enum `TenantType { Tuzel = 1, Gercek = 2 }` (`Domain/Models/Enums`), `Tenant.Type` varsayılan `Tuzel`.
- `TenantConfiguration.cs`: `IsRequired`, `HasComment` (`EnumComment` deseni).
- Migration: `Kiracilar.KiraciTuru int NOT NULL DEFAULT 1` (mevcut tüm kayıtlar Tüzel, T1). Benzersiz indeksler değişmez.
- `TenantListItemDto`, `TenantDetailsDto`, `TenantRepository` projeksiyonları `Type` taşır.
- Testler: yeni şema testi; mevcut `new Tenant` testleri değişmeden geçer.

### K2 — Türe göre kurallar (T2, T3, T6–T10, T27)
- `src/KiraTakip.Domain/Tenants/TenantInputRules.cs` (:8-20): `IsTckn` (11 hane, ilk hane ≠ 0, algoritma), türe göre kimlik no kuralı, türe göre zorunlu alan kuralı; VKN'ye algoritma eklenmez (T8).
- `TenantInputGuards.EnsureFields` türü alır; gerçek kişide vergi dairesi isteğe bağlı; mesajlar türe göre.
- `TenantFormViewModelValidator` aynı Domain kuralını çağırır.
- `TenantService`: gerçek kişide `TradeRegistryNo`, `MersisNo` sunucuda `null` (T10); benzersizlik mesajları (:87, :148, :227) türe göre.
- Testler: `TenantInputRulesTests`, `TenantInputRulesServiceTests`, `TenantIdentityInputRulesArchitectureTests` güncellenir; yeni: TCKN algoritması, türe göre zorunluluk, temizleme, tür değişiminde yeniden doğrulama (T11).

### K3 — Audit maskesinin kaldırılması (T23, T23a, T23b)
- `Tenant.cs` `[AuditMask]` (:25, :35, :39) kalkar; `AuditSaveChangesInterceptor.cs` `InheritedMasks` (:31-36), maske uygulaması (:210-224), `IMaskingService` bağımlılığı (:16, :38) kalkar.
- Silinir: `MaskingService.cs`, `IMaskingService.cs`, `ApplicationModule` kaydı, `AuditAttributes.cs` içindeki `AuditMask`/`MaskType` (başka kullanan yoksa — Grep ile doğrulanır).
- Testler: `UtilityServiceTests.cs:75-93` silinir; `DependencyInjectionArchitectureTests`, `AuditTransactionIntegrationTests` kontrol; yeni: TCKN/VKN audit'e açık yazılır.

### K4 — Belge türünde "uygulanacak kiracı türü" (T14, T14a)
- `DocumentType.ApplicableTenantType` (enum `Hepsi = 0, Tuzel, Gercek`, varsayılan Hepsi); `DocumentTypeConfiguration`.
- Migration: `BelgeTurleri` kolonu `int NOT NULL DEFAULT 0`.
- DTO: `DocumentTypeDtos.cs`, `DocumentDtos.cs:23` `GetDocumentTypesInput` (`TenantType?` filtresi); `IDocumentTypeRepository.GetForTargetAsync`, `DocumentService.cs:171` süzer.
- `DocumentTypeInputRules`: hedef Kiracı değilse değer Hepsi olmak zorunda (T14a).
- `AdminDocumentTypeController` + form VM + validator + view: seçim yalnız hedef Kiracı iken görünür.
- `TenantService.EnsureRequiredDocumentsAsync` (:264-279) kiracının türüyle çağrılır.
- Testler: `DocumentInputRulesServiceTests`, `ParameterInputRulesServiceTests`; yeni: türe göre zorunlu belge, yönetim kuralı.

### K5 — Tek `SaveAsync` ve `Save` izni (T17a, T17a-1, T17a-2, T11, T12)
- Önce T5 ve T17a-1 keşif sorguları `DBTeknoPark_Test`'te salt okuma ile koşulur (türü belirsiz kayıt yok mu; `Create`/`Edit` izinlerinden yalnız birine sahip rol/kullanıcı sayısı); sonuç pakete yazılır.
- `ITenantService`: `CreateAsync` + `UpdateAsync` → `SaveAsync(SaveTenantInput)`; `TenantId` doluysa düzenleme (kapsamlı okuma korunur), boşsa oluşturma (global erişim kontrolü `TenantService.cs:63` korunur). Belge ve davet yalnız oluşturma dalında. Tür serbest değişir (T11), ayrı izin yok (T12).
- İlk yetkili daveti izni `Internal.Tenant.InviteInitialRepresentative` (`PermissionCatalog.cs:67`, `TenantService.cs:69`) oluşturma dalında korunur. Bugün DTO bayrağıyla taşınıyor (`TenantQueryDtos.cs:25` `CanInviteInitialRepresentative`); `SaveTenantInput` bu bayrağı taşımaz, servis izni Application'daki izin okuma arayüzünden okur (CLAUDE.md: istek bağlamı DTO'ya konmaz).
- DTO: `CreateTenantInput` + `UpdateTenantInput` → `SaveTenantInput` (`TenantQueryDtos.cs`).
- İzin: `PermissionCatalog.cs:64-65, 400` `Internal.Tenant.Create`/`Edit` → `Internal.Tenant.Save`; `SeedDataService.cs:3115-3117`; `DocumentAccessPolicy.cs:37`; `_Sidebar.cshtml:249`; `Tenant/Details.cshtml:9`; rol ekranında tek "Kaydet"; yardım sayfalarındaki Create/Edit bağlantıları `Form`'a çevrilir (T17a-2).
- Veri migration'ı (`RenameEndpointPermissions` deseni): rolde veya kullanıcıda `Create` ya da `Edit` olanlara `Save` verilir, eski kayıtlar silinir (T17a-2).
- `TenantController`: `GET Form`, `GET Form/{id}`, `POST Save`; eşleme tek yerde (bugün :159-173 ve :235-267 kopyaları).
- Excel aracı uyumu: `ServiceImporter.cs:230-248`, `ServiceInputMapper` `SaveAsync`'e geçer, tür açıkça Tüzel.
- `LegacyServiceInputSignatures.txt` ve `ServiceInputArchitectureTests` güncellenir.
- Testler: `TenantArchitectureTests` (:131, :472), `ServiceInputMapperTests`, `CurrentUserPermissionContextTests` (:108, :230, :253-257), `DocumentAccessTests:27`; yeni: iki dal, kapsam dışı Id reddi, global erişimsiz oluşturma reddi, izin devri migration'ı.

### K6 — Tek form ekranı (T17, T17b, T17c, T20, T14 ekranı)
- `Views/Tenant/Create.cshtml` + `Edit.cshtml` → `Form.cshtml` + `_Form.cshtml` (örnek `AdminSpaceType/_Form`); "Yeni Kiracı" düğmesi `Save` izni + global erişimle görünür (servis kuralının aynısı).
- Formun üstünde tür seçimi; alanlar ve etiketler türe göre; belge listesi türe göre süzülür (`TenantController.cs:64, 235-238` + JS); belge ve davet bölümleri yalnız yeni kayıtta.
- Gerçek kişide davet başlığı "Kiracı Kullanıcısı Daveti", ad ve e-posta formdan önceden dolar (T20).
- `TenantViewModels.cs` `Type` alanı, hata anahtarı listesi güncellenir.
- Kabul: aynı ekran oluşturma ve düzenlemede çalışır; tür değişince alanlar/etiketler anında değişir; sunucu formu atlayan isteği de reddeder.
- K4 denetim notu (2026-12-17): var olan kiracıya belge yüklemede (`DocumentService.UploadCoreAsync` ~202-214) belge türünün kiracı türüne uygunluğu serviste kontrol edilmiyor; K6'da detay ekranı listesi süzülürken servis reddi de eklenir (form kuralı serviste de).
- K2 denetim notu (2026-12-17): `TenantController` bugün `Type`'ı servise iletmiyor (Input DTO varsayılanı Tüzel). K6'da form → DTO eşlemesi `Type`'ı mutlaka taşımalı; yoksa gerçek kişi düzenlenince Tüzel'e döner.
- O3 denetim notu: alan tarifesi KDV önceliği (üst alan → Oranlar → boş) yalnız JS'te; K6/S7 sonrası elle kabul testiyle doğrulanır.

### K7 — Etiket ve metin taraması, araç adlandırma, spec uyarısı (T18, T19, T25, T24)
- Etiketler türe göre: `Tenant/Details`, `TenantProfile/Index`, `_KiraciSidebar`, `TenantPanel/Index`, `Tenant/Index.cshtml:55-58` (VKN/TCKN etiketi + tür rozeti).
- Genel "firma" metinleri "Kiracı": `TenantPanelController.cs:45`, `TenantUserService.cs:63,259`, `TenantFormViewModelValidator.cs:55,61`, `AccountController.cs:68`, `_LeaseForm.cshtml:32`, `_LeaseKindChoice.cshtml:29,45`, `Views/Help/Sections/*`; tam liste `grep -i firma`.
- T25: `ImportRules.cs:45` `ColTenantType`, `RowParser.cs:45,116` "tenantType" → "tenantCategory"; `ExcelAktarimTestData.cs:32,45`, `TenantAndParserTests`, `ServiceInputMapperTests`.
- T24: `docs/kiraci-sozlesme-finans-spec.md` başına tarihsel içerik uyarısı.
- Testler: metin içeren testler Grep ile bulunup güncellenir.

---

## S — Sözleşme ve tahakkuk (Faz 3)

### S1 — Şema, enum ve DTO taşıma (S1, S14, S21, S28)
- `Lease.cs`: `BillingPeriod` (enum `BillingPeriod { Monthly = 1, Quarterly = 3, Yearly = 12 }`, varsayılan 1), `IsTufeIncreaseEnabled` (false), `PerformanceBondAmount` (decimal?, S14).
- `LeaseConfiguration`: CHECK `IN (1,3,12)`, `HasComment`.
- Migration: üç kolon (varsayılanlı). `CK_SozlesmeTarifeler_GecerlilikAyBasi` **kalır** (S23).
- DTO/VM: `CreateLeaseDraftInput`, `UpdateLeaseDraftInput`, `ResubmitLeaseRevisionInput`, `LeaseDetailDto`, `LeaseReviewDtos`, `LeaseQueryDtos`, `LeaseRepository.cs:200,777` projeksiyonları; grup üyeleri sabit 1 (`LeaseGroupService.cs:700-724`). `LeaseService.ApplyApplicationChangesAsync` (:859+) ayrı parametreleri Input DTO'ya taşınır.
- Bu pakette davranış değişmez. Test: şema testi; tüm mevcut testler aynen.

### S2 — Dönem çekirdeği (S1, S3, S3a, S22, S26)
- Yeni `src/KiraTakip.Domain/Charges/BillingPeriodPolicy.cs`: çapalı dönem başları (başlangıç + k×N ay, ay sonu kırpılır, sabit çapa S22), dönem sonu = sonraki baş − 1 gün, tarihi kapsayan dönem başı, kıst = tutar × aktif gün ÷ dönemin gerçek gün sayısı (S3a).
- `ChargePeriodPolicy.cs:5-23`, `ChargeProrationPolicy.cs:7-21`: N=1 dalı bugünkü kodu aynen çağırır (takvim ayı, ÷30).
- Testler: yeni `Unit/Charges/BillingPeriodPolicyTests` — 16.08.2026 başlangıçlı 3 aylıkta dönem uzunlukları 92/92/89/92/92/92/90/92; 31.08 çapası → 30.11 → 28.02.2027 → 31.05; bitiş 31.12.2026 → son dönem 16.11–31.12 = 90.000 × 46/92 = 45.000,00; yıllık örnek. `ChargePeriodPolicyTests`, `ChargeProrationPolicyTests` değişmeden geçer.

### S3 — Tarife seçimi ve `EffectiveFrom` (S23)
- `LeaseRateSelectionPolicy.cs`: `SelectForMonth` (:41), `RegenerationWindows` (:87), `EffectiveMonthForExtension` (:77-80) N>1'de dönem başını alır; `EffectiveFrom ≤ dönem başı` karşılaştırması; N>1'de seçilen dönem başı, kapsayan ayın 1'ine eşlenerek `EffectiveFrom` ile karşılaştırılır.
- `SelectForMonth` çağıranları (denetimde doğrulandı): `ChargeGenerationService.cs:107,248`, `LeaseRateFreezeService.cs:239,287,437`, `FrozenRateAmountPolicy.MonthlyTotal`, `StatisticsService.cs:~87`. Ay başı hesabı yapan ve N>1'de dönem başına geçmesi gereken yerler: `LeaseApplicationRules.cs:536`, `LeaseRateFreezeService.cs:224,347`, `LeaseService.cs:668`. `EffectiveMonthForExtension` çağıranları: `LeaseService.cs:515`, `LeaseRateFreezeService.cs:389-390`, `LeaseGroupService.cs:400`.
- Testler: `LeaseRateSelectionPolicyTests:117,226` aynen; yeni: dönem başı 16.11 için seçim ve yeniden üretim penceresi.

### S4 — Üretim, yeniden üretim, fesih, uzatma (S5, S25, S26, S27, S29, U3)
- `ChargeGenerationService.cs:87-96` dönem döngüsü `BillingPeriodPolicy`'den; vade (`ChargeDueDatePolicy`) değişmez.
- Fesih (S5): `CancelFutureChargesAsync` (:418) fesih tarihini kapsayan dönem tam kalır, sonraki dönem başından iptal.
- Yeniden üretim (S27-b): `MonthStart` kullanımları (:233, :295, :376) N>1'de tarih dönem başı değilse `Guard` ile red; yuvarlama yok.
- Uzatma (S25): `LeaseApplicationRules.EnsureExtensionAllowedAsync` N>1'de yeni bitiş dönem sonu değilse red.
- Uzatmada son kıst dönem (S29, U3): kıst dönem iptal edilip tam dönem yeniden üretilir; kıst tahakkuk ödenmişse (Paid/PartiallyPaid) iptal edilmez, fark `ChargeSourceType.Manual` tahakkuku olarak açılır (KIRA, aynı dönem başı, açıklama "Uzatma farkı"). `exists` atlaması (:92-96) bu durum için değişir.
- `RecalculatePendingDueDatesAsync` (:378) doğrulamasız kalır; koruma `LeaseService`'te (S5 paketinde).
- Testler: `RegenerationEngineTests:205-228`, `LeaseExtensionTests`, `FrozenRateChargeGenerationTests` aynen; yeni `Integration/Charges/BillingPeriodChargeGenerationTests`: onay, uzatma (ödenmiş/ödenmemiş kıst), yeniden üretim (dönem başı / değil), fesih 10.11.2026 → 16.11 dönemi iptal.

### S5 — Doğrulama kuralları ve form (S4, S9b, S18, S20, S21, U2)
- `LeaseApplicationRules.ValidateApplicationDataAsync`: dönem ∈ {1,3,12}; N>1'de vade `PeriodStartOffset` + gün 1 sabit (S4); N>1'de kira dışı borç kalemi red (S18-b) — yalnız tahakkuk üretecek kararlar; DEPOZITO gibi kalemlerde "kesilmeyecek" (NotCharged) kararı serbesttir, yoksa onay planı (`LeaseRateFreezeService` `ValidateDecisions`) kilitlenir (Y13); grupta N=1 (S20); TÜFE işareti yalnız `EndDate > StartDate.AddYears(1).AddDays(-1)` (U2).
- `LeaseService.UpdateDueDateAsync` (:596-635): N>1'de Conflict. Yeni hata kodları `LeaseInputRules`/`LeaseInputGuards`.
- S21: dönem ve TÜFE işareti yalnız Draft ve RevisionRequested'da değişir. Teminat her durumda düzenlenir: aktif sözleşmeyi düzenleyen POST olmadığından yeni endpoint `POST Lease/UpdatePerformanceBond` → izin `Internal.Lease.UpdatePerformanceBond` (taslak/revizyonda form üzerinden de girilir).
- Form: `_LeaseForm.cshtml:105-123`, `_LeaseFormScripts.cshtml:42-59`, validator'lar, `LeaseReviewViewModels.cs`. TÜFE kutusu pasifken üzerine gelince neden yazar (S9b); tarih değişince anında güncellenir.
- Testler: her kural için servis testi (form atlanarak); teknopark formu: dönem seçimi varsayılan Aylık, TÜFE kutusu 01.01–31.12'de pasif.
- S1 denetim notu (2026-12-17): `LeaseService` Update/Resubmit (`ApplyApplicationChangesAsync`) üç yeni alanı koşulsuz input'tan yazıyor; S5'te form ve `LeaseController` (Update/Resubmit çağrıları) bu alanları mutlaka taşımalı, yoksa kaydetme teminatı null'a çeker. `GetLeaseSummaryInput` (`LeaseQueryDtos`) S5/S7'de ele alınır.

### S6 — Onayda bedel dondurma × dönem (S8, S8a)
- `LeaseRateFreezeService.cs` `BuildPlan` (:71-86), `ApplyRates`, `CalculateSummary` (:273): `SpaceRate`/genel tarife kaynaklı aylık tutar N ile çarpılıp `LeaseRate`'e yazılır; `LeaseSpecific` olduğu gibi.
- Testler: aylık 30.000 → 3 aylıkta 90.000, yıllıkta 360.000; N=1 bugünkü sonuç.

### S7 — Gösterim, ana sayfa ve raporlar (S6, S7)
- Tek dönem etiketi yardımcısı: N=1 "MMMM yyyy", N>1 "dd.MM.yyyy – dd.MM.yyyy" (`PeriodEnd`). Dönem gösteren tüm view'lar Grep ile (`"MMMM yyyy"`, `PeriodStart`) çıkarılıp listelenir; bilinenler: `DebtReminder.cshtml:45`, `TenantPanelService.cs:109`, `TenantLease/Details.cshtml:152,206-208,288`, `Lease/Details.cshtml:110-117` (JS ×12).
- `HomeDashboardService.cs:42-57` kart (7b-A): aylık / 3 aylık / yıllık ayrı satır, yıllık tahmin = aylık×12 + 3 aylık×4 + yıllık×1; teknoparkta yalnız aylık satır. `StatisticsService.cs:~188, ~231` aynı hesap.
- `MonthlyAmount` dönem bedeli taşıdığı için DTO'lara `BillingPeriod` eklenir; ad değişmez, gösterim etiketi dönemi yazar.
- "Bu ay beklenen", trend grafiği, `RevenueShareReportQueries.cs:95-99`: kod değişmez (7a-A), yalnız açıklama metni.
- Testler: dashboard servis testi (karışık dönem), teknopark kartı aynen.
- S3 denetim notu (2026-12-17): `StatisticsService` (~84-107) ve `FrozenRateAmountPolicy.MonthlyTotal` herhangi bir ayla çağrıldığında N>1'de, o ayın içinde başlayan dönemin tarifesi seçilebilir (ör. ay 11.2026 → 16.11 tarifesi). Bu çağıranlar S7'de dönem başına göre düzeltilir.
- S6 denetim notu (2026-12-17): Onay önizlemesi `_LeaseApprovalTable.cshtml:~77` "Aylık toplam" etiketi N>1'de dönem tutarını gösteriyor; S7 listesine eklenir ("Dönem bedeli (3 ay)").

### S8 — TÜFE yarı otomatik artış (S9, S9a, S11, S19, U1, U3)
- Bağımlılık: O2 (TÜFE oranları), S4.
- Servis: `ILeaseTufeIncreaseService` — bekleyen artışları bulur (işaret açık, yıldönümü geçmiş, o yıl için artış yok), önizleme verir, onaylar.
  - Oran: yıldönümünden bir önceki ayın `TufeOrtalama12` değeri (U1); yoksa onay reddedilir: "<Ay Yıl> oranı girilmemiş".
  - Yeni bedel = önceki bedel × (1 + oran/100), 2 hane yuvarlama.
  - Yeni `LeaseRate` satırı: `EffectiveFrom` = 3/12'de yıldönümü dönem başını kapsayan ayın 1'i (S23); aylıkta yıldönümü ay ortasındaysa sonraki ayın 1'i (S9a).
  - `TufeIncrease` günlüğü (enum `Enums.cs`'te var; kayıt yeri Grep ile doğrulanır, yoksa günlük tablosu bu pakette tasarlanır).
  - Yıldönümünden itibaren ödenmemiş tahakkuklar yeniden üretilir (S11); ödenmiş yıldönümü dönemi için fark `ChargeSourceType.Manual` tahakkuku (KIRA, açıklama "TÜFE artış farkı") (S19, U3). **Güncelleme (U12–U14, 2026-12-18):** artış yalnız kira bedeline; artış tarihinde tarife satırı varsa `POST Lease/SkipTufeIncrease` (`Internal.Lease.SkipTufeIncrease`) ile o yıl atlanır (günlüğe `TufeIncrease` türüyle "atlandı" kaydı); artış tarihinden sonraki her ödenmiş dönem için ayrı fark.
- Endpoint: `POST Lease/ApplyTufeIncrease` → izin `Internal.Lease.ApplyTufeIncrease`.
- Hesaplama adım adımdır (U6): önceki bedel × (1 + oran), her adımda 2 hane.
- `POST Lease/CalculateInflationAndVat` (`LeaseController.cs:579-593`, hiçbir ekrandan çağrılmıyor) bu pakette dokunulmaz; kaldırılması ayrı iş.
- Ekran: sözleşme detayında onay kartı; ana sayfada "TÜFE artışı bekleyen N sözleşme" bilgisi; sözleşme listesinde "TÜFE artışı bekleyen" filtresi.
- Testler: 10.000 → %25 → 12.500 (KDV %20 → 15.000); 4.500 × 1,5530 = 6.988,50; oran yokken red; ödenmiş dönemde fark tahakkuku; aylık S9a; işaret kapalıyken bekleyen listesi boş.

---

## D — DESİS aktarım aracı (Faz 2, 4, 5, 6)

Ön koşul: O, K, S grupları bitmiş ve `DBTeknoPark_Test`'te testleri geçmiş olmalı (YR3). Klasör: `tools/KiraTakip.ExcelAktarim/` (= T/).

### D1 — Veritabanı koruması (Y1, YR1, YR2)
- `src/KiraTakip.Infrastructure/Persistence/BranchDatabaseGuard.cs:11-18`: `DBMulkYonetim_Test` sabiti. `EnsureDevelopmentDatabase` (araç, `ApplicationDbContextFactory.cs:45` EF) bunu da kabul eder; `EnsureApplicationDatabase` Development dışında kabul eder; yeni `EnsureClearableDatabase` yalnız `DBTeknoPark_Test`.
- `EnsureClearableDatabase` `DbContextProvider.LoadConfiguration` (:61, dry-run da kullanıyor) içine değil, `Program.cs:90-93` kontrolünden sonra yalnız `apply`/`validate` yoluna konur.
- `CLAUDE.md` dal notu ("migration yalnız `DBTeknoPark_Test`") Y1'e göre güncellenir: `DBMulkYonetim_Test` yalnız araç, EF migration ve Development dışı web için; silme yolu kapalı.
- `SeedingExtensions.cs:58-75` değişmez (YR1: Development'ta Ege DB'ye web açılırsa durur — runbook notu).
- Testler: `Unit/Common/BranchDatabaseGuardTests.cs` (yeni ad migration'a açık, silmeye kapalı, Development dışı web'e açık).

### D2 — Araç altyapısı (Y6, Y12, Y13, YR4)
- T/`ImportServices.cs` (:22-41): araca özel `ILeaseApproverPolicy` kaydı (Web'deki `IdentityModule.cs:93` karşılığı); `ToolCurrentUser`/`ToolAuditContext` (:59-74) ve `FixedHttpContextAccessor` sabit `"excel-aktarim"` yerine "DESİS Aktarım" kullanıcısının gerçek Id'si (`LeaseService.EnsureActorAsync` :1021-1033).
- Sağlayıcı kurulunca `IOperationalPolicyProvider.RefreshAsync()` ve `IReservationPolicyProvider.RefreshAsync()` (`SystemSettingInitializationExtensions.cs:14-17` örneği).
- Araçta Identity kaydı yok (`UserManager` yalnız Web'de, `IdentityModule.cs:17` `AddIdentityCore`): T/`ImportServices` içine `AddIdentityCore<ApplicationUser>()` + EF store kaydı eklenir.
- Yeni T/`DesisActorBootstrap.cs`: `UserManager.CreateAsync(user)` (parolasız), `UserType.Internal`, `HasAccessToAllSpaces = true`, `IsActive = true`; kapsam GlobalAccess. Şablon `IdentitySeedService.cs:31-60`. Varsa yeniden kullanılır.
- `ToolDocumentAccessPolicy` değişmez: `AttachToCreatedRecordAsync` (`DocumentService.cs:176`) erişim politikasını çağırmıyor.
- `Payment.OnlinePaymentEnabled = false`: `SystemSettingService.UpdateAsync` (:59) ile araç başında (Y12).
- DEPOZITO: her alan için onay planında "kesilmeyecek" kararı (Y13).
- Komut zaman aşımı yükseltilir (`Database.SetCommandTimeout`).

### D3 — DESİS okuyucu ve planlayıcılar (Faz 2, Y5, Y11, S12, S13, S15, S16, G1, G4, G6, H12–H16)
- T/`Desis/DesisReader.cs`: paket Excel'ini `XlsxReader` ile okur, satır modellerine çevirir (Yer, Kiracı, Sözleşme, TÜFE değişikliği, Borç, Tahsilat, Ek dosya). Planlayıcılar dosyadan bağımsız (testler sentetik veriyle).
- `DesisCatalogPlanner` (Y5): tek kiracı kategorisi, sektör `AKTARIM-EKSİK`, alan türleri (DESİS türleri + "Mülkiyet" + "İlçe"; "İlçeler Kafe ve Kantin" → "Kafe ve Kantin", H9), özellik tanımları (pafta/ada/parsel Text, açık/kapalı m² Number, "m² bilinmiyor" Boolean, konum), Oranlar (yalnız DESİS'in 262 TÜFE satırı, S10; KDV %20 kaydı O2 migration'ıyla zaten var (U5), araç yalnız varlığını kontrol eder), belge türü "Sözleşme ve Ekleri" (hedef Sözleşme, pdf, 5 MB, zorunlu değil — B1, B2b, B4).
- `DesisSpacePlanner`: kökler E.Ü./HAZ/E.Ü.-HAZ (kod `EU`/`HAZ`/`EU-HAZ`, tür Mülkiyet, Kiralanamaz, il İzmir, diğer adres `AKTARIM-EKSİK`; mülkiyet sütununa göre, H1); ilçe düğümleri (kod ilçe adı, tür İlçe, Kiralanamaz; adında ilçe olmayan → Bornova, H2, H8); kod = envanter kodu (H5); m² = alt toplam (A13); 0 m² → 1 m² + "m² bilinmiyor" (H10); pafta/ada/parsel aynen (H11); 8 çok noktalı kayıt üst alan (Kiralanamaz) + noktalar (m² kuruş dağıtımı H13, adlar H15, konum `AKTARIM-EKSİK`); kod 65'te yalnız sözleşmeli kayıt (H6); 186 boş yer (H7).
- `DesisTenantPlanner`: tür (VKN 10 → Tüzel, TCKN 11 → Gerçek), `EKSIK-SATIR` → yer tutucu numara (Y11); T26: eksik e-posta `eksik-{kiracıNo}@…` (`TenantPlanner` deseni), eksik vergi dairesi `AKTARIM-EKSİK` (gerçek kişide isteğe bağlı, T9), 200 karakteri aşan ad ve 30 karakteri aşan telefon kısaltılır; `SaveAsync` girdisi.
- `DesisLeasePlanner`: aktarılacak sözleşmeler (101 G4, 111–115 S13 ve fatura borçları G6 hariç → rapor); dönem N; baz dönem bedeli `LeaseSpecific` `LeaseRate` (S8a); çok noktalıda bedel noktalara eşit, kuruş farkı son noktaya (H14); KDV DESİS kira oranından (G10); TÜFE geçmişi S8 servisiyle adım adım işlenir (U6; G1'in tek yuvarlamasıyla 0,01 farkları raporlanır); açıklamada imza tarihi notu (S16); DESİS'te kesin teminat doluysa `PerformanceBondAmount`'a yazılır (S14); TÜFE işareti yalnız DESİS'te en az bir TÜFE artışı olan sözleşmelerde açık, artışı girilmemiş yıldönümleri raporlanır (U7); DESİS numarası hiçbir alana yazılmaz (S15).
- Testler (`tests/KiraTakip.Tests/Unit/ExcelAktarim/`, sentetik): hiyerarşi, ilçe ataması, 0 m², çift kod, nokta bölme (189 → 4×23,63 + 4×23,62), bedel bölme, TÜFE zinciri (sözleşme 43'teki 0,01 durumu), tür tespiti.

### D4 — Karşılaştırıcı (G3, G9, Y9, G10)
- T/`Desis/DesisComparator.cs`: onaydan ve TÜFE adımlarından sonra sistem tahakkuklarını (dönem başı, net, KDV, toplam) DESİS borçlarıyla dönem dönem karşılaştırır.
- Sınıflama: fark ≤ 0,01 TL × satır (nokta) sayısı → raporla, geç (Y9, U6); fark yalnız kıst dönemde (sistem ilk/son/fesih dönemi olarak işaretlemiş) → beklenen, raporla, geç (G3, S3a); diğer her fark → sözleşme geri alınır (G9-b). Ödenmiş borçta ödeme yeni tutarı aşarsa ayrıca listelenir (G3).
- Testler: eşik, kıst beklenen fark, engelleyen fark, KDV farkı.

### D5 — `desis` komutu (Y2, Y3, Y4, Y8, G1y, G2, G5, G7, G7a, B4, B5)
- T/`Program.cs:36-41` switch'e `desis`; `--clear-domain`/`--onay` istemez, `DomainCleaner` çağırmaz. Boş DB kontrolü: Spaces/Tenants/Leases > 0 ise red (`--yalniz-sozlesme` hariç).
- Akış:
  1. Tek işlem: katalog + alanlar + kiracılar (servislerle; alan tarifesi gerekmez, bedel `LeaseRate`'te).
  2. Her sözleşme kendi işleminde (Y3): `CreateDraftAsync` → ≤ 5 MB belge eki (B4; özgün ad, uzun ad kısaltma, uzantısıza `.pdf`, B5) → RowVersion oku → `ApproveAsync` (DEPOZITO kesilmeyecek) → DESİS TÜFE artışları sırayla S8 servisiyle (G1y) → karşılaştırma (D4) → ödemeler `PaymentService.CreateAsync` (PaymentDate = DESİS tarihi) + `ApproveAsync`; "Mutabakat bekliyor" ödemeleri onaysız, G5 açıklamasıyla; çok borca dağılan tahsilat parçalarına G7a notu.
  3. Hata (her istisna, `ServiceImporter.cs:252` gibi yalnız BusinessException değil) → işlem geri alınır, `ChangeTracker.Clear()`, sözleşme reddedilenlere.
  4. En sonda: `LeaseExpirationService` süresi dolmuş Id'ler → `ExpireAsync` (S12, Y8); belge türü "Sözleşme ve Ekleri" zorunlu yapılır (B2b).
- `--yalniz-sozlesme 12,45`: eşleme CSV'sinden kiracı/alan Id'leri okunur, yalnız o sözleşmeler denenir (Y4).
- Testler: komut ayrıştırma, boş DB reddi, eşleme CSV okuma, sözleşme geri alma (sentetik in-memory değil, `DBTeknoPark_Test` dışı DB gerektiren entegrasyon testi yazılmaz; planlayıcı ve karşılaştırıcı birim testleri yeterli).

### D6 — Raporlar ve eşleme (Y10)
- T/`Desis/DesisReportWriter.cs` (`ReportWriter.cs`/`ServiceReport.cs` üzerine): eşleme CSV'si (DESİS ID ↔ sistem ID), fark raporu (Y9 ve kıst farkları, ödeme aşımları), reddedilen sözleşmeler ve nedeni, aktarılmayanlar (101, 111–115, 66 fatura borcu, kod 65 ikinci kayıt, ihale bilgileri), yüklenmeyen belgeler (> 5 MB, 61; B6: belgesi olmayan idari dosya, Eğitim'in 4 dosyası, G9 ile reddedilen sözleşmelerin dosyaları), T26 ile kısaltılan veya yer tutucu alan alan kiracılar, yer tutucu kimlikli kiracılar (Y11), Bornova'ya varsayımla atananlar (H8), "m² bilinmiyor" yerler (H10), Ended yapılanlar (S12), onaysız ödemeler (G5).
- Çıktı klasörü: `C:\Users\onur.baskan\Downloads\DESIS_Kiralama_Veri_Devir_Paketi_2026-11-30\EgeAktarim\`; `Program.cs:32-33` repo içi çıktı yasağı korunur. Kişisel veri repoya girmez.

---

## R — Çalıştırma (runbook)

1. Onur `DBMulkYonetim_Test`'i aynı sunucuda boş oluşturur.
2. Bağlantı yalnız ortam değişkeniyle: `ConnectionStrings__DefaultConnection` (ayar dosyasına yazılmaz).
3. `dotnet ef database update --project src/KiraTakip.Infrastructure/... --startup-project src/KiraTakip.Web/...` (D1 sonrası guard geçer).
4. Bu DB'ye bağlı web uygulaması **kapalı** (Y8; Development'ta açılırsa seed guard durdurur, YR1).
5. `dotnet run --project tools/KiraTakip.ExcelAktarim -- desis --in <paket> --out <EgeAktarim>`.
6. Reddedilen sözleşme varsa nedeni incelenir, düzeltilir, `--yalniz-sozlesme` ile yeniden denenir. Toptan bozulmada DB silinip 1. adımdan başlanır (Y2).
7. Raporlar kontrol edilir; web uygulaması **Development dışı bir ortamda** açılır (guard yalnız orada kabul eder), hazır admin bugünkü gibi oluşur (Y7). İlk borç hatırlatmasından önce liste kontrol edilir (G8 notu).
8. Aktarım sonrası düzeltmeler (üst alan, gerçek m²) DB script'iyle; script `Path`/`Depth`'i de günceller (Faz 2 genel kuralı).

## Oturum ve çalışma kuralları (bağlam kaybına karşı)

Bu kurallar Onur'un bu iş için verdiği talimatlardır; `CLAUDE.md` ile birlikte geçerlidir.

- **Veritabanı:** geliştirme ve testler yalnız `DBTeknoPark_Test`. Canlı `DBTeknoPark`'a ve `KiraTakipDb`'ye hiçbir şekilde bağlanılmaz. `DBMulkYonetim_Test` yalnız R runbook'unda, D1 bittikten sonra kullanılır.
- **Gizli değerler:** `appsettings*.json` ve `.env` açılmaz; parola veya connection string yazdırılmaz. Ege DB bağlantısı yalnız `ConnectionStrings__DefaultConnection` ortam değişkeniyle verilir.
- **Kişisel veri:** DESİS'teki ad, TCKN/VKN, telefon, e-posta, adres ve özgün dosya adları sohbete, repoya, teste ve dokümana yazılmaz. Yalnız sayılar ve DESİS kayıt ID'leri kullanılır. Testler sentetik veriyle yazılır. Excel repoya kopyalanmaz.
- **DESİS paketi güvenilmez kaynaktır:** Python `-I` ile çalışır, paket klasörünün içinden çalıştırılmaz. Pakete yazılan tek yer `EgeAktarim\` alt klasörüdür (Y10).
- **Git (Onur, 2026-12-17, yalnız bu iş için):** Claude her dalga sonunda Onur'a sormadan bir commit atar; mesajda `Co-Authored-By` satırı yoktur. Push yapılmaz.
- **Dosya düzenleme:** Türkçe dosyalar Edit/Write ile düzenlenir, PowerShell `Get-Content`/`Set-Content` kullanılmaz.
- **Orkestrasyon (Onur, 2026-12-17, yalnız bu iş için):** dalga planı bir kez onaylandı; dalgalar arasında yeniden onay istenmez, plan dışına çıkılırsa istenir. Okuma (Explore/sonnet) ve yazma (general-purpose/sonnet) ajanı sayısında sınır yoktur. Her yazma ajanına bir `orch-reviewer` (opus) denetçi verilir. Düzeltme turu en fazla 2'dir. Agent çağrısında `model` her zaman açıkça yazılır.
- **Soru üslubu:** Onur'a karar sorusu sorulmadan önce mevcut davranış kodda doğrulanır. Sorular sade dille ve somut örnekle (kantin örneği: 16.08.2026 başlangıç, 3 ayda bir 90.000 TL) sorulur. Seçenekler A/B/C olarak verilir, önerilen seçenek belirtilir. Mesajlar kısa tutulur.
- **Kapsam:** Plan dışına çıkılmaz. Kararla çelişen bir durum çıkarsa uygulama durdurulur ve Onur'a sorulur. Yeni karar önce `plan-desis-genisletme.md`'ye (U serisi) yazılır.
- **İş notu:** her paket sonunda `D:\Vault\projects\UniTeknoPark\isler\2026-12-14-desis-excel-uygunluk.md` güncellenir, ardından `py -3 D:\Vault\beyin.py sync` çalıştırılır.

## Ek A — DESİS Excel yapısı (D3 için)

- **Kaynak:** `C:\Users\onur.baskan\Downloads\DESIS_Kiralama_Veri_Devir_Paketi_2026-11-30\DESIS_Kiralama_Verileri.xlsx`, ekler `…\Ekler\`.
- 45 sayfa var; aktarımda yalnız aşağıdakiler kullanılır.
- **Bağlantı anahtarları:**
  - Sözleşmeler `Kayıt ID` = diğer sayfalardaki `Sözleşme ID`.
  - `Yer kodu`, DESİS'in sayısal yer kodudur (DB'ye yazılmaz).
  - Envanter kodu (`HAZ.233`, `E.Ü.075`), `Yer adı` alanının önekidir.
- Satır ve sütun bilgisi 2026-12-14 profilinden alındı. D3 başında okuyucu bu başlıkları doğrular; uyuşmazlık çıkarsa durur.

- **Sözleşmeler** (113 satır; başlıklar 2. satırda): Kayıt ID · Sözleşme numarası · Yer kodu · İdari dosya ID · Yer adı · Kiracı / resmî unvan · Tabela adı · Durum · Kira ödeme dönemi · Baz kira bedeli · Para birimi · Sözleşme imza tarihi · Yer teslim tarihi · Kira başlangıcı · Kira bitişi · Kesin teminat · Adı · Birim ID · Sabit envanter ID · Taşınır envanter ID · Yön · Vergi / T.C. kimlik no · Kiracı e-postası · Kiracı telefonu · Fesih tarihi · Dönem aralığı · Ödeme günü · Kaydın oluşturulma zamanı · Açıklama · UETS adresi · Oranları yöneten birim ID · Otomatik tahakkuk başlangıcı · Otomatik tahakkuku bekletme nedeni
- **Kiracı ve İletişim** (115 satır; başlıklar 2. satırda): Sözleşme ID · Sözleşme numarası · İdari dosya ID · Yer kodu · Kiracı / resmî unvan · Tabela adı · Vergi / T.C. kimlik no · Vergi dairesi · Kiracı e-postası · Kiracı telefonu · UETS adresi · İrtibat kişisi · Adres
- **Taşınmaz ve İhale** (115 satır; başlıklar 2. satırda): Kayıt ID · Sözleşme ID · Sözleşme numarası · Yer kodu · Yer adı · Mülkiyet · Dosya numarası · Taşınmaz türü · Pafta · Ada · Parsel · Açık alan (m²) · Kapalı alan (m²) · Kiracı / resmî unvan · Tabela adı · Vergi / T.C. kimlik no · Vergi dairesi · Telefon · E-posta · Adres · UETS adresi · Sözleşme imza tarihi · Yer teslim tarihi · Kira başlangıcı · Kira bitişi · KDV hariç kira · KDV oranı (%) · Kira ödeme dönemi · Birim ID · Adı · Kaynak anahtarı · Kaynak referansı · Kaynaktaki pilot işareti · Kaydın oluşturulma zamanı · Açıklama · İşletme ruhsatı · İrtibat kişisi · Planlanan ay sayısı · İlan gerekli · Noter gerekli · Noter karar dayanağı · İhale usulü · Diğer ihale usulü · Muhammen yıllık bedel · Geçici teminat · Kesin teminat · Damga vergisi · Karar pulu · İhale tarihi · Notlar · Kaynakta kayıtlı uyarılar
- **Mekânlar** (113 satır; başlıklar 2. satırda): Kayıt ID · Adı · Kod · Floor · Capacity · Bina ID · Mekân türü ID · Birim ID · Kaydın oluşturulma zamanı · Açıklama · Kat ID · Exam Capacity · Normal Capacity
- **Tahakkuklar** (1976 satır; başlıklar 2. satırda): Kayıt ID · Sözleşme ID · Sözleşme numarası · Yer kodu · Tahakkuk türü · Durum · Başlık · Dönem başlangıcı · Dönem bitişi · Tahakkuk tarihi · Vade tarihi · Fatura numarası · Net tutar · KDV tutarı · Toplam tutar · Para birimi · Kalan anapara · Kalan gecikme tutarı · Otomatik üretildi · Tahakkuk eşleştirme anahtarı · Sorumlu birim ID · Kaydın oluşturulma zamanı · Açıklama · Hesaplanan gecikme tutarı · Alacak bakiyesi · Faiz hesap tarihi · Faiz hesabı bekliyor · Devir tarihi · Devreden gecikme tutarı · Devir kaynak dosya özeti · Devir kaynak referansı
- **Tahsilatlar** (867 satır; başlıklar 2. satırda): Kayıt ID · Sözleşme ID · Sözleşme numarası · Yer kodu · Ödeme tarihi · Tutar · Para birimi · Durum · Ödeme yöntemi · Banka / dekont referansı · Onay zamanı · Karar notu · Bildiren kullanıcı ID · Bildirim zamanı · Onaylayan kullanıcı ID · Reddeden kullanıcı ID · Ret zamanı · Kaydın oluşturulma zamanı · Açıklama
- **Belgeler** (241 satır; başlıklar 2. satırda): Veri kapsamı · İlgili işlem · Belge türü · Sözleşme ID · Sözleşme numarası · Yer kodu · İdari dosya ID · Tahsilat ID · Tahakkuk ID · Fatura dönemi ID · Hukuka sevk ID · Aşama kodu · Ek sözleşme numarası · Özgün dosya adı · ZIP içindeki dosya yolu · Dosya boyutu (bayt) · Dosyanın SHA-256 değeri · Kaynak tablo · Kaynak kayıt ID · Dosya kontrolü
- **Ödeme Dağılımı** (874 satır): 1. satır açıklama metni; gerçek başlık satırı D3 başında okunup buraya yazılır (profil aracı başlığı yanlış satırdan aldı).
- **Kira Değişiklikleri** (91 satır): 1. satır açıklama metni; gerçek başlık satırı D3 başında okunup buraya yazılır (profil aracı başlığı yanlış satırdan aldı).
- **TÜFE Oranları** (263 satır): 1. satır açıklama metni; gerçek başlık satırı D3 başında okunup buraya yazılır (profil aracı başlığı yanlış satırdan aldı).

## Açık kalanlar (uygulamayı engellemez)
- Y7 hazır yönetici parolası (sonra).
- Canlı Ege DB adı (sonra).
- `TufeIncrease` günlüğünün bugünkü kayıt yeri S8 başında doğrulanır (`LeaseActivityType.TufeIncrease`, `Enums.cs:40-41`).
