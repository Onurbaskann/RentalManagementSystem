# Onaylayıcı Taslak Düzenleme Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Onaylama yetkisi olan kullanıcı, başkasının "Onay Bekliyor" (Draft) durumundaki sözleşme taslağını (tekil ve grup) düzenleyebilsin ve taslağa belge yükleyebilsin.

**Architecture:** Sahip kontrolü servislerde "sahip VEYA (durum Draft VE onay yetkisi)" olur; servis onay yetkisini `IPermissionService.HasPermissionAsync(actorUserId, …)` ile kendisi okur. Belge yüklemede onay bilgisi mevcut `IDocumentAccessPolicy` üzerinden gelir. Controller yalnız ekran bayraklarını aynı kurala göre hesaplar.

**Tech Stack:** .NET 9 MVC, EF Core, xUnit (entegrasyon testleri DBTeknoPark_Test).

**Spec:** `docs/superpowers/specs/2026-12-11-onaylayici-taslak-duzenleme-design.md`

## Global Constraints

- Yeni yetki, migration, DB değişikliği yok. Silme ve onay kuralları değişmez.
- Onaylayıcı tekilde `PermissionCatalog.Lease.Approve`, grupta `PermissionCatalog.Lease.ApproveGroup`.
- Onaylayıcı yalnız `LeaseStatus.Draft`'ta düzenler/yükler. `ResubmitRevisionAsync`, `ResubmitGroupAsync` sahibe özel kalır (`requireOwner: true` değişmez).
- Hata kodu `Lease.NotApplicationOwner` korunur; mesajlar: tekil "Bu başvuruyu yalnız başvuru sahibi veya onaylayıcı düzenleyebilir.", grup "Bu grubu yalnız oluşturan kişi veya onaylayıcı düzenleyebilir."
- Kapsam, durum ve RowVersion kontrolleri aynen ve aynı sırada kalır; yetki sorgusu yalnız sahip olmayan aktör için yapılır.
- Magic string yok: `PermissionCatalog` sabitleri.
- Commit yok: Claude commit atmaz, Onur sonda atar.
- Test komutu kalıbı: `dotnet test tests\KiraTakip.Tests\KiraTakip.Tests.csproj --artifacts-path tests/KiraTakip.Tests/obj/art --filter "<filtre>"`; iş bitince `tests/KiraTakip.Tests/obj/art` silinir.

## Review Focus

1. Grup `RevisionRequested` + `Draft` karışık üyeli → onaylayıcı reddedilmeli (grupta "tüm üyeler Draft" aranır). Test: Task 2.
2. Onay yetkisi var ama aktör sahibi değil ve durum `RevisionRequested` → servis reddetmeli (ekran atlanarak). Test: Task 1.
3. Sahip, onay yetkisi olmadan düzenleyebilmeye devam etmeli (regresyon). Test: Task 1.
4. Onaylayıcı belge yüklemesi `RevisionRequested` taslakta reddedilmeli. Test: Task 3.
5. Onaylayıcının yaptığı güncelleme işlem geçmişine onun kullanıcı kimliğiyle `DraftUpdated` yazılmalı. Test: Task 1.

---

### Task 1: LeaseService — onaylayıcı tekil taslağı düzenler

**Files:**
- Modify: `src/KiraTakip.Application/Services/Leases/LeaseService.cs` (ctor ~35-54; `UpdateDraftAsync` ~325-333; `GetApplicationForMutationAsync` ~984-1010)
- Modify: `tests/KiraTakip.Tests/Integration/Leases/LeaseServiceTestHarness.cs` (`CreateService` ~126, `CreateGroupService` ~241)
- Modify: `tests/KiraTakip.Tests/Integration/Leases/LeaseApprovalServiceTests.cs:893` (yeni ctor parametresi; `new AccessPermissionStore()` ya da aynı fake, yetkisiz)
- Create: `tests/KiraTakip.Tests/Integration/Leases/TestPermissionService.cs`
- Create: `tests/KiraTakip.Tests/Integration/Leases/LeaseDraftApproverEditTests.cs`

**Interfaces:**
- Produces: `LeaseService` ctor'a son parametre `IPermissionService permissionService`.
- Produces: `internal sealed class TestPermissionService(string userId, IReadOnlyCollection<string> permissions) : IPermissionService` — `HasPermissionAsync(u, p)` yalnız `u == userId && permissions.Contains(p)` için true; diğer üyeler boş/no-op.
- Produces: `LeaseServiceTestHarness.CreateService(string actorUserId, params string[] actorPermissions)` ve `CreateGroupService(string actorUserId, IDepositRefundStatusService? depositRefundStatusService = null, params string[] actorPermissions)` → `new TestPermissionService(actorUserId, actorPermissions)` geçer.

