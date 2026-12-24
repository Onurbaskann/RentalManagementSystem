# R4 — Ödeme, online ödeme, mağaza, banka (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> Kısaltma: A=src/KiraTakip.Application, W=src/KiraTakip.Web.

## (a) Payment.OnlinePaymentEnabled

| Katman | Yer | Etki |
|---|---|---|
| Tanım | A/Settings/SystemSettingDefinitions.cs:34, 94-96, 266 | Varsayılan true, ayar ekranında düzenlenir |
| Model / sağlayıcı | A/Models/Settings/OperationalPolicySettings.cs:13; src/KiraTakip.Infrastructure/Settings/OperationalPolicyProvider.cs:9 | |
| Yardımcı | A/Services/Payments/OnlinePaymentFeature.cs:12-16 | `IsOnlinePaymentEnabled` / `Ensure...` (Conflict) |
| Web filtresi | W/Authorization/RequireOnlinePaymentEnabledAttribute.cs:9-20 | AdminStoreController.cs:14, AdminPaymentStoreRoutingController.cs:14, BankTransactionController.cs:18, TenantChargeController.cs:133 |
| Banka servisi | A/Services/Banking/BankTransactionService.cs:33, 105, 155 | Import, Match, Unmatch |
| Mağaza / yönlendirme | StoreService.cs:33,58,79,88,127; PaymentStoreRoutingService.cs:56,82 | |
| Ödeme | OnlinePaymentService.cs:41; PaymentService.cs:301 (mağazasız kayıt), :334 (Card reddi) | |
| Diğer servisler | ChargeTypeService.cs:104,155; LeaseRateFreezeService.cs:257 | Varsayılan mağaza zorunluluğu / uyarı |
| Ayar açılınca | SystemSettingService.cs:139, 155-158 | Yönlendirmesi eksik borç tipi uyarısı |
| Kiracı portalı | TenantChargeController.cs:69, 93 -> `CanStartOnlinePayment`; TenantCharge/Details.cshtml:47,327,402; Index.cshtml:137,324,399 | |
| Rapor | ReportController.cs:33; Report/Index.cshtml:9, 46 | |
| Menü | W/Views/Shared/_Sidebar.cshtml:9, 38-39, 117-119, 212-221 | |
| Ana sayfa | W/Views/Home/Index.cshtml:324, 450, 765 | |
| Diğer view | Payment/Details.cshtml:12-14, 181; AdminChargeType/Create.cshtml:46 | |
| Araç | tools/KiraTakip.ExcelAktarim/DesisToolSetup.cs:32, 42 | Ayarı false yapar |
| Hosted service | yok | WebModule.cs:78-80: üç servis rezervasyon, sözleşme, ön tahsis; ödemeyle ilgili değil |

Kapısız kalanlar:
- `OnlinePaymentReturn` (TenantChargeController.cs:163) ve `CompleteAsync`. Yoldaki ödemenin sonuçlanması için böyle kalmalı.
- `HomeDashboardService.cs:170` eşleşmemiş banka sayısını her durumda sorguluyor (yalnız view gizliyor).
- Yardım sayfaları (Views/Help/Sections/_YonetimFinans, _YonetimParametre, _KiraciSozlesmeBorc, _RenkKodlari, _YonetimRapor, _YonetimAnasayfa) mağaza/POS/banka metnini koşulsuz gösteriyor.
- Payment/Index.cshtml:117 "Sanal POS" etiketi geçmiş veri için, kalmalı.

## (b) Modül yüzeyi

| Modül | Controller | İzinler (A/Authorization/PermissionCatalog.cs) | Menü / diğer |
|---|---|---|---|
| Online ödeme (POS) | TenantCharge.StartOnlinePayment + OnlinePaymentReturn | TenantPortal.Payment.StartOnline (:304) | Kiracı "Kart ile Öde" |
| Mağaza | AdminStoreController (`/Admin/Store`) | Store.* (:132-139, :366) | Sidebar:212; ana sayfa "Mağaza" sekmesi; rapor mağaza filtresi |
| Yönlendirme | AdminPaymentStoreRoutingController | PaymentRouting.* (:144-148, :367) | Sidebar:219; borç tipi formu ve aktivasyon kuralı |
| Banka hareketleri | BankTransactionController (`/BankTransaction`) | Ayrı modül değil: Payment.ImportBankStatement / Match / Unmatch / RemovePaymentMatch (:116-119); GET'ler Payment.Module ister | Sidebar:117; ana sayfa kartı :324 ve kısayol :765; Payment/Details eşleşme paneli :181-222 |

