# Katman sınırı Paket 2 · Davet ve parola token komutları

**Durum: Uygulandı (2026-12-17).** Faz A Codex, davet B–C ve parola fazı Claude. Commit yok; tam test paketi Onur kararıyla koşulmadı. Ayrıntı: [Uygulama doğrulaması](#uygulama-doğrulaması--2026-12-17). Taban `934d46a` (`alan-hiyerarsisi`).

## Servis sözleşmesi

| Giriş | Tek iş DTO’su | Sonuç |
|---|---|---|
| `IInvitationService.CancelAsync` | `CancelInvitationInput(InvitationId)` | Mevcut durum geçişi, hata ve audit. |
| `IInvitationService.ResendAsync` | `ResendInvitationInput(InvitationId)` | Mevcut cooldown, yeni token üretimi, e-posta ve audit. Gönderen oturumdan alınır. |
| `IInvitationService.ValidateAsync` | `ValidateInvitationInput(Token)` | Typed doğrulama sonucu. Başarılı davet önizlemesinde yalnız `Email` ve `FullName`. |
| `IInvitationService.AcceptAsync` | `AcceptInput(Token, FullName, Password, PasswordConfirm)` | Başarıda `UserId` ve `UserType`. Beklenen token reddinde neden ve mevcut mesaj. Eksik veya farklı teyitte `PasswordConfirm` alan hatası. |
| `IPasswordResetService.ValidateAsync` | `ValidatePasswordResetInput(Token)` | Typed doğrulama sonucu. Form gösterimi için durum ve mevcut mesaj. |
| `IPasswordResetService.ResetPasswordAsync` | `ResetPasswordInput(Token, NewPassword, PasswordConfirm)` | Başarı, token reddi veya parola değişikliği reddi. Eksik veya farklı teyitte `PasswordConfirm` alan hatası. |

Yeni ve değişen Input tipleri ilgili `Models/DTOs/Invitation` ve `Models/DTOs/PasswordReset` klasörlerinde. `CancellationToken` son teknik parametre olarak kalır. Sonuçlarda token, parola veya entity bulunmaz. Davet ve parola için mevcut lifecycle policy’leri kullanılır. Beklenen geçersiz, kullanılmış, iptal ve süresi dolmuş sonuçlar exception yerine sonuç tipine eşlenir. Davet `FullName` alan hatası ve mevcut rol/Identity iş hatalarının MVC eşlemesi korunur. [IInvitationService.cs](../src/KiraTakip.Application/Services/Interfaces/Identity/IInvitationService.cs) · [IPasswordResetService.cs](../src/KiraTakip.Application/Services/Interfaces/Identity/IPasswordResetService.cs)

## A · İptal ve yeniden gönderim

- `AdminUserService` ve `TenantUserService` mevcut internal/tenant hedefi, aktör kapsamı ve `TENANT_INVITATION_NOT_FOUND` davranışını korur. Bu yolların ön okuması davet nesnesini DbContext’e track etmemeli. Mevcut `GetInternalByIdAsync` ve `GetByIdAndTenantIdAsync` tüketicileri taranıp salt okuma sorgularına geçirilir. İç yazma use case’i kilitten sonra güncel kaydı yükler. [AdminUserService.cs:229](../src/KiraTakip.Application/Services/Identity/AdminUserService.cs#L229) · [TenantUserService.cs:118](../src/KiraTakip.Application/Services/Tenants/TenantUserService.cs#L118) · [InvitationRepository.cs:42](../src/KiraTakip.Infrastructure/Persistence/Repositories/Identity/InvitationRepository.cs#L42)
- `ResendAdminUserInvitationInput` ve `ResendTenantInvitationInput` içindeki `ResentByUserId` kaldırılır. `AdminUserController`, `AdminTenantUserController` ve `TenantUserController` yalnız hedef kimlikleri geçirir. `InvitationService.ResendAsync`, kapsamı doğrulanmış bu çağrıda göndereni `ICurrentUserContext.UserId` üzerinden alır. Aktör eksikse yazım reddedilir. Davet kabulünde rol ataması için kaynak, davet kaydındaki `InvitedByUserId` olmaya devam eder. [InvitationService.cs:156](../src/KiraTakip.Application/Services/Identity/InvitationService.cs#L156) · [ICurrentUserContext.cs](../src/KiraTakip.Application/Services/Interfaces/Identity/ICurrentUserContext.cs)
- İptal mevcut `[Transactional]` girişinde kalır. İki yeniden gönderim yolunda da `IUnitOfWork.ExecuteInTransactionAsync` içinde davet kilidini al, güncel durum ve cooldown’u değerlendir, yeni token hash’i ile `Pending` durumunu kaydet. E-posta ve audit bu iç bloğun dönüşünden sonra mevcut sırayla çalışır. Gerçek commit sınırı çağırana göre değişir. [InvitationService.cs:209](../src/KiraTakip.Application/Services/Identity/InvitationService.cs#L209) · [UnitOfWork.cs:25](../src/KiraTakip.Infrastructure/Persistence/UnitOfWork.cs#L25)
  - **Admin yolu:** `AdminUserService.ResendInvitationAsync` dış transaction açmaz. İç işlem token yazımını commit eder ve kilidi bırakır. Sonra e-posta, ardından audit gelir. E-posta hatasında yeni token hash’i kalıcı kalır ve başarı auditi yazılmaz. [AdminUserService.cs:239](../src/KiraTakip.Application/Services/Identity/AdminUserService.cs#L239)
  - **Kiracı yolu:** `TenantUserService` bir `ITransactionalService`. İç işlem dış transaction’a katılır. Mevcut davranış korunur. E-posta ve ardından audit, dış commit’ten önce çalışır. Kilit dış transaction bitene kadar tutulur. Mail veya audit hatası dış transaction’ı rollback eder. Gönderim başarılı olup sonraki audit veya commit başarısız olursa, gönderilmiş e-posta geri alınamaz ve yeni hash kalıcılaşmaz. [TenantUserService.cs:51](../src/KiraTakip.Application/Services/Tenants/TenantUserService.cs#L51) · [TenantUserService.cs:130](../src/KiraTakip.Application/Services/Tenants/TenantUserService.cs#L130) · [TransactionInterceptor.cs:136](../src/KiraTakip.Infrastructure/Transactions/TransactionInterceptor.cs#L136)

## B · Tek tüketim ve süre dolumu

**Önerilen mekanizma** · SQL Server transaction sahipli uygulama kilidi. Projedeki repository kilit desenini Identity repository’lerinde kullan. Kilit anahtarı kayıt türü ve dahili kayıt ID’sinden üretilir. Davet ve parola isteği ayrı anahtar alanlarına sahip olur. Ham token ve hash log, audit veya kilit anahtarında yer almaz. Kilit alınamazsa işleme devam edilmez. Şema değişikliği gerektirmez. [ReservationRepository.cs:263](../src/KiraTakip.Infrastructure/Persistence/Repositories/Reservations/ReservationRepository.cs#L263)

1. GET doğrulaması ve POST yazma komutu token boşluk kontrolünden sonra mevcut hash ile eşleşen ID’yi tracking olmadan çözsün. Transaction içinde ID için kilit al. Kilitten sonra aynı repository filtre semantiğiyle taze kayıt yükle ve hash’in hâlâ aynı olduğunu doğrula. Lifecycle, `IBusinessClock` ve token doğrulaması bu taze kayıt üzerinden çalışır. Davet iptal ve yeniden gönderim yolları aynı davet ID kilidini alır. Böylece eski token ile başlayan bir okuma, resend sonrası yeni token’a ait durumu yazamaz. [InvitationRepository.cs:53](../src/KiraTakip.Infrastructure/Persistence/Repositories/Identity/InvitationRepository.cs#L53) · [PasswordResetRequestRepository.cs:17](../src/KiraTakip.Infrastructure/Persistence/Repositories/Identity/PasswordResetRequestRepository.cs#L17)
2. Mevcut `AcceptAsync` ve `ResetPasswordAsync` transaction proxy sınırlarını koru. GET’in süresi dolan kaydı yazabildiği mevcut davranış için `ValidateAsync` çağrısı da aynı transaction/kilit protokolünü kullanır. POST, GET metodunu çağırmadan iç doğrulama yordamını ortak kullanır. `Expired` yazımı sonrası beklenen ret sonucu normal dönüşle commit edilir. Terminal durum ve geçersiz token sonuçlarında kullanıcı, parola veya başarı auditi yazılmaz. Mevcut süre sınırı davranışı ve imza/amaç kontrolü korunur. [InvitationService.cs:80](../src/KiraTakip.Application/Services/Identity/InvitationService.cs#L80) · [PasswordResetService.cs:77](../src/KiraTakip.Application/Services/Identity/PasswordResetService.cs#L77) · [TransactionInterceptor.cs:102](../src/KiraTakip.Infrastructure/Transactions/TransactionInterceptor.cs#L102)
3. Davette mevcut rol/kiracı uyumu, kullanıcı oluşturma, rol/kapsam atama, `Accepted` kaydı ve başarı auditi aynı transaction’da kalır. Scope cache invalidation commit’ten sonra yürür. Parola resetinde Identity başarılıysa `Used`/`UsedAt`, security stamp ve audit aynı transaction’da tamamlanır. Başarısız Identity reseti isteği kullanılabilir bırakır. Başarılı parola yazımından sonraki stamp veya audit hatasında rollback beklenir. Stamp hata sonucunun açıkça kontrol edilmesi bu planın onaya sunulan davranış kararıdır. DI üzerinden aynı scoped `ApplicationDbContext` kullanımı ve rollback testle doğrulanır. [InvitationService.cs:110](../src/KiraTakip.Application/Services/Identity/InvitationService.cs#L110) · [PasswordResetService.cs:105](../src/KiraTakip.Application/Services/Identity/PasswordResetService.cs#L105) · [IdentityModule.cs:29](../src/KiraTakip.Web/DependencyInjection/IdentityModule.cs#L29)

## C · MVC eşlemesi ve kapsam sınırı

- `AccountController` GET token’ı sorgu DTO’su ile iletir. Boş GET token için mevcut `400`, diğer reddetmelerde `InviteError` / `ResetPasswordError` korunur. POST, geçerli modelin `PasswordConfirm` alanını da ilgili DTO’ya geçirir ve yalnız bir Application komutu çağırır. Beklenen token reddini mevcut hata view’ına, form/Identity hatasını mevcut ModelState akışına eşler. Servisin `PasswordConfirm` alan hatasını aynı anahtarla ModelState’e ekler ve formu yeniden gösterir. Başarılı parola reseti aynı view’daki başarı işaretini kullanır. [AccountController.cs:146](../src/KiraTakip.Web/Controllers/AccountController.cs#L146) · [AccountController.cs:227](../src/KiraTakip.Web/Controllers/AccountController.cs#L227)
- Davet başarılı olup transaction commit edildikten sonra Web, dönen `UserId` ile `UserManager` üzerinden kullanıcıyı alır ve mevcut `SignInManager` ile cookie oluşturur. Mevcut tenant/ana sayfa yönlendirmesi `UserType` üzerinden korunur. Kullanıcı okunamazsa güvenli hata gösterilir ve kabul komutu yeniden çağrılmaz. Cookie oluşturma transaction dışında kalır.
- Route, `[AllowAnonymous]` ve POST antiforgery korunur. Form validator’ları mevcut parola teyidini yapar. Servis aynı teyidi [Ş2 kararına](#ş2--parola-teyidi-için-onur-kararı) göre denetler. Davette ad zorunluluğu ve uzunluğu için mevcut guard, parola kabulü için Identity policy’si kullanılır. `ForgotPassword.RequestAsync` giriş doğrulaması, pasif login hesabının kararı ve Paket 3 izin çözümü denetim raporundaki ayrı kapsamlarında kalır. Anonim kabul ve reset `IPermissionScopeReader` okumaz.

### Ş2 · Parola teyidi için Onur kararı

**Onur kararı (2026-12-16) · Seçenek 1.** Parola teyidi hem formda hem serviste yapılır. İki komut DTO’su da `PasswordConfirm` alır. MVC dışındaki çağıranlar ve gelecekteki API istemcileri de teyidi gönderir. [CLAUDE.md:127](../CLAUDE.md#L127) · [InviteAcceptViewModelValidator.cs:23](../src/KiraTakip.Web/Validators/InviteAcceptViewModelValidator.cs#L23) · [ResetPasswordViewModelValidator.cs:17](../src/KiraTakip.Web/Validators/ResetPasswordViewModelValidator.cs#L17)

`AcceptAsync` girişinde `Password` ile, `ResetPasswordAsync` girişinde `NewPassword` ile `PasswordConfirm` karşılaştırılır. Bu kontrol token’ın durumunu yazabilen lifecycle adımından, token tüketiminden ve Identity yazımından önce çalışır. Eksik veya farklı teyit `PasswordConfirm` alan hatası üretir. Bu yolda `Expired` dahil hiçbir token durumu yazılmaz.

## Kabul, geçici liste ve geri dönüş

| Kanıt | Beklenen sonuç |
|---|---|
| İki ayrı DI scope ile aynı davet ve aynı reset token’ı | Her senaryoda tek başarılı commit, tek terminal yazım ve tek başarı auditi. İkinci çağrı kullanılmış/işlenmiş sonucu alır. Davette tek kullanıcı oluşturulur, resette yalnız kazanan parola yürür. |
| Davet kabulü ile iptal/yeniden gönderim yarışı | Kilit sırasına göre yalnız geçerli geçiş gerçekleşir. İptal veya resend önceyse eski bağlantı kabul edilemez. Kabul önceyse iptal/resend reddedilir. |
| GET/POST expired ve resend yarışı | `Expired` durumu ayrı scope’tan okunur. Eski token’a ait geç gelen GET veya POST, yenilenmiş kaydı `Expired` yapamaz. Mevcut mesaj, cutoff ve cooldown korunur. |
| Eksik veya farklı `PasswordConfirm` | İki komut doğrudan servis testinde ayrı ayrı `PasswordConfirm` alan hatası verir. Davette kullanıcı oluşmaz, resette parola değişmez ve token durumu korunur. Süresi geçmiş `Pending` kayıtla da dene. Teyit hatasında `Expired` yazılmadığını yeni scope’tan doğrula. MVC eşlemesi aynı alan anahtarıyla formu döner. |
| Rol atama, Identity, stamp veya audit hatası | Başarı durumu ve audit kalmaz. Rol/audit hatasında yeni kullanıcı rollback olur. Reset reddi token’ı tüketmez. Stamp/audit hatasında ilk parola ve token durumu gözlemlenebilir. Scope cache invalidation rollback’te yayımlanmaz. |
| Admin resend | Mail çağrısı sırasında ayrı scope yeni hash’i ve `Pending` durumunu okuyabilir. Mail başarılıysa audit daha sonra yazılır. Mail hatasında yeni hash kalıcı kalır ve başarı auditi yoktur. |
| Kiracı resend | Mail çağrısı sırasında dış transaction açık ve davet kilidi tutuluyor. Başarıda token durumu ve audit dış commit ile kalıcılaşır. Mail hatasında önceki hash/durum korunur ve başarı auditi yoktur. |
| MVC ve yetki kapsamı | POST bir komut çağırır. Token reddinde cookie oluşmaz. Davet, reset, internal ve tenant resend/iptal akışları mevcut yetki, view ve redirect sözleşmesini korur. Yeniden gönderen oturumdan gelir. |

Mevcut `InvitationLifecyclePolicyTests`, `PasswordResetLifecyclePolicyTests`, `IdentityInputRulesServiceTests`, `RoleAssignmentSecurityTests`, `ScopeCacheAfterCommitTests`, `TokenExpiryBusinessTimeTests`, `AdminUserScopeTests`, `TenantUserScopeTests` ve `TenantVisibilityTests` ile başla. Yarış ve rollback regresyonlarını mevcut `ConcurrencyTestHarness` ve DI scope deseniyle yaz. `RecordingInvitationService` ve diğer test fake’lerini DTO ve sonuçlara geçir. `AuditArchitectureTests`, `PermissionScopeArchitectureTests`, `DependencyInjectionArchitectureTests` ve `TransactionalProxyResolutionTests` ile yürütme sınırlarını doğrula.

**Ş3 · Gerçek servis testlerinin token kurulumu**

- İki testte de `Pending` daveti bir hazırlık DbContext’inde kaydet ve ID’yi al. Gerçek `ISecureTokenService` ile aynı ID ve davet amacı (`invite`) için token üret. `TokenHash` ve iş saatine çevrilmiş `ExpiresAt` değerlerini kaydet. Test çağrısının kullandığı doğrulayıcı aynı test yapılandırmasıyla çalışsın. Komutu yeni scope’tan ham token ve eşleşen `Password` / `PasswordConfirm` değerleriyle çağır. Hazırlanan daveti test temizliğine ekle. [ISecureTokenService.cs:5](../src/KiraTakip.Application/Services/Interfaces/Identity/ISecureTokenService.cs#L5) · [TokenExpiryBusinessTimeTests.cs:28](../tests/KiraTakip.Tests/Integration/Identity/TokenExpiryBusinessTimeTests.cs#L28)
- `RoleAssignmentSecurityTests.AcceptAsync_WhenRoleAssignmentFails_RollsBackCreatedUser` içinde Castle proxy ve `TransactionInterceptor` kalsın. Geçerli token’ın rol atama adımına ulaştığını beklenen hata ile doğrula. Ardından taze context’te yeni kullanıcının oluşmadığını ve davetin `Pending` kaldığını doğrula. Aynı imzayı kullanan rol senaryoları için de geçerli token hazırla, böylece erken token reddi rol guard’ı testinin yerine geçmesin. [RoleAssignmentSecurityTests.cs:1472](../tests/KiraTakip.Tests/Architecture/Tenants/RoleAssignmentSecurityTests.cs#L1472)
- `ScopeCacheAfterCommitTests.InvitationAccept_NewUser_InvalidatesAfterCommit` içinde tracked entity ön okumasını kaldır. Komutu mevcut açık dış transaction’da token ile çağır ve dönen `UserId`’yi kullan. Commit öncesinde invalidation kaydı bulunmadığını ve commit sonrasında beklenen kullanıcı için cache’in yenilendiğini doğrula. [ScopeCacheAfterCommitTests.cs:262](../tests/KiraTakip.Tests/Integration/SecurityLifecycle/ScopeCacheAfterCommitTests.cs#L262)

`LegacyServiceInputSignatures.txt` başlangıçta 21 kayıt. A’da iptal/yeniden gönderimle 19, B–C’nin davet doğrulama/kabul geçişiyle 17, parola doğrulama/reset geçişiyle 15 kalır. Her adımda `ServiceInputArchitectureTests` ve etkilenen hedefli testler. Kapanışta tam test paketi ve eski imza/çağıran taraması. DB kullanan testler yalnız proje guard’ı ile `DBTeknoPark_Test` üzerinde. Planlanan tasarım migration gerektirmez. Geri dönüşte servis imzaları, repository kilitleri, MVC eşlemeleri, fake’ler ve geçici liste birlikte geri alınır.

**Son Claude kontrolü** · Ş2 kararının DTO tablosuna, MVC eşlemesine, servis doğrulama sırasına ve kabul ölçütlerine işlendiğini doğrula. Yeniden denetimde Ş1 ve Ş3 kapandı. Uygulama onayı Onur’dan gelir.

## Plan revizyonu · 2026-12-16

- **Ş1** · Admin ve kiracı resend transaction sınırları ayrı yazıldı. Kiracıda mevcut commit öncesi e-posta sırası korundu. İki yol için ayrı kabul ölçütü eklendi. [TenantUserService.cs:51](../src/KiraTakip.Application/Services/Tenants/TenantUserService.cs#L51) · [UnitOfWork.cs:31](../src/KiraTakip.Infrastructure/Persistence/UnitOfWork.cs#L31)
- **Ş2** · Onur Seçenek 1’i onayladı. `PasswordConfirm` iki yazma DTO’suna da eklendi. Servis kontrolü token durumu ve Identity yazımından önce çalışacak. Eksik veya farklı teyitte `PasswordConfirm` alan hatası ve `Expired` dahil yazım yapılmaması kabul ölçütlerine eklendi. [Ş2 kararı](#ş2--parola-teyidi-için-onur-kararı)
- **Ş3** · Rol atama rollback ve scope cache testleri için kaydedilmiş davet, doğru amaçla üretilmiş token ve yeni scope kurulumu eklendi. [RoleAssignmentSecurityTests.cs:1472](../tests/KiraTakip.Tests/Architecture/Tenants/RoleAssignmentSecurityTests.cs#L1472) · [ScopeCacheAfterCommitTests.cs:262](../tests/KiraTakip.Tests/Integration/SecurityLifecycle/ScopeCacheAfterCommitTests.cs#L262)

## Uygulama doğrulaması · 2026-12-17

**Fazlar ve geçici liste:** `LegacyServiceInputSignatures.txt` 21 → 19 (Faz A, Codex: iptal ve yeniden gönderim) → 17 (davet doğrulama ve kabul) → 15 (parola doğrulama ve sıfırlama). Davet ve parola fazlarını ana oturum yazdı. Her fazdan sonra bağımsız bir denetçi (Opus) inceledi; iki faz da ONAY aldı.

**Davet B–C**
- `ValidateAsync(ValidateInvitationInput)` artık `[Transactional]`. `AcceptAsync(AcceptInput(Token, FullName, Password, PasswordConfirm))` aynı iç çözümü kullanıyor. Çözüm sırası:
  1. boş token kontrolü,
  2. takipsiz Id ön okuması,
  3. `KiraTakip.Identity.Invitation.{id}` kilidi,
  4. izlenen eski örneği ayırıp taze yükleme,
  5. ordinal hash karşılaştırması,
  6. lifecycle kontrolü,
  7. imza kontrolü.
- `Expired` normal dönüşle commit ediliyor. Sonuçlar typed: `InvitationTokenCheckResult` önizlemede yalnız e-posta ve ad taşıyor, `AcceptInvitationResult` yalnız `UserId` ve `UserType`.
- `PasswordConfirm` kontrolü token çözümünden önce yapılıyor. Kod `Invitation.PasswordConfirmMismatch`, mesaj "Şifreler eşleşmiyor.".
- İptal ve yeniden gönderim de kilitten sonra aynı taze yüklemeyi (`GetFreshForMutationAsync`) kullanıyor.
- `AccountController` POST yalnız `AcceptAsync` çağırıyor; oturum, dönen `UserId` ile açılıyor.

**Parola**
- `ValidateAsync(ValidatePasswordResetInput)` ve `ResetPasswordAsync(ResetPasswordInput(Token, NewPassword, PasswordConfirm))` aynı protokolle çalışıyor. Kilit anahtarı `KiraTakip.Identity.PasswordReset.{id}`.
- Sonuç `ResetPasswordResult`: `Succeeded`, `TokenRejected` veya `PasswordRejected`.
- Identity reddi token'ı tüketmiyor.
- Security stamp sonucu açıkça kontrol ediliyor. Hata olursa transaction rollback oluyor: parola ve `Used` yazımı geri alınıyor.
- Identity'nin kendi stamp güncellemesinden sonraki ayrı `UpdateSecurityStampAsync` çağrısı mevcut davranış olarak korundu.
- `RequestAsync` değişmedi.

**Testler.** Hepsi `--disable-build-servers -m:1 --artifacts-path tests/KiraTakip.Tests/bin/paket2-yali --no-restore`, yalnız `DBTeknoPark_Test` üzerinde.
- **Davet hedefleri: 203/203.** `ServiceInputArchitectureTests`, `InvitationAcceptTokenTests` (yeni), `AccountControllerInviteTests` (yeni), `IdentityInputRulesServiceTests`, `RoleAssignmentSecurityTests` davet rol senaryoları ve `InvitationTransactionTests`, `ScopeCacheAfterCommitTests`, `TokenExpiryBusinessTimeTests`, `InvitationLifecyclePolicyTests`, `InvitationResendTransactionTests`, `AdminUserScopeTests`, `TenantUserScopeTests`, `TenantVisibilityTests`, `AuditArchitectureTests`, `TransactionalProxyResolutionTests`, `DependencyInjectionArchitectureTests`, `BusinessTimeArchitectureTests`.
- **Birleşik davet ve parola hedefleri: 246/246.** Yukarıdakilere ek olarak `PasswordResetTokenTests` (yeni), `AccountControllerResetPasswordTests` (yeni), `PasswordResetLifecyclePolicyTests`, `PermissionScopeArchitectureTests`, `ApplicationUserManagerAdapterTests`.
- Yarış testleri (`InvitationAcceptTokenTests` ve `PasswordResetTokenTests`) üç tekrarda 18/18 geçti.
- **Kapsanan senaryolar:**
  - GET ve POST'ta `Expired` yazımının commit edilmesi,
  - süresi geçmiş `Pending` kayıtta eksik veya farklı teyit (hiçbir yazım yok),
  - aynı token ile iki ayrı scope (tek kullanıcı veya tek parola, tek terminal yazım, tek audit),
  - iptal işlemi kilidi tutarken bekleyen kabul,
  - kabulden sonra iptal,
  - kilit beklerken yenilenen davette eski token'ın `Expired` yazamaması,
  - rol hatasında rollback (davet `Pending` kalıyor),
  - Identity reddi,
  - stamp hatasında rollback,
  - MVC eşlemeleri ve alan anahtarları.
- **Eski imza taraması:** Eski tuple ve entity imzalarını, `GetByTokenHashIgnoringFiltersAsync` çağrılarını ve fake'leri taradım; hiçbiri kalmadı.

**Kalan noktalar**
- **Tam paket koşulmadı.** Onur kararıyla tam test paketi çalıştırılmadı; filtre dışındaki testlerde gerileme olup olmadığı doğrulanmadı.
- **Deterministik token (ayrı karar).** `SecureTokenService.Generate` rastgele parça içermiyor. Aynı kayıt, amaç ve süre için aynı saniyede üretilen iki token birebir aynı. Aynı saniyede yapılan iki resend aynı linki üretir. Yarış testi bu yüzden farklı bir süreyle yeniliyor. Kodda değişiklik yapılmadı.
- **Pasif kullanıcı ve IP (ayrı paket).** Pasif kullanıcının açık sıfırlama linkiyle parolasını değiştirebilmesi önceki gibi duruyor. `ForgotPassword` IP'sinin controller'da DTO'ya konması da ayrı pakete kaldı.
- **Null parola (önceden de vardı).** `AcceptInput.Password` null gelirse API yolunda 500 riski var; bu değişiklik öncesinde de böyleydi.
