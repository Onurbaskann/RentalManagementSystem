# 07 — Kimlik, yetki ve denetim kaydı

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; kanıtlar dosya:satır. Sentez: [00-sentez.md](00-sentez.md).
> Kısaltmalar: A=`src/KiraTakip.Application`, W=`src/KiraTakip.Web`, I=`src/KiraTakip.Infrastructure`.

## 1. Harita
- **Katalog:** `A/Authorization/PermissionCatalog.cs`. `AllModules` :354-390, `TenantAll` :392-403, `InternalAll` :405-445. Hepsi `static readonly`.
- **Policy:** her modül ve eylem için açılışta üretilir (`W/DependencyInjection/IdentityModule.cs:75-86`); `TenantUser` :88-89.
- **Değerlendirme:** `W/Authorization/PermissionEvaluator.cs`. Statik ctor `AllModules`'ü okur (:12-22). Eylem izni için modül izni de gerekir (:76-79). `AdminBypassHandler.cs:8-28` süper admine her şeyi açar (yalnız bilinen izinler).
- **Claims:** `PermissionClaimsTransformer.cs:22-42`. İzinler `IUserPermissionCache`'te (`CurrentUserPermissionContext.cs`); eski izin claim'leri cookie'den silinir (`IdentityModule.cs:45-70`).
- **Kapsam:** global `W/Authorization/YetkiKapsamiActionFilter.cs`. Atama kuralı `A/Services/Identity/SpaceAssignmentPolicy.cs:13-31`.
- **Rol:** kodda tek rol adı `RoleNames.KiraciYoneticisi = "Kiracı Yöneticisi"`. "SistemYonetici" rol değil, `IsSuperAdmin` bayrağı (CLAUDE.md "Roller" satırı koddan sapmış).
- **Audit:** otomatik `I/Auditing/AuditSaveChangesInterceptor.cs` (yalnız `IAuditable`, :91; `[AuditIgnore]` :196). Manuel `A/Services/Auditing/AuditService.cs:20-52`; olay ve varlık adları kapalı liste (:23-26).

## 2. Kural envanteri
| Kural | Nerede | Sınıf | Gerekçe |
|---|---|---|---|
| Rol → izin → kapsam, modül+eylem şartı | PermissionEvaluator.cs:60-95 | ORTAK | Güvenlik çekirdeği |
| Kapsam fail-closed, atama sınırı | YetkiKapsamiActionFilter.cs; SpaceAssignmentPolicy.cs:13 | ORTAK | |
| Süper admin baypası | AdminBypassHandler.cs:8-28 | ORTAK | |
| Internal/Tenant izin ayrımı | RoleService.cs:181-188, :328 | ORTAK | |
| Parola kuralları (6 karakter + 4 sınıf) | Domain/Identity/PasswordInputRules.cs; IdentityModule.cs:19-23 | AYAR / KURUM ADAYI | Üniversite bilgi güvenliği politikası farklı olabilir |
| Lockout 5/5 dk, cookie 8 sa, stamp 3 dk | IdentityModule.cs:25-37, :44 | AYAR | |
| Kimlik doğrulama yalnız yerel Identity | IdentityModule.cs:14-32 | KATEGORİ ADAYI | Kamu SSO/LDAP isteyebilir |
| Davet ve parola sıfırlama akışı | InvitationService.cs, PasswordResetService.cs | ORTAK | SSO olursa değişir |
| "Kiracı Yöneticisi" rolü `TenantAll`'ın tamamını alır | RoleService.cs:358-385 | KATEGORİ ADAYI | Portal modülleri kuruma göre değişirse seed süzülmeli |
| Bu rolü atama şartı | UserRoleService.cs:149-175 | ORTAK | |
| Sözleşme onaycısı / alan düzeltme izinleri | W/Authorization/LeaseApproverPolicy.cs | KATEGORİ ADAYI | Kamuda çok aşamalı onay olabilir |
| Belge erişim politikası | W/Authorization/DocumentAccessPolicy.cs | ORTAK | |
| Online ödeme kapalıysa 404 + menü gizli | RequireOnlinePaymentEnabledAttribute.cs; _Sidebar.cshtml:9, :212-224 | AYAR | Modül aç/kapa örneği; izin ağacında gizlenmiyor |
| Audit olay/varlık listesi | AuditEventTypes.cs, AuditEntityTypes.cs | ORTAK (ek kayıtlar kurum adayı) | Kapalı liste, tanımsız değer exception |