- Rol/izin ekranı bu anahtara bakmıyor görünüyor: katalogda koşul yok. Kapalı modülün izinleri listede kalır (rol ekranı view'ı ayrıca okunmadı).
- Banka mağazaya bağımlı: import `StoreId` istiyor (A/Models/DTOs/BankTransaction/BankTransactionInputs.cs:5). "Banka açık, mağaza kapalı" bugünkü modelde mümkün değil.

## (c) Tahsilatta kuruma göre kural kanıtı: YOK
- Manuel ödeme ve kiracı bildirimi her zaman `PendingApproval` (PaymentService.cs:121, 199). POS doğrudan `Approved` (OnlinePaymentService.cs:252). Kurum dalı yok.
- Onay ve ret tek geçiş politikasıyla yürüyor (PaymentService.cs:228, 272).
- DESİS'teki tek çalışma zamanı farkı POS'un kapatılması (DesisToolSetup.cs:32), yani ayar verisi.
- Dağıtım: ödeme tek kaleme yazılıyor, FIFO yok. Kurum farkı kanıtı yok.

Kanal ve banka listeleri (ayardan gelmiyor):
- Kanal enum'u: src/KiraTakip.Domain/Models/Enums/Enums.cs:70-77.
- Yönetici listesi view'a gömülü: Payment/Create.cshtml:18-21.
- Kiracı radyoları gömülü: TenantCharge/Details.cshtml:361-373. Etiket switch'i :223-227.
- Sunucu yalnız `IsDefinedEnum` denetliyor (src/KiraTakip.Domain/Payments/PaymentInputRules.cs:27), ek olarak POS kapalıyken Card reddi (PaymentService.cs:334).
- **Yan bulgu (doğrulanmadı):** POS açıkken elle hazırlanmış bir POST ile manuel ödeme ya da kiracı bildirimi `Card` kanalıyla kaydedilebilir (PaymentService.cs:79, 132 aynı denetimi kullanıyor).
- Banka listesi view'a gömülü: BankTransaction/Import.cshtml:7 (yalnız AKBANK). Parser'lar DI'dan: InfrastructureModule.cs:61, BankTransactionService.cs:23.

## (d) Öneri

**`IPaymentPolicy` şimdi gerekli değil.** Fark kanıtı yok; önceki rapordaki altı üyeli arayüz spekülatif. İlk gerçek davranış farkında, yalnız o kural için küçük bir arayüz eklenmeli.

**Yetenek / ayar ayrımı**
- Etkin değer = `profil yeteneği && ayar`.
- En küçük değişiklik bunu `OperationalPolicyProvider` içinde birleştirmek. `Current.OnlinePaymentEnabled` etkin değeri döndürür, mevcut servis ve view okuyucuları değişmez.
- Ek olarak: yetenek yoksa ayar ekranında satır gizlenmeli ve güncellenmesi reddedilmeli; izin ekranı ve yardım metni filtrelenmeli.
- DESİS aracı yetenekten yoksun bir profille çalışacaksa `DisableOnlinePaymentAsync` gereksizleşir.

**Filtre (RequireModule)**
- Bugün `NotFoundResult` (404) dönüyor (RequireOnlinePaymentEnabledAttribute.cs:14-17).
- Action filter olduğu için authorization'dan sonra çalışır: yetkili kullanıcı (süper yönetici dahil) 404 alır, oturumsuz kullanıcı login'e gider, izinsiz kullanıcı 404 yerine erişim reddi alır. "Herkese 404" için filtre daha erken (`IAuthorizationFilter` / middleware) çalışmalı ya da controller'lar açılışta uygulama modelinden çıkarılmalı (ikincisi yalnız yetenek için uygun).
- Genelleme: `[RequireModule(AppModule.OnlinePayment)]` + tek bir `IsEnabled(AppModule)`. Enum'a yalnız gerçekten kapatılacak modüller girmeli. tests/KiraTakip.Tests/Unit/Payments/RequireOnlinePaymentEnabledAttributeTests.cs güncellenir.

## (e) Açık sorular
1. Kamuda POS kapalıyken banka hareketleri/mutabakat isteniyor mu? İsteniyorsa banka ayrı yetenek olmalı ve `StoreId` bağımlılığı çözülmeli.
2. Kamuda POS yeteneği hiç mi yok, yoksa sonradan ayardan açılabilmeli mi?
3. "Kapalı modül 404" izinsiz kullanıcı için de şart mı?
4. Kamuda nakit/"Diğer" kanalı, kiracı dekont bildirimi ya da farklı onay adımı olacak mı? Bilinmeden arayüz açılmamalı.
5. Kapalı modülün geçmiş verisi (hedef mağaza, eşleşmeler) Payment/Details'te görünmeye devam etsin mi?
