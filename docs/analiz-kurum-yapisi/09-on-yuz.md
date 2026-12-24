# 09 — Ön yüz altyapısı

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; kanıtlar dosya:satır. Sentez: [00-sentez.md](00-sentez.md).
> Yollar `src\KiraTakip.Web\` köküne göredir. `App:` = `src\KiraTakip.Application\`.

## 1. Altyapı haritası
- **Layout'lar:** `Views\_ViewStart.cshtml:2` varsayılan `_Layout`. Kiracı portalı view'ları tek tek `Layout="_KiraciLayout"` atıyor (ör. `Views\TenantCharge\Details.cshtml:4`). `Views\Help\Index.cshtml:4` rol bazlı seçiyor. Account ve Error sayfaları `Layout=null`.
- **Menü:** `Views\Shared\_Sidebar.cshtml` (352 satır, elle yazılmış HTML, sabit `href`, görünürlük `HasModuleAccessAsync` ile, :69-247). Kiracı menüsü `_KiraciSidebar.cshtml:75-123`. Merkezi menü modeli yok.
- **Ortak bileşenler:** `TagHelpers\Uni\` içinde form, layout ve template tag helper'ları; template olanlar `Views\Shared\Uni\_*.cshtml` partial'larını ada göre render ediyor (`UniTemplateTagHelpers.cs:10-22, 136-455`). ViewComponent yok.
- **Enjeksiyon:** `Views\_ViewImports.cshtml:45-47` her view'a `PermissionService`, `Clock`, `OperationalPolicy` veriyor.
- **JS:** `wwwroot\js` içinde `uni-components.js`, `uni-space-tree-select.js`, `site.js` (store'lar :53, :89), `lease-*.js`. Sözleşme Alpine state'i büyük ölçüde view script partial'larında (`Views\Lease\_LeaseFormScripts.cshtml:75,114`).
- **CSS:** `wwwroot\css\tokens.css:6-87` tek renk/font kaynağı. Tailwind CDN'den, runtime config `Views\Shared\_BrandHead.cshtml:5-39`. Build adımı ve tailwind.config yok.
- **Metin:** resx, `IStringLocalizer`, `AddLocalization` yok. Türkçe metinler view, controller ve servislerde sabit.
- **View konumlandırma:** `IViewLocationExpander` ve `RazorViewEngineOptions` kullanımı yok.

## 2. Bugünkü koşullu görünürlük envanteri
**A. Sistem ayarı `OnlinePaymentEnabled`** (`App:Models\Settings\OperationalPolicySettings.cs:13`)
- `Views\Shared\_Sidebar.cshtml:9, 38-39, 117, 212, 219`; `Views\Home\Index.cshtml:324, 450, 765`; `Views\Report\Index.cshtml:9, 46`; `Views\Payment\Details.cshtml:12-14, 181`; `Views\AdminChargeType\Create.cshtml:46`
- `Views\TenantCharge\Details.cshtml:327, 402`: ViewModel bayrağı `CanStartOnlinePayment` (`Controllers\TenantChargeController.cs:69, 93`)
- Sunucu kapısı: `Authorization\RequireOnlinePaymentEnabledAttribute.cs:8-14` (404). Kurum modülleri için hazır örnek.

**B. Sistem ayarı `AnchoredMonthlyPeriods`** (`OperationalPolicySettings.cs:14`)
- `Views\Lease\_LeaseForm.cshtml:121-124`, `Views\Lease\GroupForm.cshtml:101-104`
- Controller ViewModel'e taşıyor: `LeaseController.cs:749, 849`, `LeaseController.Group.cs:425, 435` (`ILeaseService.GetFormSettings()`)
- Aynı ayar Application'da davranışı da değiştiriyor (ör. `App:Services\Leases\LeaseApplicationRules.cs:159`).

**C. Yetki:** sidebar'lar; view'larda `asp-permission` / `IsInRole` 26 dosyada 47 kullanım; `uni-form-actions` yetki servisi alıyor (`UniFormTagHelpers.cs:82`); `FormWritePermissionTagHelper.cs:12`.

**D. Veri/durum:** bedelsiz ve dönem (`Views\Lease\Details.cshtml:643, 704`), kiracı tipine göre belge filtresi (`Views\Shared\_BelgeEkleForm.cshtml:23, 70`), TÜFE/KDV Alpine görünürlüğü (`Lease\Details.cshtml:1042-1125`, `_LeaseForm.cshtml:144-150`).

## 3. Kuruma özel izler
- **Ürün adı "UniMulkTakip" sabit:** `_Layout.cshtml:6`, `_Sidebar.cshtml:54`, `_KiraciSidebar.cshtml:58`; `Views\Account\Login.cshtml:12,24`, `ForgotPassword.cshtml:11,23`, `Invite.cshtml:11,23`, `ResetPassword.cshtml:11,23`, `InviteError.cshtml:10`, `ResetPasswordError.cshtml:10`; `Views\Shared\Error.cshtml:12`, `Views\Help\Index.cshtml:57-58`, `Help\Sections\_TarifeHiyerarsisi.cshtml:16`; e-posta `EmailTemplates\DebtReminder.cshtml:19,75`, `Invitation.cshtml:10,19,26`, `SifreSifirlama.cshtml:19`; e-posta konuları C#'ta `App:Services\Charges\ChargeReminderService.cs:141`, `Identity\InvitationService.cs:323`, `Identity\PasswordResetService.cs:190`.
- **"teknopark" terimi** (arayüzde yalnız Help): `Help\Sections\_YonetimTasinmaz.cshtml:32`, `_YonetimKiraci.cshtml:15`, `_YonetimAnasayfa.cshtml:29`, `_TarifeHiyerarsisi.cshtml:23,107`, `_KiraciSozlesmeBorc.cshtml:60`, `_KiraciRezervasyonProfil.cshtml:41`.
- **Logo:** iki sidebar'da inline SVG (`_Sidebar.cshtml:48-51`, `_KiraciSidebar.cshtml:51`). `wwwroot\favicon.ico` 0 bayt. `wwwroot\images\help\*.png` tek set.
- **Seed:** `src\KiraTakip.Infrastructure\Persistence\Seeding\SeedDataService.cs:109-144` (`teknokent-*` merchant), `:245-247`; `SpaceSeedData.cs:16,125-152` (Ege adresleri).
- Gönderen adı yapılandırmadan (`Infrastructure\Notifications\SmtpMailService.cs:21`).
- Application `Settings`/`Authorization` klasörlerinde kurum/kategori kavramı yok.

## 4. Seçenekler
| Seçenek | Artı | Eksi | Uyum / React |
|---|---|---|---|
| (a) ViewLocationExpander, `Views/_Kurum/...` | Controller değişmeden tam override; Kurum → Kategori → Ortak zinciri kurulabilir | Kopyalanan view'lar sapar; ortak düzeltme override'a gitmez; dosya yoluna bakan mimari testler override'ı görmez (`tests\...\Architecture\Leases\LeaseReviewUiArchitectureTests.cs:10-24`, `BilledAreaUiArchitectureTests.cs:39-91`); mutlak yollu çağrılar expander'ı atlar (`Help\HelpSections.cs:9`, InvitationService.cs:315, PasswordResetService.cs:182, `Rendering\RazorViewToStringRenderer.cs:69-76`) | Zayıf; React'e taşınmaz |
| (b) partial/section hook | Küçük, yerel ek bloklar | Hook noktaları önceden bilinmeli; form alanı eklenince VM, validator, Alpine de değişir | Orta; React'te slot karşılığı var |
| (c) ViewModel/profil yetenek bayrakları | Mevcut desenle aynı (`CanStartOnlinePayment`, `AnchoredMonthlyPeriods`); test edilebilir; sunucuda zorlanabilir | Denetimsiz kalırsa `if` çoğalır | **En iyi**; API aynen döner |
| (d) kuruma özel ViewComponent | Kendi verisi olan büyük bloklar | Projede kullanım yok; Razor'a bağlı | Orta; veri Application'da kalırsa taşınır |
| (e) CSS token teması | Altyapı hazır: kurum başına `tokens.<kurum>.css` yalnız `--rgb-*`/font ezer, `_BrandHead.cshtml:4` sonrasına eklenir | E-posta hex'leri ve `tokens.css:85-86` SVG rengi ayrı ele alınmalı | **Çok iyi** |
| (f) metin kaynakları | Marka ve terim farkı tek yerde | 77 dosyada "Kiracı/Sözleşme/Tahakkuk" içeren 385 satır; tam lokalizasyon pahalı | Yalnız marka + küçük terim sözlüğü |

**Öneri: (c) + (e) + dar kapsamlı (f); (b)/(d) istisna; (a) genel mekanizma olmasın.**
1. Application'da MVC'den bağımsız `IInstitutionProfile`: kurum kodu, kategori, marka (ad, logo, tema), küçük terim sözlüğü, yetenek bayrakları. React'e "app-config" ucu olarak verilir.
2. Seçim appsettings'ten açılışta bir kez. `OperationalPolicy` ile karıştırılmamalı: o DB kaynaklı ve çalışırken yenileniyor (`IOperationalPolicyProvider.RefreshAsync`).
3. View'da `kurum == "Ege"` yasak, yalnız yetenek bayrağı; mimari testle zorlanır.
4. Modül kapatma tek yerden: menü, `asp-permission`, ana sayfa kartları ve sunucu 404 aynı kaynaktan. Admin bypass (`Authorization\AdminBypassHandler.cs`) kurum kapısını atlamamalı; yetkiden ayrı katman.
5. Sidebar önce tek bir menü tanımına (öğe: modül + gerekli yetenek) çevrilmeli.
6. Help: `HelpSections.cs:11-26` kayıtlarına yetenek/kurum filtresi, gerekirse bölüm bazında partial yolu.

## 5. Ortak kalması gerekenler
- Tüm `uni-*` tag helper'ları ve `Views\Shared\Uni\*`; `uni-components.js`, `uni-space-tree-select.js`, `datetime-picker.js`, `site.js`.
- `app.css`, token adları, `.card` / `.form-*` / tablo / toolbar / filtre sekmeleri / sayfalama.
- İki layout iskeleti, merkezi geri bildirim (`_Layout.cshtml:36-97`), `_ConfirmDialog`, `_DocumentPanel`, `_BelgeEkleForm`, `FormatHelpers`.
- Sözleşme formu adım iskeleti (`_LeaseStepHeader`, `lease-steps.js`). Fark blok düzeyinde eklenmeli, `_LeaseForm` kopyalanmamalı.

## 6. Riskler
- **View çoğalması:** en riskli dosyalar `Lease\Details` (1299 satır), `Space\Tree` (1219), `Home\Index` (982); özelleştirmeden önce bölünmeli.
- **Test:** `WebApplicationFactory` veya tarayıcı testi yok; mimari testler dosya metnine bakıyor. Her kurum profili için en az bir smoke render testi gerekir.
- **Alpine state:** Razor `@if` ile gizlenen alanın `x-model`/script tarafı kalırsa JS hatası veya varsayılan değerin POST edilmesi. Gizlenen alan sunucuda da reddedilmeli/yok sayılmalı.
- **Tutarlılık:** menü, ana sayfa, rapor ve yetki ağacı ayrı ayrı gizlenirse kaçak olur.
- **E-posta:** hex renk ve sabit marka; model üzerinden marka geçirilmeli.

## Açık sorular
1. Uygulama/marka adı kurum başına değişecek mi, "UniMulkTakip" ürün adı olarak mı kalacak? Logo dosyaları var mı?
2. Her kurum ayrı deployment ve ayrı DB mi?
3. "Kiracı", "Sözleşme", "Tahakkuk" gibi terimler kamuda değişiyor mu (tahsis, ecrimisil)?
4. `AnchoredMonthlyPeriods` ve `OnlinePaymentEnabled` DB ayarı mı kalacak, kurum profili mi belirleyecek?
5. Kurum farkı yeni alan gerektirdiğinde DB şeması tüm kurumlarda ortak mı kalacak?
6. Help ekran görüntüleri kuruma göre ayrı mı üretilecek?
