# Form ↔ servis kural eşitliği (C fazı)

**Kural (Onur, 2026-12-03):** Formda (Web validator, ViewModel niteliği, view `required`/`maxlength`) uygulanan her kural ilgili servis metodunda da uygulanır. Yalnız formda kalan kural hatadır. Veritabanı sınırı (HasMaxLength, precision) olan alanda kullanıcı `DbUpdateException` değil, alan hatası görmelidir.

**Kaynak:** 4 okuma ajanının taraması (2026-12-03), ana oturumda örnekle doğrulandı (`ManualChargeService.cs:135-157`: tutar kontrolü yok). Satır numaraları tarama anına aittir; uygularken yeniden doğrula.

Sınıflar: **A** formda var, serviste yok · **B** DB sınırı var, ne formda ne serviste kontrol · **C** form ile servis farklı.

## 1. Öncelik 1 — para ve veri bütünlüğü

| # | Form → servis | Alan | Eksik | Sınıf |
|---|---|---|---|---|
| F1 | CreateManualCharge → `ManualChargeService.CreateAsync` | Amount | > 0 kontrolü yok; negatif/sıfır borç oluşur | A |
| F2 | " | VatRate | 0–100 yok (`VatPolicy.IsValidRate` var, kullanılmıyor) | A |
| F3 | " | DueDate | `default` kontrolü yok (0001-01-01 vade) | A |
| F4 | " | Description | zorunlu, ≤200 yok (DB 200) | A+B |
| F5 | " | Note | ≤500 yok (DB 500) | A+B |
| F6 | CancelManualCharge → `CancelAsync` | Reason | zorunlu, ≤500 yok; `"{not} \| İptal: {neden}"` birleşimi DB 500'ü aşabilir | A+B |
| F7 | CreatePayment (yönetim) → `PaymentService.CreateAsync` | PaymentDate, PaymentChannel | `default` tarih ve enum geçerliliği yok | A |
| F8 | TenantChargePaymentForm (portal) → `ReportTenantPaymentAsync` | PaymentDate, PaymentChannel | aynı | A |
| F9 | " | Receipt | boş içerik, dosya adı ≤255, MIME ≤100 yok | A+B |
| F10 | RejectPayment → `RejectAsync` | Reason | zorunlu, ≤500 yok (DB 500) | A+B |
| F11 | BankTransactionImport → `AkbankCsvParser` | CSV hücreleri | Description 500, SenderIban 50, SenderInfo 200 kırpma/doğrulama yok | B |
| F12 | ExtendLease / ExtendLeaseGroup → `LeaseService.ExtendAsync`, `LeaseGroupService` | InflationRate | ≥0 yok; log precision (5,2) üst sınırı hiçbir yerde yok | A+B |
| F13 | CalculateRentIncrease → `RentIncreasePolicy.Calculate` | CurrentAmount, InflationRate, VatRate | negatif/aralık dışı girdi reddedilmiyor, yanlış sonuç döner | A |
| F14 | CreateLease, LeaseDraft, LeaseGroup formları → `LeaseService`/`LeaseGroupService` | DueDateRuleType, UpdateLeaseDueDate.RuleType | enum geçerliliği yok, bozuk değer kaydedilir | A |
| F15 | Aynı formlar → `LeaseApplicationRules.EnsureRateOverridesAsync` | LeaseLineItems.ChargeTypeId | aynı borç tipi iki kez → unique index ihlali | A |
| F16 | RegenerateLease → `RegenerateAsync` | StartDate | `default` kontrolü yok | A |
| F17 | StoreAccount → `StoreService.ReplaceAccountAsync` | — | eski hesap pasifleştirilip kaydediliyor, sonra yeni hesap doğrulanmadan yazılıyor; hata olursa mağaza hesapsız kalabilir (transaction kapsamı doğrulanacak) | yan etki |

## 2. Öncelik 2 — zorunlu alan ve biçim

