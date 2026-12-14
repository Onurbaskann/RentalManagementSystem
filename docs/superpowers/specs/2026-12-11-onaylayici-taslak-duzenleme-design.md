# Onaylayıcı taslağı düzenleyebilsin — tasarım

Tarih: 2026-12-11 · Onay: Onur (2026-12-11)

## Amaç ve neden
Bugün sözleşme taslağını yalnız başvuru sahibi düzenleyebiliyor; onaylayıcı küçük bir hatayı (alan, kiracı, faturalanan m²) düzeltmek için revizyon istemek zorunda. Onur kuralın değişmesini istedi: onaylayıcı da "Onay Bekliyor" durumundaki taslağı düzenleyebilsin.

## Hedefler
- Taslak düzenleme kuralı: **düzenleme yetkisi** VE (**başvuru sahibi** VEYA **onaylayıcı**).
  - Tekil: `Lease.UpdateDraft` + (sahip veya `Lease.Approve`).
  - Grup: `Lease.UpdateGroup` + (sahip veya `Lease.ApproveGroup`).
- Onaylayıcı yalnız `Draft` (Onay Bekliyor) durumunda düzenler. `RevisionRequested` durumunda düzenleme/yeniden gönderme (`ResubmitRevision`, `ResubmitGroup`) sahibe özel kalır.
- Onaylayıcı taslağa belge yükleyebilir (yalnız `Draft` durumunda); sahip bugünkü gibi her iki durumda yükler.

## Hedef dışı
- Yeni yetki (Seçenek B reddedildi), migration, DB değişikliği.
- Silme ve onay kuralları değişmez.
- İşlem geçmişi: değişiklik zaten işlemi yapanın adıyla `DraftUpdated` olarak yazılıyor; ek iş yok.

## Yaklaşımlar
- **A) Onaylama yetkisi olan herkes düzenler (seçildi):** yeni yetki ve rol ayarı gerekmez.
- B) Ayrı yetki (`Lease.EditOthersDraft`): "onaylar ama düzenleyemez" ayrımı sağlar; fazladan yetki ve rol ayarı. Onur A'yı seçti.

## Kısıtlar
- Kontrol serviste yapılır: onaylayıcı olup olmadığını servis `ILeaseApproverPolicy` (Application arayüzü, Web'de `ICurrentUserPermissionService` ile uygulanır; `IDocumentAccessPolicy` kalıbı) üzerinden okur; controller'dan bayrak taşınmaz (ekran atlanarak gelen istek de reddedilir).
  - Uygulama sırasında değişti (2026-12-11): ilk tasarımdaki `IPermissionService` yalnız kullanılmayan `UserPermissions` tablosuna bakıyordu; rol izinleri ve süper yönetici görülmüyor, onaylayıcı canlıda hep reddedilirdi (Opus denetimi yakaladı).
- Endpoint yetkisi değişmez (her write endpoint'in kendi yetkisi kuralı): onaylayıcının rolünde düzenleme yetkisi de olmalı.
- Mevcut kapsam (row-level), durum ve RowVersion kontrolleri aynen kalır.

## Değişecek yerler
1. `LeaseService.UpdateDraftAsync` / `GetApplicationForMutationAsync` (`requireOwner`): sahip değilse ve durum `Draft` ise `Lease.Approve` yetkisi kabul edilir. `ResubmitRevisionAsync` sahibe özel kalır.
2. `LeaseGroupService.UpdateGroupAsync` (ve grup karşılığı yardımcı): aynı kural, `Lease.ApproveGroup` ile. `ResubmitGroupAsync` sahibe özel.
3. `DocumentService` taslak belge yükleme: sahip veya (`Draft` durumunda) `Lease.Approve`.
4. `LeaseController.BuildDraftViewAsync`: `CanEdit`, `CanUploadDocument` yeni kurala göre.
5. `LeaseController.Group.cs`: `Group` içindeki `CanEdit`, `EditGroup` içindeki sahip dışı `Forbid` yeni kurala göre.
6. Testler: onaylayıcı düzenler; sahip/onaylayıcı olmayan reddedilir; onaylayıcı `RevisionRequested` taslağı düzenleyemez; aynısı grup ve belge yükleme için.

## Uygulayıcıya kalan
- Ortak "sahip veya onaylayıcı" kontrolünün nerede toplanacağı (servis içi yardımcı vb.).
- Hata kodu/mesajı: mevcut `Lease.NotApplicationOwner` korunabilir, mesaj "yalnız başvuru sahibi veya onaylayıcı" olarak güncellenir.