- [ ] **Step 1: Failing testler** (`LeaseDraftApproverEditTests`, mevcut `LeaseMultiSpaceDraftTests` kurulum kalıbını izle: `harness.SeedAsync()`, `CreateDraftAsync`, sahibi farklı kullanıcı)
  - `UpdateDraft_ApproverNotOwner_DraftStatus_Updates` — aktör `Lease.Approve` ile; `UpdateDraftAsync` başarılı; açıklama değişti; son review kaydı `ActionType == DraftUpdated` ve `ActorUserId == approverId`.
  - `UpdateDraft_NotOwnerWithoutApprove_Forbidden` — `BusinessException` (Forbidden), `Code == "Lease.NotApplicationOwner"`.
  - `UpdateDraft_ApproverNotOwner_RevisionRequested_Rejected` — taslak `RevisionRequested`; `UpdateDraftAsync` mevcut durum kontrolüyle (`Lease.InvalidDraftStatus`) reddedilir; ayrıca `ResubmitRevisionAsync` onaylayıcı için `Lease.NotApplicationOwner` verir.
  - `UpdateDraft_OwnerWithoutApprove_StillUpdates`.
- [ ] **Step 2: Çalıştır, fail gör** — filtre `LeaseDraftApproverEditTests` (ilk test Forbidden ile düşer; ctor değişmediyse derleme hatası beklenir).
- [ ] **Step 3: Uygula** — `GetApplicationForMutationAsync`'e `bool allowApprover` parametresi (UpdateDraft'ta `true`, diğer çağrılarda `false`). Kural: `requireOwner && CreatedBy != actor` ise ve `!(allowApprover && lease.Status == LeaseStatus.Draft && await permissionService.HasPermissionAsync(actor, PermissionCatalog.Lease.Approve))` → Forbidden, yeni mesaj. Harness ve `LeaseApprovalServiceTests` ctor çağrılarını güncelle.
- [ ] **Step 4: Testler geçer** — filtre `LeaseDraftApproverEditTests|LeaseApprovalServiceTests|LeaseMultiSpaceDraftTests|LeaseBilledAreaTests`.

### Task 2: LeaseGroupService — onaylayıcı grup taslağını düzenler

**Files:**
- Modify: `src/KiraTakip.Application/Services/Leases/LeaseGroupService.cs` (ctor ~27-40; `UpdateGroupAsync` ~99-106; `GetGroupForMutationAsync` ~752-778)
- Modify: `tests/KiraTakip.Tests/Integration/Leases/LeaseServiceTestHarness.cs` (`CreateGroupService` ctor çağrısı)
- Modify: `tests/KiraTakip.Tests/Integration/Leases/LeaseGroupServiceTests.cs` (yeni testler; mevcut grup kurulum yardımcılarını kullan)

**Interfaces:**
- Consumes: Task 1'deki `TestPermissionService`, `CreateGroupService(..., params string[] actorPermissions)`.
- Produces: `LeaseGroupService` ctor'a son parametre `IPermissionService permissionService`.

- [ ] **Step 1: Failing testler**
  - `UpdateGroup_ApproverNotOwner_AllDraft_Updates` — aktör `Lease.ApproveGroup` ile.
  - `UpdateGroup_NotOwnerWithoutApproveGroup_Forbidden` — `Lease.NotApplicationOwner`.
  - `UpdateGroup_ApproverNotOwner_MemberRevisionRequested_Forbidden` — bir üye `RevisionRequested`; `Lease.NotApplicationOwner`.
  - `ResubmitGroup_ApproverNotOwner_Forbidden`.
- [ ] **Step 2: Fail gör** — filtre `LeaseGroupServiceTests`.
- [ ] **Step 3: Uygula** — `GetGroupForMutationAsync`'e `bool allowApprover`; kural: sahip değilse `allowApprover && group.Leases.All(l => l.Status == LeaseStatus.Draft) && HasPermissionAsync(actor, Lease.ApproveGroup)`; yalnız `UpdateGroupAsync` `true` geçer. Yeni grup mesajı.
- [ ] **Step 4: Geçer** — filtre `LeaseGroupServiceTests|LeaseGroupConcurrencyTests`.

