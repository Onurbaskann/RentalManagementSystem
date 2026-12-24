# 03 — Tahsilat/ödeme ve banka

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Kod okundu; build ve test çalıştırılmadı. Sentez: [00-sentez.md](00-sentez.md).
> Kısaltmalar: `App/` = src/KiraTakip.Application/, `Inf/` = src/KiraTakip.Infrastructure/, `Web/` = src/KiraTakip.Web/, `Dom/` = src/KiraTakip.Domain/.

## 1. Harita
- **Manuel ödeme:** `App/Services/Payments/PaymentService.cs`. Admin `CreateAsync` :77, kiracı dekontlu bildirim `ReportTenantPaymentAsync` :130, `ApproveAsync` :215, `RejectAsync` :248. Her ödeme `PendingApproval` açılır; onaydan sonra `ChargeService.UpdatePaidAmountAsync` (Charges/ChargeService.cs:122-150).
- **Sanal POS:** `OnlinePaymentService.cs`. `InitiateAsync` :37, `CompleteAsync` :171 (yalnız tarayıcı dönüşünden, TenantChargeController.cs:163-177). Başarılı ödeme doğrudan `Approved` (:240-256).
- **Banka:** `App/Services/Banking/BankTransactionService.cs`. `Import` :31, `Match` :103, `Unmatch` :153, aday listeleri :174/:189. Eşleştirme elle, 1-1, ödemeyi onaylamaz.
- **Mağaza yönlendirme:** ChargeType + Space hiyerarşisi → Store → tek aktif StoreAccount (`PaymentStoreResolver.cs`, `Dom/Payments/PaymentRoutingResolutionPolicy.cs`).
- **Entity'ler:** `PaymentAllocation`, `BankTransaction`, `StoreAccount` (ProviderCode, Merchant*, Currency), `PaymentStoreRouting`, `OnlinePaymentTransaction` (RowVersion).
- **Dış entegrasyon:** POS yalnız **Paratika** (`Inf/Payments/ParatikaOnlinePaymentProvider.cs`; yalnız TRY). Seçim `IEnumerable<IOnlinePaymentProvider>` + `ProviderCode` (OnlinePaymentService.cs:85, :188), mağaza hesabı başına. Tek `ParatikaOptions` tüm mağazalara ortak (`Inf/DependencyInjection/InfrastructureModule.cs:72-77`).
- **Banka formatı:** yalnız `AkbankCsvParser` (DI :61), `BankCode` ile seçilir (BankTransactionService.cs:34).
- **PreAllocation:** ödeme dağıtımı değil, alan **ön tahsisi**; bu alanın dışında.