## 3. Kurum bazlı modül/izin aç-kapa: dokunulacak yerler
Öneri: katalog tek ve tam kalsın, üstüne kurum profili "etkin modüller" süzgeci gelsin (ör. `IInstitutionModules`).
1. **Policy kaydı (IdentityModule.cs:75) süzülmemeli:** kayıtlı olmayan policy istek anında `InvalidOperationException` verir. Kapalı modül policy'de kalıp değerlendiricide reddedilmeli.
2. **PermissionEvaluator.cs:12-22, :23-47:** `IsKnownPermission/Module` etkin kümeye bakmalı. Sınıf statik; açılışta bir kez `Configure` edilmeli ya da DI servisine çevrilmeli. Böylece süper admin baypası da kapanır.
3. **Controller:** süper admin reddedilince 403 görür; "modül yok" için 404 isteniyorsa `RequireModule` filtresi gerekir. Yetki middleware'i action filter'dan önce çalışır, sıra buna göre kurulmalı.
4. **İzin ağacı:** `AdminRoleController.cs:116-142` ve `TenantRoleController.cs:126-150` doğrudan `AllModules`'ü okur; iki kopya kod etkin listeden beslenmeli.
5. **Doğrulama:** `RoleService.cs:181-183, :328`, `TenantRoleFormViewModelValidator.cs:22`.
6. **Seed:** `RoleService.cs:382`. Rol kaydı yalnız gönderilen izinleri tutuyor görünüyor (`SetRolePermissionsAsync`, :175 sonrası); gizli modülün DB'deki izinleri silinebilir — doğrulanmalı.
7. **Menü:** `_Sidebar.cshtml` modül başına `HasModuleAccessAsync` (:69-247); 2. madde yapılırsa kendiliğinden gizlenir. `hasAnyParamAccess` (:31-42) elle liste. `_KiraciSidebar.cshtml:75-123` `HasPermissionAsync`.
8. **Kuruma özel yeni modül:** katalog sınıfı + `AllModules` + `InternalAll`/`TenantAll`. Modül başına "sahip kurum/kategori" etiketi en az dokunuşlu yol.
9. **Testler:** `tests/KiraTakip.Tests/Unit/Authorization/PermissionTests.cs:79-355`, `Architecture/SidebarArchitectureTests.cs:8-37`, `Architecture/DependencyInjectionArchitectureTests.cs:92-113` (arayüz → tek somut tip). Kurum parametreli test matrisi gerekecek.

## 4. Ortak işler için mevcut mekanizmalar
- **Global filtreler** (`W/DependencyInjection/WebModule.cs:52-55`): kapsam, validasyon, `BusinessRuleExceptionFilter`, `SuccessfulPostRedirectFilter`. Controller ortak kaldıkça kurum servisleri otomatik yararlanır.
- **Audit:** EF interceptor'ları `I/DependencyInjection/InfrastructureModule.cs:30-40`; hangi servis yazarsa yazsın çalışır. İş olayı (`LogAsync`) base serviste, hook dışında çağrılmalı.
- **Transaction zaten AOP:** Castle DynamicProxy, `I/Transactions/ServiceCollectionExtensions.cs:23-55`, `TransactionInterceptor.cs:145-157`. Autofac gerekmez.
- **KRİTİK TUZAK:** proxy yalnız `ImplementationType != null` kayıtları sarar (:25). Kurum seçimi `AddScoped<I>(sp => ...)` factory ile yapılırsa transaction **sessizce devreden çıkar**. Açılışta `AddScoped<ILeaseService, KamuLeaseService>()` tip kaydı yapılmalı ve `AddTransactionalProxies`'ten (`W/Program.cs:19`) önce olmalı. `[Transactional]` somut tipte `inherit: true` ile aranıyor; override'larda testle doğrulanmalı.
- **Yetki:** controller attribute'u ortak. Servis içi kontrol için `ICurrentUserPermissions` ve politika arayüzleri (`ILeaseApproverPolicy`); kuruma göre farklı uygulama kaydedilebilir.

## 5. Koda gömülü kurum/marka izleri
- Kimlik-yetki kodunda Ege'ye özel kural yok. Marka "UniMulkTakip" gömülü: mail konuları `InvitationService.cs:323`, `PasswordResetService.cs:190`, `A/Services/Charges/ChargeReminderService.cs:141`; `I/Configuration/Settings/SmtpSettings.cs:10` (`FromName`, ayarla ezilebilir); şablonlar `Shared/EmailTemplates/Invitation.cshtml:10,19,26`, `SifreSifirlama.cshtml:19`, `DebtReminder.cshtml:19,75`.
- "Teknopark" yalnız yardım sayfalarında.
- Seed admin `admin@kiratakip.local` ve **koda gömülü parola her ortamda seed'leniyor** (`I/Persistence/Seeding/IdentitySeedService.cs:10,25`). Her yeni kurum kurulumu aynı parolayla açılır — güvenlik riski.
- Akbank CSV parser tek kayıt (`IBankaHareketiParser`): kurum adayı.

## 6. Ön yüz değişim noktaları
- Başlık ve marka: `_Layout.cshtml:6`; `_Sidebar.cshtml:47-55`; `_KiraciSidebar.cshtml:51-58`; `Account/Login.cshtml:12,17-25` ve diğer Account sayfaları, `Shared/Error:12`, `Help/Index:57-58`.
- Tek bir `IBrandProfile` (ad, logo, mail imzası) ile çoğu kapanır.

## 7. Riskler ve açık sorular
Riskler:
- Factory kaydında transaction kaybı (madde 4).
- Statik `PermissionCatalog`/`PermissionEvaluator`: aynı test sürecinde iki kurum profili birbirini etkileyebilir.
- `SkipPermissionScope` ve kapsam mimari testleri (`Architecture/Security/PermissionScopeArchitectureTests.cs:58-183`) yeni kurum servisleri için de geçerli kalmalı.
- `Architecture/Auditing/AuditArchitectureTests.cs:32` manuel audit'li servislerin transactional olmasını denetliyor; türetilmiş sınıfları kapsadığı doğrulanmalı.

Sorular:
1. Kurum başına ayrı deployment ve ayrı DB mi?
2. Kapalı modül 403 mü 404 mü dönsün? Süper admin de görmesin mi?
3. Kamu için SSO/LDAP/e-Devlet girişi, farklı parola politikası, onay zinciri gerekiyor mu?
4. Profil hiyerarşisi "Kategori → Kurum" üç katmanlı mı? Modül açma da aynı mirası izlesin mi?
5. Audit için kamuya özel saklama süresi veya okuma kaydı (KVKK) zorunluluğu var mı?

Okunmayanlar: `AdminUserService`, `InvitationService`, `PasswordResetService` gövdeleri yalnız grep ile tarandı.
