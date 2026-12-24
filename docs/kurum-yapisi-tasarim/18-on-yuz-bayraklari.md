# R8 — Ön yüz bayrakları (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Raporu olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> Kök: `src\`. `W\` = `KiraTakip.Web\`, `A\` = `KiraTakip.Application\`.

## (a) Bayrak × view

| Bayrak | View'daki yer | Nasıl doluyor |
|---|---|---|
| `AnchoredMonthlyPeriods` | `W\Views\Lease\_LeaseForm.cshtml:121-124`, `GroupForm.cshtml:101-104` | Servis DTO `LeaseFormSettingsDto` (`A\Services\Leases\LeaseService.cs:61-62`), sonra controller VM'e yazıyor (`LeaseController.cs:751,851`; `LeaseController.Group.cs:425,435`). Arayüz: `LeaseReviewViewModels.cs:22` |
| Dönem seçenekleri (1/3/12) | `_LeaseForm.cshtml:14-19` (sabit liste), select `:113-119` | View içinde sabit, bayrak yok. Sunucu kuralı üçünü de kabul ediyor (`KiraTakip.Domain\Leases\LeaseInputRules.cs:46`). Grup sözleşmesi zaten yalnız Aylık (`LeaseGroupService.cs:731`) |
| `CanStartOnlinePayment` | `TenantCharge\Details.cshtml:47,327,402`; `Index.cshtml:137,324,399` | Controller: ayar + yetki (`TenantChargeController.cs:69-70,93-94`) |
| `OnlinePaymentEnabled` | `Shared\_Sidebar.cshtml:9,38-39,117`; `Home\Index.cshtml:324,450,765`; `Report\Index.cshtml:9,46`; `Payment\Details.cshtml:12-14,181`; `AdminChargeType\Create.cshtml:46` | `_ViewImports.cshtml:47` inject, `OperationalPolicy.Current`. Sunucu kapısı: `W\Authorization\RequireOnlinePaymentEnabledAttribute.cs:8-14` |
| Kategori/sektör, form | `Tenant\_Form.cshtml:14,30-31,109-126` | `TenantController.cs:191-196`. Zorunluluk: `Validators\TenantFormViewModelValidator.cs:18-22`; `TenantController.cs:224` `TenantCategoryId!.Value` |
| Kategori/sektör, gösterim | `Tenant\Index.cshtml:37,61-63`; `Tenant\Details.cshtml:24-25,116-127`; `TenantProfile\Index.cshtml:26-32`; `Lease\Index.cshtml:113-115`; `Lease\Details.cshtml:165-167`; `TenantLease\Details.cshtml:100-102`; `ManualCharge\Index.cshtml:138-140`; `_LeaseForm.cshtml:12` | DTO adları. Çoğu boşsa gizleniyor |
| Kategori, tarife ekranları | `AdminRate\Detail.cshtml:39-65`; `Space\Tree.cshtml:79,835-1134` | `SpaceController.cs:86,141` ve VM |
| Kategori/sektör menüsü | `_Sidebar.cshtml:35-36,191-203` | Yalnız modül yetkisi |

Dönem tutarı gösterimleri veriden türüyor, bayrak gerekmiyor (`Lease\Index.cshtml:131`, `Details.cshtml:643,704`, `Tenant\Details.cshtml:140-148`).

## (b) Inject emsalleri
- `W\Views\_ViewImports.cshtml:45-47`: `PermissionService`, `Clock`, `OperationalPolicy` her view'a veriliyor.
- `IOperationalPolicyProvider` singleton (`KiraTakip.Infrastructure\DependencyInjection\InfrastructureModule.cs:60`), `.Current` ile ayar nesnesi veriyor. Profil için birebir emsal bu.
- `_Sidebar.cshtml:4-6`: UserManager, SignInManager, IUserRoleService. `_KiraciSidebar.cshtml:4-7`: ayrıca ITenantService, ICurrentUserContext.
- `ViewLocationExpander` yok, kurum profili tipi de henüz yok.

