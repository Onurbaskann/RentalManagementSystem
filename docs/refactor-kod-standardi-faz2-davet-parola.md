# Faz 2 Davet ve Parola DTO dönüşüm planı

**Durum: BEKLET — controller doğrulama kuralı nedeniyle yeniden yazılacak.** [Araştırma ve revizyon yönü](refactor-controller-dogrulama-envanteri.md#davet-ve-parola-planının-yeniden-yazımı)

Uygulama tabanı `d5160d6` (`alan-hiyerarsisi`). Raporlama ve Ana Sayfa paketi Claude uygulama denetiminden **ONAY** aldı. Bu paket geçici listedeki 21 imzanın 6'sını kapsıyor. Claude plan denetimi ve Onur'un uygulama onayı bekleniyor.

| Adım | Kapsam | Dönüşen imza | Kalan geçici kayıt |
|---|---|---:|---:|
| A | Davet iptal ve yeniden gönderim | 2 | 19 |
| B | Davet doğrulama ve kabul | 2 | 17 |
| C | Parola sıfırlama doğrulama ve tamamlama | 2 | 15 |

## DTO eşlemeleri

| Mevcut Application imzası | Önerilen tek iş girdisi |
|---|---|
| `IInvitationService.CancelAsync(int invitationId, CancellationToken ct)` | `CancelInvitationInput(int InvitationId)` |
| `IInvitationService.ResendAsync(int invitationId, string invitedByUserId, CancellationToken ct)` | `ResendInvitationInput(int InvitationId, string InvitedByUserId)` |
| `IInvitationService.ValidateAsync(string token, CancellationToken ct)` | `ValidateInvitationInput(string Token)` |
| `IInvitationService.AcceptAsync(Invitation invitation, AcceptInput input, CancellationToken ct)` | Mevcut `AcceptInput(Invitation Invitation, string FullName, string Password)` |
| `IPasswordResetService.ValidateAsync(string token, CancellationToken ct)` | `ValidatePasswordResetInput(string Token)` |
| `IPasswordResetService.ResetPasswordAsync(PasswordResetRequest request, ResetPasswordInput input, CancellationToken ct)` | Mevcut `ResetPasswordInput(PasswordResetRequest Request, string NewPassword)` |

Altı tip `sealed record` olarak tanımlanır. Davet girdileri `KiraTakip.Models.Dtos.Invitation`, parola girdileri `KiraTakip.Models.Dtos.PasswordReset` altında yer alır. Her servis imzasında `CancellationToken ct = default` son parametre olarak kalır. Doğrulamanın tuple dönüşleri ve mevcut gönderim/istek DTO'ları korunur.

## Doğrulanmış entity'nin taşınması

`Invitation` ve `PasswordResetRequest`, ilgili POST isteğinde mevcut `ValidateAsync` çağrısının repository'den yüklediği, aynı scoped DbContext tarafından izlenen nesnelerdir. Controller, önce doğrulama sonucunu ve entity'nin varlığını kontrol eder. Sonra aynı referansı Application DTO'suna koyar. DTO, MVC formundan bind edilmez. Formdan yalnız mevcut token, ad ve parola alanları okunur. Yalnız kimlik taşıyan bir DTO bu iki akışta takip edilen entity'nin yeniden yüklenmesini gerektirirdi. Seçilen eşleme, POST başına mevcut doğrulama sorgusunu ve yazma metodunun mevcut sorgu sayısını korur.

Davet ve parola doğrulama metodları mevcut hash sorgusunu, durum kontrolünü, süre dolumunda `Expired` yazımını ve token doğrulama sırasını sürdürür. GET doğrulaması POST doğrulamasının yerini almaz. Anonim yollarda `IPermissionScopeReader` okunmaz. Entity, parola ve token değerleri yeni log veya audit girdilerine taşınmaz.

## A · Davet iptal ve yeniden gönderim

- `AdminUserService` ve `TenantUserService`, mevcut hedef ve kapsam kontrollerinden sonra iç DTO'ları oluşturur. Kiracı kontrolü ve `TENANT_INVITATION_NOT_FOUND` kodu çağıranda kalır. İç servis mevcut `GetByIdAsync` sorgularını kullanır. Yeniden gönderen kullanıcı mevcut `ResentByUserId` değerinden taşınır. [Admin kullanıcı](../src/KiraTakip.Application/Services/Identity/AdminUserService.cs#L229) · [Kiracı kullanıcısı](../src/KiraTakip.Application/Services/Tenants/TenantUserService.cs#L118)
- İptalin transaction ve audit davranışını koru. Yeniden gönderimin durum ve cooldown kontrolleri, yeni token üretilmesi, kaydetme → e-posta → audit sırası korunur. `RecordingInvitationService` yeni DTO'lardan kimliği ve göndereni kaydeder. Mevcut admin ve kiracı kapsam testlerinde ulaşılan çağrı için iki alanı da doğrula.
- Kabul testleri `AdminUserScopeTests`, `TenantUserScopeTests`, `InvitationLifecyclePolicyTests` ve `AuditArchitectureTests`.

## B · Davet doğrulama ve kabul

- `AccountController.Invite` GET ve POST çağrıları `ValidateInvitationInput` oluşturur. POST, doğrulama başarısından sonra takip edilen daveti `AcceptInput` ile iletir. Geçersiz bağlantı görünümü, `FullName` ModelState alanı, başarılı giriş ve kullanıcı türüne göre yönlendirme korunur. [Invite action'ları](../src/KiraTakip.Web/Controllers/AccountController.cs#L146)
- `AcceptAsync` üzerinde `[Transactional]` kalır. Rol ve kiracı uyumu kontrolleri, kapsam atamaları, kabul durumu ve audit olayları mevcut sırada çalışır. Scope cache invalidation commit sonrasına bağlı kalır. Çağrıları `IdentityInputRulesServiceTests`, `RoleAssignmentSecurityTests`, `ScopeCacheAfterCommitTests`, `TokenExpiryBusinessTimeTests` ve `RecordingInvitationService` içinde güncelle. Controller regresyonunda başarılı POST'un doğrulamadan dönen **aynı** entity'yi DTO ile ilettiğini ve başarısız doğrulamadan sonra kabul çağrısı yapılmadığını doğrula.
- Kabul testleri önceki dört test sınıfı, `InvitationLifecyclePolicyTests` ve yeni controller regresyonu.

## C · Parola sıfırlama doğrulama ve tamamlama

- `AccountController.ResetPassword` GET ve POST, `ValidatePasswordResetInput` kullanır. Başarılı POST doğrulamasında dönen takip edilen istek `ResetPasswordInput` ile taşınır. Başarısız doğrulama, başarısız parola değişikliği ve başarılı işlem için mevcut view ve ModelState davranışı korunur. `ForgotPassword` mevcut `RequestInput` ile devam eder. [ResetPassword action'ları](../src/KiraTakip.Web/Controllers/AccountController.cs#L227)
- `ResetPasswordAsync` transaction sınırı, Identity işlemi başarılı olduktan sonra `Used` ve `UsedAt` yazılması, kaydetme, security stamp güncellemesi ve audit sırası korunur. Yeni hedefli regresyon, başarılı yazımdan sonra aynı bağlantının yeniden doğrulanamadığını ve başarısız Identity işleminde isteğin kullanılabilir kaldığını doğrular.
- Kabul testleri `PasswordResetLifecyclePolicyTests`, `TokenExpiryBusinessTimeTests` ve yeni parola sıfırlama regresyonu.

## Paket kapanışı

1. Her adımda çözümü derle ve adımın kabul testlerine `ServiceInputArchitectureTests` ekle. Geçici listeden yalnız adımın satırlarını çıkar. Kapanışta `PermissionScopeArchitectureTests`, `DependencyInjectionArchitectureTests`, `TransactionalProxyResolutionTests` ve `AuditArchitectureTests` çalışır. DB kullanan testler `DBTeknoPark_Test` guard'ından geçer.
2. Tüketicileri derleme ve isim taramasıyla doğrula. `AccountController` action imzaları, route, `AllowAnonymous`, antiforgery, repository imzaları, hata mesajları ve transaction/audit sırası taban commit ile karşılaştırılır.
3. Test filtrelerini, başarılı ve başarısız sayılarını ve `21 → 19 → 17 → 15` ilerleyişinin kanıtını plan kaydına ekle. Uygulama Claude denetimine bu kayıtla gider.