## 2. Kural envanteri
| Kural | Nerede | Sınıf | Gerekçe |
|---|---|---|---|
| Ödeme tek kaleme yazılır; otomatik dağıtım/FIFO yok | PaymentService.cs:317+, :88-106 | ORTAK; otomatik dağıtım KURUM ADAYI | |
| Kısmi ödeme serbest, min tutar ve ondalık sınırı | PaymentBusinessRules.cs; OnlinePaymentBusinessRules.cs:13-31 | ORTAK; "kısmi yasak" KATEGORİ ADAYI | |
| Kullanılabilir = toplam − onaylı − bekleyen | ChargeLineItemRepository.cs:99-105 | ORTAK | |
| Onayda kalan borç aşılamaz | PaymentService.cs:236 | ORTAK | |
| Manuel ödeme onay ister; POS otomatik onaylı | PaymentService.cs:122; OnlinePaymentService.cs:252 | KATEGORİ ADAYI | Kamuda mutabakat/çift onay olabilir |
| Pending → Approved/Rejected; onaylı ödeme iptal/iade edilemez | Dom/Payments/PaymentStatusTransitionPolicy.cs | ORTAK (eksik özellik) | İade akışı yok |
| Ödenebilirlik | PaymentChargeEligibilityPolicy.cs | ORTAK | |
| Kiracı bildiriminde dekont zorunlu, kanal Havale/EFT/Nakit/Diğer | PaymentService.cs:133-141,178-183; TenantCharge/Details.cshtml ~:361-380 | KURUM ADAYI | |
| Gecikme = `today > DueDate`; kısmi ödenen Overdue olmaz | Dom/Charges/ChargeStatusPolicy.cs:14-27 | ORTAK; faiz KATEGORİ ADAYI | Faiz kodu yok; DESİS'te "Amme alacağı %3,7" (plan:229) |
| Ödeme No `ODM-000001` | Dom/Payments/PaymentNumberPolicy.cs | KURUM ADAYI (format) | |
| Mağaza yönlendirme | PaymentStoreResolver.cs; PaymentStoreUniquenessPolicy.cs | ORTAK mekanizma, veri kurum başına | |
| Sanal POS açık mı | `Payment.OnlinePaymentEnabled`, OnlinePaymentFeature.cs | AYAR | |
| Banka eşleşme toleransı (%2, 15 gün) | OperationalPolicySettings.cs:11-13; PaymentAllocationRepository.cs:283-326 | AYAR | |
| Eşleşme yalnız aynı mağaza hesabı, 1-1 | Dom/Banking/BankMatchingPolicy.cs; PaymentMatchConfiguration.cs:22-29 | ORTAK; çoklu eşleşme KURUM ADAYI | |
| Banka dosya formatı | AkbankCsvParser.cs:11-13 | Strateji (banka verisi), kurum dalı değil | |
| Borç hatırlatma e-postası | ChargeReminderService.cs:49-170 | Zamanlama AYAR, şablon KURUM ADAYI | |
| Makbuz/fatura/e-fatura | bulunamadı | Açık soru | |

**Tahsilatta fark tahmini:** bugün kuruma özel dallanma yok; kod farkı henüz kanıtlanmıyor. Somut veri farkı DESİS "mutabakat bekliyor" ve gecikme faizi. Farkların çoğu ayar/veriyle (mağaza, sağlayıcı, parser) çözülebilir görünüyor.

## 3. Gömülü kurum/kategori izleri
- DESİS aracı: `tools/KiraTakip.ExcelAktarim/DesisToolSetup.cs` POS'u kapatıyor. `Desis/DesisImportRules.cs:108-116` (G5), `DesisImporter.cs:912-937`, `DesisPlanModels.cs:67-80`. Runtime'da "mutabakat bekliyor" durumu yok, yalnız `Description` metni.
- `Web/Views/BankTransaction/Import.cshtml:5-7,53`: banka listesi view'a gömülü (yalnız Akbank).
- Yardım sayfalarında "teknopark yönetimi" metni.
- `Inf/Persistence/BranchDatabaseGuard.cs:11-19`: DB adları kodda.
- `DummyDepositRefundStatusService` her zaman true (ApplicationModule.cs:79): teminat iadesi gerçek entegrasyon bekliyor.