| # | Form → servis | Eksik alanlar | Sınıf |
|---|---|---|---|
| Z1 | TenantForm → `TenantService.CreateAsync` ve `UpdateAsync` | Name (zorunlu ≤200), TaxNo (zorunlu, 10 hane, rakam), TaxOffice, Address (zorunlu), Email (zorunlu, ≤200, biçim), Phone (zorunlu ≤30), TenantNo (≤20) | A |
| Z2 | AdminUserInvite, TenantInvitationForm → `InvitationService.SendAsync`, `TenantUserService.SendInvitationAsync` | Email (zorunlu, biçim, ≤256), FullName (≤200) | A+B |
| Z3 | InviteAccept → `InvitationService.AcceptAsync` | FullName zorunlu | A |
| Z4 | RoleCreate/RoleEdit, TenantRoleForm → `RoleService` | Name (zorunlu ≤100), Description (≤500) | A |
| Z5 | TerminateLease, TerminateLeaseGroup → `LeaseService.TerminateAsync`, `LeaseGroupService.TerminateLeases` | TerminationReason zorunlu (RestructureGroup'ta var, diğerlerinde yok) | A |
| Z6 | Category (kiracı kategorisi, sektör) → `TenantCategoryService`, `SectorService` | Name (zorunlu ≤100; DB 150 — form ile DB farklı), Order (≥1) | A+C |
| Z7 | ChargeTypeForm → `ChargeTypeService` | Name (zorunlu ≤100) | A |
| Z8 | DocumentTypeForm → `DocumentTypeService` | Name (≤200), Description (≤500), AllowedExtensions (zorunlu ≤200), MaxSizeMb (1–100), SortOrder (1–9999) | A |
| Z9 | DocumentUpload → `DocumentService.UploadAsync` (ve kiracı oluştururken eklenen belgeler) | boş dosya, FileName ≤255, ContentType ≤100, Description ≤500 | A+B |
| Z10 | StoreForm, StoreAccountForm → `StoreService` | Name (zorunlu ≤200), Description (≤500), MerchantId/MerchantUser (zorunlu ≤200), MerchantPassword (zorunlu ≤1000) | A |
| Z11 | ReservationRateOverride → `ReservationService.SaveRateRuleAsync` | FreeDurationMinutes (0–1440), BillingPeriodMinutes (1–1440) — serviste üst sınır yok; Description ≤300 | A+C |
| Z12 | RateYearAdd → `RateScheduleService.CreateYearAsync` | Year (2000–2100) | A |
| Z13 | ReservationEdit → `ReservationService.UpdateAsync` | OverrideReason ≤450 yalnız süre aşımında kontrol ediliyor | A+B |
| Z14 | LeaseGroup Extend/Terminate/Restructure → `LeaseGroupService` | Description / TerminationDescription ≤1000 (formda var, serviste yok) | A |

## 3. Öncelik 3 — DB sınırı, formda da yok (kullanıcı DbUpdateException görür)

| # | Yer | Sorun |
|---|---|---|
| D1 | `CodeSlugger` ile kod üreten servisler (Category, Sector, ChargeType, DocumentType, Store) | Ad uzunsa kod DB sınırını (50/100) aşar; yalnız simgeden oluşan ad boş kod üretir ve çakışma kontrolünü geçer |
| D2 | Alan adresi (`SpaceService` oluşturma/güncelleme) | İl/İlçe 100, Mahalle 200, Açık Adres 500 |
| D3 | `LeaseActivityLog.Description` (1000) — Extend, Terminate, UpdateDueDate açıklaması ve fesih nedeni | ne formda ne serviste |
| D4 | Rezervasyon katılımcı e-postası | form 320, servis ve DB 256 (C) |

## 4. Kararlar (Onur, 2026-12-03)

- K-C1 Şifre tekrar alanı yalnız formda kalır.
- K-C2 Form Identity şifre politikasını gösterir (rakam, büyük/küçük harf, özel karakter, uzunluk).
- K-C3 Ödemede borç kalemi (ChargeLineItemId) serviste de zorunlu; otomatik seçim kalkar.
- K-C4 Kiracı numarası formda opsiyonel; boşsa servis üretir (bugünkü davranış).
- K-C5 Alan m² formu servise uyar (>0).
- K-C6 Yanlış sonuç üreten sorgu girdileri serviste reddedilir; boş sonuç dönenler kalır.
- K-C7 Kural tek yerde tanımlanır, bulunabilir adlandırılır (bkz. §5); her kural için servis testi.

- K-C8 Eski eksik kiracı: güncellemede tüm zorunlu alanlar istenir (form bugün de istiyor); ayrı düzeltme akışı yok.
- K-C9 Manuel borç tutarı: en az 0,01, en çok 2 ondalık, üst sınır 999.999.999,99.
- K-C10 İptal nedeni: not + ayraç + neden birleşik ≤500; formda kalan karakter gösterilir; migration yok.
- K-C11 Banka CSV: DB sınırını aşan hücrede dosya satır/alan bilgisiyle reddedilir; kesme yok.

- K-C13 KDV oranı her yerde 0–100, en çok 2 ondalık (DB decimal(5,2)); kural tek yerde `VatPolicy`; tam sayı adımlı formlar (rezervasyon tarifesi, manuel borç) 0,01'e açılır.
- K-C14 Rezervasyon sahibi e-postası: eski "Ad <x@y>" biçimli kayıt yok (Onur doğruladı); sahip satırı için ayrı uyumluluk kuralı yapılmaz.

### Karar öncesi notlar (arşiv)

1. **Şifre tekrar alanı** (InviteAccept, ResetPassword, ChangePassword): servis girdisinde tekrar alanı yok; kural yalnız form kuralı olarak kalsın mı? Öneri: evet (servise gelen tek şifredir).
2. **Şifre politikası:** form yalnız uzunluğa bakıyor, Identity rakam/büyük-küçük harf/özel karakter de istiyor (servis daha sıkı). Öneri: form Identity politikasını göstersin (UX), servis zaten doğru.
3. **ChargeLineItemId (ödeme):** form zorunlu tutuyor, servis boşsa kalemi kendi seçiyor. Ya servis de zorunlu tutsun ya form opsiyonel olsun.
4. **TenantNo:** form zorunlu tutuyor, servis boşsa kendisi üretiyor. Ya servis de zorunlu tutsun ya form opsiyonel olsun (otomatik numara).
5. **Alan m²:** form 0'a izin veriyor, servis >0 istiyor (servis doğru). Öneri: form servise uyarlanır.
6. **Sorgu validator'ları** (ReportQuery yılı, TenantChargeQuery filtreleri, LeasePreAllocationPreview 50 sınırı ve tarih): servis şu an reddetmiyor, boş/filtresiz sonuç dönüyor. Öneri: yanlış sonuç üreten (F13, önizleme tarih aralığı) reddedilsin; boş sonuç dönenler kalsın.
7. **Yeniden aktarım etkisi:** Z1 sonrası kiracı servisi vergi no, vergi dairesi, adres, e-posta ister; Excel aktarım aracı bu Excel'le kiracı oluşturamaz (bilinçli sonuç).

## 5. Uygulama yaklaşımı (öneri)

### 5.0 Codex denetimi (2026-12-03) — ŞARTLI ONAY, plana işlenenler

- **F17 düzeltildi:** `StoreService` `ITransactionalService`; gerçek DI yolunda tek transaction ve rollback var, "mağaza hesapsız kalır" beklenmez. Madde: yeni girdi yazımdan önce doğrulanır + proxy üzerinden rollback testi. Sıra değiştirilmez (aktif hesap unique indeksi).
- **F1:** eşik `> 0` değil formdaki 0,01; en çok 2 ondalık; parasal üst sınır açık tanımlanır. F3: `default` yanında `DueDate.AddDays(1)` taşması. F6: birleşik metin (not + ayraç + neden) uzunluğu doğrulanır.
- **F9/Z9:** boş içerik ve ad/MIME uzunluğu kontrolü ortak belge yoluna (Upload ve iç Attach) konur; dekont kontrolü allocation yazılmadan önce yapılır; proxy üzerinden "reddedilen dekont allocation bırakmaz" testi.
- **K-C3:** iki manuel ödeme yolu (yönetim + portal) DTO, servis ve eski otomatik seçim testleriyle birlikte değişir; online ödeme zaten kalem zorunlu, banka eşleştirme etkilenmez.
- **F11:** CSV satırı uzun hücrede satır/alan bilgisiyle reddedilir; IBAN sessizce kesilmez.
- **F12–F16:** grup eşliği, kayıttan önce koruma, F13 hatası hesap servisi girişinde, F14 enum + kurala bağlı gün aralığı, F15 tekil ve grup taslak yolları ayrı test.
- **Yeni D5:** `PaymentAllocation` POS referansı DB 100, ne formda ne serviste.
- **Yeni Z15:** K-C6 sorgu matrisi — ReportQuery, LeaseSpaceTree, ön tahsis önizlemesi her girdi için "boş sonuç / filtre sessizce kalkar / yanlış hesap" sınıflanır; yalnız "yanlış hesap" reddedilir.
- **Yeni kontrol:** POST/JSON action ↔ validator ↔ servis envanteri; Excel/seed/arka plan için "servis çağırır / doğrudan yazar" sütunu (ör. `SeedDataService` doğrudan entity yazıyor).
- **Tasarım değişikliği:** mevcut `*Policy` karşılığı olan kural yeniden yazılmaz (`VatPolicy`, `RateValuePolicy` vb.); `InputRules` yalnız bağımsız alan sözleşmeleri için. Validator'da sayı literal'i yasağı **kaldırıldı** (kırılgan); yerine kural başına form+servis sınır testi, EF uzunluğu ↔ sabit metadata karşılaştırma testi, dar bağımlılık testi. Mevcut hata kodları yeniden adlandırılmaz. Form ile DB'nin bilinçli farklı olduğu yerler (Z6, D4) tek sayıya zorlanmaz, açık modellenir.
- **Hata alanı:** `Guard` alan adı her zaman form alanıyla aynı varsayılmaz; Web'de alan/collection prefix eşlemesi (mevcut `LeaseController.Group` deseni). Kural başına bir servis testi (kod + sıfır yazım), modül başına bir hedefli Web testi (mesaj doğru alanda).
- **C1 çıkışı:** normalizasyon, sınır/ölçek, alan-hata eşleme, transaction testi örneği ve ortak dosyalar (DI kaydı, test altyapısı) C1'de sahiplenilir; paralel dalga yalnız dosya listeleri gerçekten ayrıksa.

### Durum

- **C1 (2026-12-03):** tamam, Opus ONAY. `Domain/Common/FieldRules.cs`, `Domain/Charges/ManualChargeInputRules.cs`, hata kodları `ManualCharge.<Alan><Kural>`; paylaşılan confirm dialog'una geriye uyumlu `data-confirm-reason-max`. 570/570 ilgili test. Sonraki fazlara devreden: modül başına hedefli Web testi (hata doğru alanda), dar bağımlılık testi (birleşik denetimde), normalizasyon (kırpma yok, formla aynı — bilinçli). K-C12 (Onur): manuel borç notu ≤400 (iptal nedenine en az 90 karakter kalır; ayrı kolon/migration yok).

- **C2 (2026-12-03):** tamam, Opus ONAY. `Payment/Document/BankTransactionInputRules`, `DocumentInputGuard` (tüm belge yazım yolları `UploadCoreAsync`'ten geçer), K-C3 otomatik kalem seçimi kaldırıldı. Devreden: banka CSV mesajı dosya satırı değil "N. hareket" (parser satır no taşımıyor); banka import için hedefli Web testi; `_DocumentPanel` açıklama maxlength; modal formlarda (ödeme reddi, portal dekont, belge yükleme) hata alan altında değil genel mesaj.
- **C3 (2026-12-03):** tamam, Opus ONAY + 2 düşük bulgu düzeltildi. `LeaseInputRules`, `LeaseInputGuards` (tekil+grup ortak), `LeaseInputValidationRules`; `RentAmountMax`, `TerminationReasonMaxLength` 500. Devreden: tekil Extend/Terminate/UpdateDueDate/Regenerate ve grup modal formlarında hata genel mesaj; grup satır hatası validation summary'de.
- **C4 (2026-12-03):** tamam, Opus RED → düzeltme → ONAY. `TenantInputRules`, `Invitation/Role/PasswordInputRules` + `*InputGuards`; şifre politikası tek kaynak `PasswordInputRules` (IdentityOptions buradan; Identity ile aynı ASCII sınıfları, gerçek `PasswordValidator` eşlik testi); `FieldRules.IsEmail`. Kiracı no formda opsiyonel; güncellemede boşsa mevcut korunur. Vergi dairesi/adres zorunlu, uzunluk yok (form ve DB'de yok). Vergi no yalnız ASCII rakam.
- **C5 (2026-12-03):** tamam, Opus RED ×2 → ONAY. Kategori/sektör/borç tipi/belge türü/mağaza/mağaza hesabı `*InputRules`; `CodeSlugger.ToCode(ad, sınır)` + `ToRequiredCode` (boş kod alan hatası); F17 gerçek proxy rollback testi; Excel aracı kod araması servis sınırıyla.
- **Codex uygulama denetimi (C1–C5, 2026-12-03): ŞARTLI ONAY.** Açık: CXU-01 ödeme tutarı alt sınırı (0,01) ve 2 ondalık serviste yok — formun reddettiği 0,001 TL servisten geçer (doğrulandı: `PaymentAmountPolicy` yalnız `> 0`); CXU-02 dekont için yazım sonrası gerçek rollback testi (dış transaction olmadan, allocation sonrası Attach hatası); CXU-03 banka CSV mesajı fiziksel dosya satırı vermeli (K-C11). C6/birleşik denetime: Z15 sorgu matrisi (K-C6), validatorsız POST/JSON + seed/arka plan envanteri, aynı öneke kısalan iki ad testi.
- **C2 düzeltmesi (CXU-01…03, 2026-12-03):** tamam, Opus ONAY. Ödeme tutarı en az 0,01 / 2 ondalık (yönetim + portal); dekont yazım sonrası gerçek rollback testi (`PaymentReceiptRollbackTests`); banka CSV mesajı fiziksel dosya satırı (`ParsedBankTransaction.SourceLine`). Birleşik denetime: online ödeme yolu yalnız `> 0` bakıyor (0,001 geçebilir).
- **C6 (2026-12-03):** tamam, Opus RED → düzeltme → ONAY. `ReservationInputRules`, `RateScheduleInputRules`, `SpaceAddressInputRules`, `LeasePreAllocationPreviewInputRules` (en çok 50); alan m² en az 0,01 / 2 ondalık (`Space.AreaTooManyDecimals`); katılımcı e-postası form ve servis aynı (≤256, çıplak adres — servis artık "Ad <x@y>" reddeder; canlıda `EmailAddress LIKE '%<%'` kontrol edilmeli). K-C6 matrisi: yalnız ön tahsis önizlemesi ters tarih eklendi; TenantCharge bilinmeyen Status/Source filtresi korunur (form reddediyor).
- **Codex C6 denetimi (2026-12-03, ŞARTLI ONAY) düzeltmesi:** tamam, Opus ONAY. CX6-01 rezervasyon tarife ücreti serviste en az 0 / 2 ondalık / kolon üst sınırı, hata doğru alanda; CX6-03 rapor yılı 2000–2100 serviste (`ReportInputRules`, `Report.YearOutOfRange`); CX6-04 ön tahsis önizlemesi ve alan ağacında boş başlangıç tarihi serviste ret (`Lease.StartDateRequired`); CX6-05 alan m² üst sınırı (`Space.AreaTooLarge`); K-C13 `VatPolicy.IsValidRate` 2 ondalık dahil, tek mesaj `VatPolicy.InvalidRateMessage`; ölü `ReservationRatePolicy` silindi. CX6-02 K-C14 ile kapandı (kod değişikliği yok).
- **Birleşik son denetim (2026-12-03):** Opus RED → düzeltme → ONAY. Kapananlar: online ödeme tutarı en az 0,01 / 2 ondalık (`ONLINE_PAYMENT_AMOUNT_TOO_MANY_DECIMALS`); alan açıklaması ≤1000 form+servis (`SpaceInputRules`, `Space.DescriptionTooLong`); borç tipi sıra değiştirmede ≥1 serviste; sözleşme/alan KDV inputları `VatPolicy` sabitlerinden; banka içe aktarma controller hata eşleme testi; aynı öneke kısalan iki ad alan hatası veriyor (DB hatası değil). `_DocumentPanel`'de serbest metin alanı yok. Envanter: controller'lar DB'ye doğrudan yazmıyor; seed (`SeedDataService`) ve Excel `DomainCleaner` servisi bilinçli olarak atlıyor.
- **Küçük işler kapanışı (2026-12-03, Opus ONAY):** kod çakışma mesajı tek sabit `FieldRules.NameProducesExistingCodeMessage` (borç tipi, belge türü, sektör, kiracı kategorisi, mağaza; kontrollerin hepsi kod bazlı); alan/alan türü/özellik Code-Name (`SpaceInputRules`, `SpaceTypeInputRules`, `SpaceAttributeInputRules`) ve sözleşme açıklaması (`LeaseInputRules.ExplanationMaxLength`, sayaç dahil) tek sabitte; `CalculateInflationAdjustedAmount` üst sınırı; ödeme/manuel borç tutar mesajları `AmountMinMessage`/`AmountDecimalsMessage`.
- **Codex kapanış denetimi (2026-12-03, ŞARTLI ONAY) düzeltmesi:** Opus RED → düzeltme → ONAY. CXK-01 tarife birim değeri en çok 2 ondalık, üst sınır 99.999.999.999.999,99 (`RateValueInputRules`; alan tarifesi, matris, sözleşme kalemi, onay/uzatma kararı); CXK-02 TÜFE en çok 2 ondalık (`Lease.InflationRatePrecision`, `RentIncrease.InflationRatePrecision`); CXK-03 alan tarifesinde KDV hatası `KdvRate` alanında (`SPACE_RATE_INVALID_KDV`); CXK-04 alan açıklaması ham uzunluk; online ödeme geçersiz tutarda sağlayıcı oturumu/kayıt yok testi.
- K-C15 Tarife birim değeri 2 ondalıktır (Onur, karar A): DB kolonları decimal(18,4) kalır; DB'deki 4 ondalıklı değer forma 2 ondalığa yuvarlanarak basılır (`RateValueInputRules.RoundForInput`, AwayFromZero; matris F2 ve onay "0.##" ile aynı). Kullanıcının dokunmadığı varsayılan kalem override olmaz, dondurma DB'deki ham değeri kullanır; 4 ondalıklı kayıtlı override yeniden kaydedilirse 2 ondalığa iner.
- **Açık (ayrı iş):** modal formlarda servis hatası alan altında değil genel mesaj olarak görünüyor (D fazıyla ele alınabilir).
- **Test DB verisine bağlı 4 test** (değişiklik öncesi commit'te de düşüyor): HomeDashboardOccupancy, TenantScopeTests.List_GlobalUser_SeesAllTenants, ServerSidePaginationRepository, TenantTransactionTests (zorunlu belge türleri kapalı). Ayrı iş.

### 5.1 Kuralın yeri ve adlandırma (taslak — denetime açık)

Projede iş kuralları `src/KiraTakip.Domain/<Modül>/*Policy.cs` statik sınıflarında (ör. `ManualChargePolicy`, `VatPolicy`). Alan girdi kuralları aynı yapının yanında, ayrı sonekle durur:

| Ne | Yer ve ad | Örnek |
|---|---|---|
| Ortak temel kurallar (bir kez yazılır) | `Domain/Common/FieldRules.cs` | `IsRequired`, `IsWithinMaxLength`, `IsEmail`, `IsTaxNo`, `IsDefinedEnum`, `IsInRange` |
| Varlığın alan kuralları ve sınırları | `Domain/<Modül>/<Varlık>InputRules.cs` | `ManualChargeInputRules.DescriptionMaxLength = 200`, `IsValidAmount(decimal)` |
| Hata kodu | `<Varlık>.<Alan><Kural>` (mevcut `Space.AddressRequired` biçimi) | `ManualCharge.AmountNotPositive` |
| Serviste uygulama | servis `InputRules`'u çağırır, ihlalde `Guard.InvalidField(field, mesaj, kod)`; `field` form alan adıyla aynı | hata formda doğru alanın altında |
| Formda uygulama | Web validator aynı `InputRules` metot/sabitlerini kullanır | sayı/kural iki yerde yazılmaz |
| DB uzunluğu | EF configuration aynı sabitten okur (`HasMaxLength(XInputRules.NameMaxLength)`) | DB, servis, form aynı sayı; değer aynı kaldığı için migration çıkmamalı |

Koruma: §5.0'daki testler (literal yasağı Codex denetimiyle kaldırıldı).
Her eklenen kural için servis (integration) testi; mevcut validator testleri korunur.

### 5.2 Fazlar ve dalgalar

Her faz: 1 yazma ajanı (sonnet) + 1 Opus denetçi. Aynı dalgada en fazla 2 faz paralel; aynı dalgadaki fazlar ortak dosyaya dokunmaz. Her faz sonunda izin listesi kontrolü + ilgili testler + kısa durum; commit Onur'da.

| Dalga | Faz | Kapsam |
|---|---|---|
| 1 | C1 Temel + manuel borç | `FieldRules`, adlandırma, mimari testler, F1–F6 (sonraki fazlara örnek) |
| 2 | C2 Ödeme, belge, banka | F7–F11, Z9, K-C3 |
| 2 | C3 Sözleşme | F12–F16, Z5, Z14, D3 |
| 3 | C4 Kiracı, davet, rol, şifre formu | Z1–Z4, K-C2, K-C4 |
| 3 | C5 Parametreler | Z6–Z8, Z10, F17, D1 |
| 4 | C6 Rezervasyon, tarife, alan | Z11–Z13, D2, D4, K-C5 |
| Son | Birleşik denetim | Tüm değişiklik tek Opus denetimi + tüm test paketi |