### Task 3: Belge yükleme — onaylayıcı Draft taslağa yükler

**Files:**
- Modify: `src/KiraTakip.Application/Models/DTOs/Document/DocumentDtos.cs:40` — `DocumentAccessContext`'e `bool IsLeaseApprover = false` (son parametre).
- Modify: `src/KiraTakip.Application/Models/DTOs/Lease/LeaseQueryDtos.cs:97` — `LeaseDraftUploadContextDto`'ya `LeaseStatus Status`.
- Modify: `src/KiraTakip.Infrastructure/Persistence/Repositories/Leases/LeaseRepository.cs:925-943` — `Status`'u projekte et.
- Modify: `src/KiraTakip.Web/Authorization/DocumentAccessPolicy.cs:19-27` — `UploadLeaseDraft` dalında `IsLeaseApprover = await permissionService.HasPermissionAsync(PermissionCatalog.Lease.Approve, ct)`.
- Modify: `src/KiraTakip.Application/Services/Documents/DocumentService.cs:85-113` — kural: `OwnerUserId == current` VEYA (`access.IsLeaseApprover && draft.Status == LeaseStatus.Draft`); yorum satırı (R04) güncellenir.
- Modify: `tests/KiraTakip.Tests/Integration/SecurityAccess/DocumentAccessTests.cs` (~315-350 yanına)

**Interfaces:**
- Produces: `DocumentAccessContext(IReadOnlyList<DocumentOwnerType> AllowedOwnerTypes, int? TenantId = null, bool IsLeaseApprover = false)`; `LeaseDraftUploadContextDto(..., LeaseStatus Status)`.

- [ ] **Step 1: Failing testler** (mevcut `Internal(scope, params permissions)` ve `AccessSeed.SetLeaseCreatorAsync` kalıbı)
  - `UploadLeaseDraft_ApproverOnForeignDraft_Uploads` — izinler `UploadDraftDocument` + `Lease.Approve`, yaratıcı `"someone-else"`, Draft → belge sayısı 1.
  - `UploadLeaseDraft_ApproverOnForeignRevisionRequested_Forbidden` — `Document.Forbidden`, sayı 0.
  - Mevcut `UploadLeaseDraft_OutOfScopeOtherCreatorOrMissingPermission_Rejected` değişmeden geçmeli.
- [ ] **Step 2: Fail gör** — filtre `DocumentAccessTests`.
- [ ] **Step 3: Uygula** (yukarıdaki dosyalar).
- [ ] **Step 4: Geçer** — filtre `DocumentAccessTests|Document`.

### Task 4: Ekran bayrakları

**Files:**
- Modify: `src/KiraTakip.Web/Controllers/LeaseController.cs:223-258` (`BuildDraftViewAsync`)
- Modify: `src/KiraTakip.Web/Controllers/LeaseController.Group.cs:93-98` (`Group`), `:126-128` (`EditGroup`)

**Interfaces:**
- Consumes: Task 1-3'teki servis kuralları (ekran aynı kuralı yansıtır; servis asıl korumadır).

- [ ] **Step 1: Uygula**
  - Draft: `CanEdit` = Draft durumunda `UpdateDraft && (isOwner || Approve)`; `RevisionRequested`'ta değişmez (`isOwner && ResubmitRevision`). `CanUploadDocument` = `UploadDraftDocument && (isOwner || (Status == Draft && Approve))`.
  - Group: `CanEdit` = `IsPending && UpdateGroup && (isOwner || (AllDraft && ApproveGroup))`; `CanResubmit` değişmez. `EditGroup`'taki `Forbid` aynı koşulun tersi.
- [ ] **Step 2: Doğrula** — `dotnet build KiraTakip.slnx` hatasız; filtre `Architecture|Lease` geçer.
- [ ] **Step 3: Elle kontrol (Onur)** — başkasının Draft taslağı: form düzenlenebilir, kaydet çalışır, geçmişte senin adın; RevisionRequested taslak salt okunur.

### Bitiş
- [ ] Tüm ilgili testler: filtre `Lease|Document|Architecture`; `tests/KiraTakip.Tests/obj/art` silinir.
- [ ] Opus orch-reviewer birleşik değişikliği denetler.
- [ ] Vault iş notu + `İşler.md`, `py -3 D:\Vault\beyin.py sync`. Commit mesajı önerisi Onur'a.