## (c) Marka sabitleri: tek kaynak yok
"UniMulkTakip" elle tekrarlanıyor:
- Layout/menü: `_Layout.cshtml:6`, `_Sidebar.cshtml:54`, `_KiraciSidebar.cshtml:58`, `Shared\Error.cshtml:12`
- Account: `Login.cshtml:12,24`, `ForgotPassword.cshtml:11,23`, `Invite.cshtml:11,23`, `ResetPassword.cshtml:11,23`, `InviteError.cshtml:10`, `ResetPasswordError.cshtml:10`
- Yardım: `Help\Index.cshtml:57-58`, `Help\Sections\_TarifeHiyerarsisi.cshtml:16`
- E-posta gövdesi: `Shared\EmailTemplates\DebtReminder.cshtml:19,75`, `Invitation.cshtml:10,19,26`, `SifreSifirlama.cshtml:19`
- E-posta konusu: `A\Services\Charges\ChargeReminderService.cs:141`, `Identity\InvitationService.cs:323`, `Identity\PasswordResetService.cs:190`
- Gönderen adı ayrı bir kaynak: `KiraTakip.Infrastructure\Configuration\Settings\SmtpSettings.cs:10`; yapılandırmada farklı değer var.

Diğerleri:
- Logo inline SVG (`_Sidebar.cshtml:48-51`, `_KiraciSidebar.cshtml:51`).
- "teknopark" terimi Help metinlerinde (ör. `_YonetimAnasayfa.cshtml:29`, `_YonetimKiraci.cshtml:15`).
- Renk/font tek kaynakta: `wwwroot\css\tokens.css`, `_BrandHead.cshtml:4`.

## (d) Kopyalar
1. `OnlinePaymentEnabled` 5 view'da ayrı ayrı `OperationalPolicy.Current` üzerinden okunuyor. Application'da hazır `IsOnlinePaymentEnabled()` var (`A\Services\Payments\OnlinePaymentFeature.cs:12`), view'lar kullanmıyor.
2. `CanStartOnlinePayment` ifadesi iki kez yazılmış (`TenantChargeController.cs:69-70,93-94`).
3. `AnchoredMonthlyPeriods` ataması 4 yerde; bilgi yazısı 2 view'da (`_LeaseForm:123`, `GroupForm:103`).
4. Marka adı (bölüm c).

## (e) Öneri
1. Application'da küçük bir `InstitutionUiDto`: `ProductName`, `AllowedBillingPeriods`, `ShowTenantCategory`, `ShowSector`. Açılışta bir kez kurulan singleton profilden gelsin.
2. `_ViewImports`'a tek `@inject` satırı. VM'lere ve controller'lara alan eklenmez. React'e geçişte aynı DTO bir app-config ucundan döner.
3. Mevcutlar yerinde kalsın: `AnchoredMonthlyPeriods` (DTO'da zaten var), `CanStartOnlinePayment` (kullanıcı yetkisine bağlı), `OperationalPolicy` (çalışırken yenilenen DB ayarı, profille karıştırılmamalı). Kamu yazıları için yeni bayrak gerekmiyor.
4. Dönem listesi `AllowedBillingPeriods`'tan üretilsin ve aynı liste sunucuda doğrulansın. Yalnız gizlemek yetmez. Taslak veya salt okunur ekranda kayıtlı değer listede yoksa yine gösterilmeli.
5. Kategori/sektör gizlenince validator ve servis de bayrağa uymalı. Kamu'da varsayılan kategori "Kiracı"; sunucu bunu atamalı. Kapalı ekranlara `RequireOnlinePaymentEnabled` benzeri sunucu kapısı konmalı.
6. Marka: view'lar ve C# e-posta konuları `ProductName`'i aynı profilden alsın. Arayüz katmanı, menü modeli veya yeni ViewComponent gerekmiyor.

Önceki analize (`docs\analiz-kurum-yapisi\09-on-yuz.md`) göre: öneriyle uyumlu; ayrı terim sözlüğü şimdilik eklenmemeli. `AnchoredMonthlyPeriods` davranış satırı `LeaseApplicationRules.cs:159` değil, `:400`.

## (f) Açık sorular
1. Özel'de tek seçenek (Aylık) varken dönem select'i gizlensin mi, tek seçenekle mi kalsın? Özel'de mevcut 3 aylık/yıllık kayıt var mı?
2. Kamu'da kategori sütunu, rozeti ve tarife matrisi başlığı tamamen gizlenecek mi, yoksa tek "Kiracı" satırı mı görünecek?
3. Ürün adı ve logo kuruma göre değişecek mi? Değişecekse e-posta gönderen adı da profile mi bağlanacak?
4. E-posta şablonlarında `@inject` kullanılacaksa `W\Rendering\RazorViewToStringRenderer.cs` yolunda çalıştığı doğrulanmalı; bakılmadı. Alternatif: marka adını e-posta modeliyle geçirmek.