## 4. Base + hook önerisi
Önce ayar/veri yeterli mi bakılmalı. Gerçek davranış farkı için `PaymentService`'i kopyalamak yerine tek policy:
```
interface IPaymentPolicy   // açılışta kuruma göre tek kayıt
  IReadOnlySet<PaymentChannel> AllowedChannels(PaymentActor actor)
  bool IsReceiptRequired(PaymentChannel channel)
  PaymentStatus InitialStatus(PaymentSourceType source)
  void EnsureAmount(ChargeLineItemPaymentBalanceDto balance, decimal amount)
  void EnsureCanApprove(PaymentApprovalContext ctx)
  string FormatPaymentNo(int sequence)
```
Template method istenirse `PaymentService` hook'ları: `ValidateCreateAsync(PaymentDraft)`, `OnBeforeApproveAsync(...)`, `OnApprovedAsync(...)` (makbuz/muhasebe). Kilit, transaction, bakiye denetimi ve PaidAmount güncellemesi base'de **virtual olmamalı**.
- Önce tekleştirilecek ortak kod: `GeneratePaymentNoAsync` iki kopya (PaymentService.cs:285, OnlinePaymentService.cs sonu); ödeme oluşturma ve uygunluk denetimi üç yerde.
- Strateji (kardeş sınıflar, hepsi kayıtlı): `IOnlinePaymentProvider`, `IBankaHareketiParser` (`DisplayName`, `ColumnHelp` eklenirse view listesi DI'dan gelir). İleride `ILateFeeCalculator` (istenirse).
- `ProviderCode` ve `BankCode` seçimi mağaza/dosya düzeyinde kalmalı; kurum DI seçimine bağlanmamalı.

## 5. Ön yüz değişim noktaları
- Kanal listesi iki yerde sabit: `Web/Views/Payment/Create.cshtml:~18-21`, `Views/TenantCharge/Details.cshtml:~361-380`; etiket switch'i :223-231.
- Kiracı ekranı: dekont alanı, "Kart ile Öde" :327-333, `CanStartOnlinePayment` (TenantChargeController.cs:69,93).
- Banka import: Import.cshtml. Menü: `_Sidebar.cshtml:9,38-39,117,212,219`.
- Kapı: `RequireOnlinePaymentEnabledAttribute.cs` (AdminStore, Routing, BankTransaction, StartOnlinePayment); `OnlinePaymentReturn`'de yok.
- Ek durum ("Mutabakat bekliyor") istenirse Payment/Index, Details, TenantCharge, raporlar, Home etkilenir.

## 6. Riskler (mevcut kodda)
1. **POS bekleyen tutar bakiyeye girmiyor** (ChargeLineItemRepository.cs:103-105); `CompleteAsync` kalan borç denetimi yapmıyor (OnlinePaymentService.cs:240-256). Fazla tahsilat olabilir.
2. **Callback/arka plan sorgusu yok:** sekme kapanırsa para çekilmiş ama kayıtsız kalır (PROGRESS.md:46, İç Faz 8).
3. **Takılan deneme:** `HasActiveAttemptAsync` `SessionExpiresAt`'e bakmıyor (OnlinePaymentTransactionRepository.cs:12-16); `Unknown` sayılmıyor.
4. Sorgu sonucunda tutar karşılaştırması yok (:204-220).
5. **Ödeme No yarışı:** numaralar belleğe okunuyor (PaymentAllocationRepository.cs:345-350), kilit kalem bazlı; unique index ihlali.
6. **Banka import idempotent değil:** parser `BankReferenceNo` atamıyor (AkbankCsvParser.cs:47-56); aynı dosya iki kez yüklenir; okunamayan tarihli satır sessizce atlanır.
7. HTTP çağrısı DB transaction ve applock içinde (:77-108); retry çağrıyı tekrarlayabilir.
8. Çift dönüş RowVersion ile korunuyor görünüyor; testle doğrulanmadı.
9. Açılışta kurum seçimi: bilinmeyen/boş değerde uygulama açılmamalı; DB'deki kurum kimliğiyle eşleşme denetlenmeli; testler kurum başına parametreli; Excel aracı da aynı parametreyi almalı.

## 7. Açık sorular
1. Kamu tahsilatı nasıl gelir: POS, banka/e-tahsilat, strateji geliştirme/muhasebe onayı? DESİS aracının POS'u kapatması kalıcı mı?
2. Gecikme faizi (amme alacağı) hesaplanacak mı?
3. Kamuda kısmi ödeme, nakit ve dekontsuz bildirim kabul ediliyor mu?
4. "Mutabakat bekliyor" kalıcı bir durum mu olacak?
5. Toplu ödemenin birden çok borca dağıtımı gerekiyor mu?
6. Makbuz/e-fatura kimde? İade ve onaylı ödeme iptali gerekiyor mu?
7. Kurum başına ayrı DB ve dağıtım mı? Paratika ayarları kurum başına ayrı mı?
8. Hangi bankaların formatı gelecek?
9. `OnlinePaymentReturn` cross-site POST'ta oturum cookie'si gidiyor mu (SameSite)?
