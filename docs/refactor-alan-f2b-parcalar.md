# F2b parça kartları — çok alanlı sözleşme, doluluk, ön tahsis, kilitler

> Kaynak: [`refactor-alan-hiyerarsisi.md`](refactor-alan-hiyerarsisi.md) §5.2, §5.3, §6.1, §6.3, §6.6, §6.7, §8, §9, §11 F2b + envanter (2026-11-30, 3 okuma ajanı; ana maddeler ana oturumda grep ile doğrulandı).
> Her yazıcı **yalnız kendi kartını** alır; kart dışı dosyaya dokunmaz. Satır numaraları envanter anındakidir; yazıcı önce `Grep` ile yeniden bulur.
> Yollar: `App`=`src/KiraTakip.Application`, `Dom`=`src/KiraTakip.Domain`, `Inf`=`src/KiraTakip.Infrastructure`, `Web`=`src/KiraTakip.Web`, `T`=`tests/KiraTakip.Tests`.

## 0. Ortak kurallar (her kart)

- DB yalnız `DBTeknoPark_Test`; ana klasöre ve onun DB'sine bağlanılmaz; connection string elle değiştirilmez. Config ve `.env` dosyaları tamamen yazdırılmaz.
- Yazıcılar `dotnet test`, `dotnet ef`, `dotnet run`, `sed -i` ve git yazma komutu çalıştırmaz; test ve ef'i ana oturum koşar. CRLF. Stash yok. Commit'i Onur atar.
- F2b boyunca çözüm **yeşil kalır** (F2a'dan farklı): her kart kendi testlerini yazar; kabul = kartın testleri + ilgili mevcut testler yeşil, `dotnet build KiraTakip.slnx` 0 hata.
- Kapsam (row-level) kontrolü yalnız serviste (CLAUDE.md, `refactor-alan-p7f-kapsam-matrisi.md`); kapsam `IPermissionScopeReader`'dan işlem anında okunur. Arka plan servisleri reader okumaz.
- Yeni write endpoint = yeni izin (endpoint adıyla). Magic string yok.
- Kartta yazmayan iş kuralı icat edilmez. Belirsizlik → dur, soruyu raporla.
- En fazla 2 yazıcı aynı anda; her yazıcıya 1 opus denetçi.

## 1. Envanter (2026-11-30, F2a sonu)

| Konu | Bugün | Kaynak |
|---|---|---|
| Sözleşme alanı | Tablo N satır destekler (`Lease.Areas`), ama girdi tek alan: `CreateLeaseDraftInput`/`UpdateLeaseDraftInput`/`ResubmitLeaseRevisionInput` tek `SpaceId` + `RentedArea`; yazım tek elemanlı `ReplaceLeaseAreasAsync`; `ActivateAsync` ve `EnsureExtensionAllowedAsync` ilk alanı alır. F2a'nın bilinçli bıraktığı durum (spec §11 F2a) | `App/Models/DTOs/Lease/LeaseReviewDtos.cs:54-97`, `LeaseService.cs:141,562`, `LeaseGroupService.cs:147,569`, `LeaseApplicationRules.cs:140,216` |
| Çakışma | Yalnız aynı alan; statü Active/Draft/RevisionRequested (Ended, Terminated yok → analiz §13 C2) | `Inf/.../Leases/LeaseRepository.cs:472-491` |
| Tek açık başvuru | `HasOpenApplicationForSpaceAsync` (Draft, RevisionRequested; aynı alan) | `LeaseRepository.cs:579`; çağıranlar `LeaseService.cs:120,550`, `LeaseGroupService.cs:525` |
| Sözleşme kilitleri | Yok (`LeaseService`, `LeaseGroupService`, `LeaseApplicationRules`) | grep |
| Alan kilidi | `ISpaceLockRepository.AcquireRootLockAsync(IEnumerable<int>, SpaceLockMode)`, `KiraTakip.Space.Root.{id}`; yalnız `SpaceService` çağırır; Shared hiç kullanılmıyor; kiracı kilidi yok | `Inf/.../Spaces/SpaceLockRepository.cs:9-24` |
| Rezervasyon kilitleri | `KiraTakip.Reservation.Space.{id}` yalnız Approve (`ReservationService.cs:428`) ve Update (`:493`); talep/iptal/ret kilitsiz; kök Shared yok. Tamamlama `Reservation.Completion` | `ReservationRepository.cs:216-255` |
| Fesih tarihi | Sınır yok (tekil ve grup); grup yeniden yapılandırmada yalnız `StartDate <= TerminationDate` | `LeaseService.cs:370-395`, `LeaseGroupService.cs:350-354,405-421` |
| Ön tahsis | Entity/enum/tablo yok. `OpenRecordFlags.ActivePreAllocation` sabit `false`; `HasHistoryAsync` ön tahsisi saymıyor | `SpaceRepository.cs:103-110`, `Dom/Spaces/SpaceChangePolicy.cs:12-16` |
| `SpaceTreePolicy` | `FindNestedPairs`, `GetRootId`, `GetAncestorIds`, `IsAncestorOrSelf` hazır | `Dom/Spaces/SpaceTreePolicy.cs` |
| Zaman | `IBusinessClock` yok; `TimeProvider` kayıtlı (`InfrastructureModule.cs:82`), 3 servis kullanıyor; saat dilimi sabit `ReservationPolicySettings.TimeZoneId = "Turkey Standard Time"` ve `Web/Helpers/FormatHelpers.cs`; `LeaseExpirationService` `DateTime.Now` | ajan + grep |
| Seçici | `_SpaceTreePicker` yok; `Views/Lease/_LeaseSpaceSelect.cshtml` tek gizli `SpaceId` + Alpine liste; `GetSelectableSpacesAsync` doluluğa bakmıyor (`LeaseRepository.cs:419-449`); genel `_TreePicker` izin ağacı için (uygunluğu doğrulanmadı) | ajan |
| Kiracı portalı | Sözleşme taslağı açmıyor: `CreateDraftAsync` yalnız `LeaseController.cs:181`; `TenantLeaseController`'da POST yok → ön tahsis kuralları yalnız iç akış | grep |
| Grup | `RequestRevision` yok (yalnız sil / yeniden gönder) | ajan |
| Eşzamanlılık test deseni | `T/Integration/Spaces/SpaceConcurrencyTests.cs`, `T/Integration/Reservations/ReservationConcurrentDecisionTests.cs`; elle saat: `FixedTimeProvider`, `MutableTimeProvider` | ajan |

⚠ Doğrulanmadı: `DateTime.Now/Today` sayısı (ajan: 143 / 53 dosya), `_TreePicker` yeniden kullanımı.

## 2. Kararlar (Onur, 2026-11-30)

| # | Soru | Karar |
|---|---|---|
| E1 | Zaman ne kadar geniş taşınsın | Yeni `IBusinessClock` (TimeProvider + iş saat dilimi; `SystemSettings` anahtarı, varsayılan Europe/Istanbul, S-8). F2b'nin yazdığı/değiştirdiği yollar kullanır (sözleşme, grup, kurallar, ön tahsis, süre dolumu, alan açık kayıt). `ReservationBusinessRules` ve `FormatHelpers` sabit saat dilimi de bu kaynağa bağlanır (tek kaynak). Kalan `DateTime.Now` F3/F6 |
| E2 | Süre dolumu arka plan ayarı | Varsayılan ayar sınıfında (Enabled=true, 5 dk); appsettings'e dokunulmaz |
| E3 | Ağaç seçici | Ayrı `_SpaceTreePicker`; ağaç kök başına GET JSON (Lease modül izni, kapsam serviste); dolu/ön tahsisli düğümler **seçilen tarih aralığına göre** kilitli, tarih değişince yenilenir; K52 ata/torun seçilemez; son kontrol serviste |
| E4 | Çok alanlı taslakta kiralanan m² | Paylaşımsız alanda alanın m²'si, **sabit** (düzenlenemez); tek alanlı paylaşımsız sözleşme de buna geçer. Paylaşımlı alanda pay grup akışında |
| E5 | `LeaseOccupancyPolicy` | Kalır (sözleşme "bitişi yaklaşıyor" etiketi); dashboard/rozetler F5'te `SpaceOccupancyPolicy`'ye |
| E6 | Grup `RequestRevision` | Kapsam dışı |
| E7 | F2a düşük notları (`User.ToggleActive`, `TenantPortal…Deactivate`, `RateSchedule.AddYear`) | Ayrı küçük iş; `PaymentRouting` S-10 F4'te |
| E8 | Kiracı portalı taslak | Açmıyor (kodda doğrulandı); kurallar yalnız iç akış |

**Varsayılanla bağlanan (spec yorumu):** rezervasyon **ret** de kök Shared + alan Exclusive kilidi alır (spec listesinde yok; durum yazar). Fesih tarihi `[BaslangicTarihi, BitisTarihi]`, iki uç dahil; grup feshi aynı.

**Ara durum (Codex B01):** çok alanlı taslak açılır, kaydedilir, revizyona gider, yeniden gönderilir; **onay kapalı** (servis hatası `Lease.MultiSpaceApprovalDisabled`: "Çok alanlı sözleşme onayı F3'te açılacak."). Tek alanlı akış S-15 ile sürer.

**K62 notu:** `AddPreAllocations` yalnız yeni tablo ekler; canlıda veri çevirme gerekmez. K62 ön koşulları F2a kartında ("Son denetim").

## 3. Sıra

```
Q1a ‖ Q1b → Q2 → Q3 → (Q4a ‖ Q5a) → (Q4b ‖ Q5b) → Q6 → (Q7a ‖ Q7b) → son denetim
```

Her kart: 1 yazıcı (sonnet) + 1 denetçi (opus). Paralel kartların dosyaları kesişmez.

---

## Q1 durumu — TAMAM (2026-11-30)

- **Q1a:** `IBusinessClock` (`Application/Services/Interfaces/Settings`), `BusinessTimeZone` (çözümleyici, `TryResolve`), `Infrastructure/Settings/BusinessClock`; ayar `General.BusinessTimeZoneId` (varsayılan `Europe/Istanbul`), geçersiz değer kayıtta `SYSTEM_SETTING_INVALID_VALUE` (Onur); okuma tarafı ayar yoksa/geçersizse/**henüz yüklenmemişse** varsayılana düşer (`IOperationalPolicyProvider.TryGetCurrent`; tam pakette `ReaderlessPathTests` ile bulundu). `ReservationPolicySettings.TimeZoneId` kalktı; `FormatHelpers.Configure(IBusinessClock)` (`Program.cs`, ayarlar yüklendikten sonra); `LeaseExpirationService` clock'a geçti. Migration **`AddBusinessTimeZoneSetting`** (Onur: ayrı migration; Id verilmez, anahtar yoksa INSERT — dev DB'de Id 18 seed'in eksik-ayar adımınca dolu). Opus ONAY (2 tur).
- **Q1b:** `PreAllocationStatus`, `SpaceOccupancyPolicy` (`LeaseHoldRange`, `GetBlockers`, `OccupancyExclusions`), `PreAllocationPolicy` (`IsActive`, `GetCreateViolations`, `CanExtend`, `CanCancel`, `PlanOnDraft`) + unit testleri. `DetermineState` yazılmadı (E5, F5'te). Opus ONAY.
- Tam paket **1461/1461**.

## Q2 durumu — TAMAM (2026-11-30)

- `PreAllocation` + config (`CK_OnTahsisler_Sira`, `CK_OnTahsisler_Sozlesme`, iki filtreli index), `IPreAllocationRepository` (`GetActiveByTenantsAsync`, `GetActiveOverlappingAsync` → `OccupancyRecord`, `GetExpiredCandidateIdsAsync`, `TryChangeStatusAsync` koşullu `ExecuteUpdate`), migration **`AddPreAllocations`** (yalnız yeni tablo; DB drop edilmedi, `update` yeterli). `HasHistoryAsync` ön tahsisi sayar; `ClearDomainDataAsync` ön tahsisi önce siler; `AuditDisplayNames` "Ön tahsis"; `SpaceRepository` `IBusinessClock` alır.
- **Onur kararı (F1 boşluğu):** `GetOpenRecordsAsync` artık `OnAncestors` ve `OnSubtree`'yi de doldurur (sözleşme, aktif ön tahsis, bitmemiş rezervasyon). Sonuç: alt ağaçta açık kayıt varken üst alan pasifleştirilemez/silinemez/kullanımı değişmez; atada açık kayıt varken çocuk da (spec §5.4 girdi tanımı). m² yalnız `OnSelf` (K67). `SpaceChangePolicy` değişmedi.
- **Q4a/Q5a notu (denetim):** `TryChangeStatusAsync` `ExecuteUpdate` olduğu için audit interceptor çalışmaz; durum geçişleri audit log'a düşmez. Gerekiyorsa servis ayrıca kayıt yazar (Q4a kararı).
- Opus ONAY. Tam paket **1490/1490**.

## Q3 durumu — TAMAM (2026-11-30)

- `AcquireTenantPreAllocationLockAsync` (`KiraTakip.PreAllocation.Tenant.{id}`); `ReservationLocking`: kök **Shared** → `Reservation.Space` Exclusive (Id artan). CreateRequest (CreateAndApprove dahil), Approve, Reject, Update, Cancel, CancelTenant, Completion bu sırayla; oluştur/onay/güncellemede kilitten sonra alan aktif + Reservable (Approve için yeni, spec §6.6). İptal/ret pasif alanda serbest. TOCTOU: Cancel/CancelTenant kilitlenen ≠ okunan alan → `RESERVATION_STALE_VERSION`; Completion `false`. Kaynak adı sabiti `SpaceDecisionResourcePrefix`.
- Testler: `SpaceLockRepositoryTests`, `ReservationSpaceLockTests` (talep ↔ ata pasifleştirme yarışı, Reject sırası, alan değişti). Opus ONAY (2 tur). Tam paket **1501/1501**; son düzeltmeden sonra rezervasyon+kilit 158/158.

## Q4a durumu — TAMAM (2026-11-30)

- `PreAllocationService` (sayfa, detay, Create/Extend/Cancel; kiracı kilidi → kök kilidi → kilitli yeniden okuma → tek `now`), `PreAllocationExpirationService` + `PreAllocationExpirationBackgroundService` (reader okumaz; varsayılan açık, 5 dk, 100). Kapsam dışı detay NotFound; kiracı kapsamı `IsTenantInScopeAsync`.
- Opus ONAY (1 tur). Düşük notlar kapatıldı: yinelenen sözleşme doluluk sorgusu silindi (`ILeaseOccupancyReader` kalktı, servis `ILeaseRepository.GetLeaseOccupancyAsync` kullanır; `.Date` farkı da gitti); test vakası `sharedNotPreAllocatable` olarak adlandırıldı.

## Q5a durumu — TAMAM (2026-11-30)

- Çok alanlı taslak (`SpaceIds`), E9 ön tahsis planı, `LeaseErrorCodes`. `PlaceAsync`: kök kilitlerinden sonra alanlar yeniden okunur (aktif, Rentable, paylaşım akışı, Path; grupta m²) ve taze m² yazılır (E4). Grup Update/Resubmit/Restructure kilit sonrası üye kümesini doğrular → `Lease.ConcurrencyConflict`. Uzatmada tek `now`.
- Testler: `LeaseMultiSpaceDraftTests`, `LeasePreAllocationDraftTests`, `LeasePlacementConcurrencyTests` (pasifleştirme ve üye değişimi yarışı). Opus 2 tur: 2. turda yalnız çift kodlanmış Türkçe mesaj bulundu, ana oturum düzeltti ve `SourceEncodingArchitectureTests` (src'de bozuk Türkçe yasak) eklendi.
- Q5b'ye devir: `SpaceOccupied` hata alanı `SpaceIds`, form `SpaceId`; `LeaseDraftEditDto` geçici ilk-alan özellikleri; `LeaseController` geçici `[SpaceId]` sarması.
- Tam paket **1598/1598**.

## Q4b durumu — TAMAM (2026-11-30)

- İzinler `Internal.PreAllocation` (Module, Create "Ekle", Extend "Süre Uzat", Cancel "İptal Et"); seed'de yalnız "Tesis ve Operasyon Sorumlusu" (SistemYonetici `InternalAll`). `PreAllocationController` (Index filtre/sayfa, Create GET/POST, Extend/Cancel POST), `Views/PreAllocation/{Index,Create}`, sidebar "Ön Tahsisler".
- "Ön tahsis et" bağlantısı kartın dediği `_TreeNode` yerine seçili düğüm kartında (`Space/Tree.cshtml`; düğüm DTO'sunda bayrak yok): `IsPreAllocatable && IsActive && !IsShared && Rentable` + Create izni.
- Opus 2 tur: 1. turda Create alan listesi kapsamsızdı (alan adı sızıntısı) → `IPreAllocationService.GetCreatableSpacesAsync` (kapsamlı; yalnız ön tahsis edilebilir alanlar), kapsam dışı `?spaceId=` gösterilmez.

## Q5b durumu — TAMAM (2026-11-30)

- `GET Lease/SpaceTree` (düğüm durumu Selectable/OwnPreAllocation/Occupied/PreAllocated/NotSelectable; kapsam dışı/pasif kök → boş; grup için `shared`), `GET Lease/PreAllocationPreview` (toConvert/toRemove; kapsam dışı yalnız `hasOutOfScopeRemoval`). `_SpaceTreePicker` + `space-tree-picker.js` (yalnız `x-text`), `_PreAllocationReminder`; form `SpaceIds`, m² salt gösterim (E4), K52 istemcide engelli; `ShownPreAllocationIds` = önizleme `toRemove`.
- Kapanış: grup ResubmitGroup liste/onay hatasında `EditGroup`'a yönlendirir; `PlaceAsync`'te `PreAllocationOutOfScope` liste karşılaştırmasından önce; ağaç/önizleme kapsam dışı kiracıyı yok sayar; `GetSelectableSpacesAsync` silindi. Q5a devirleri kapandı.
- Opus ONAY (+ temizlik turu ONAY). Tarayıcıda Onur denemesi bekliyor.
- **F3'e not:** çok alanlı taslakta varsayılan tarife ilk alana göre (m² toplam); ilk alan kaldırılınca elle girilen tarife kalemleri siliniyor (`_LeaseFormScripts.cshtml` `fetchLineItems`); grup ağacı `tenantId=null` ile çağrılıyor (üyenin ata/torun ön tahsisi seçilemez görünür, servis izin verirdi); yüklü taslakta seçili alanlar snapshot ad/m² ile gösteriliyor.
- **Q7'ye not:** önizleme `toRemove` → `ShownPreAllocationIds` ile Create/UpdateDraft'ın geçtiği uçtan uca test; ResubmitGroup yönlendirme testi.

## Q6 durumu — TAMAM (2026-11-30)

- `SeedOnTahsislerAsync`: Aktif (Ofis C-201, yzCozum), Expired (K-01), Converted (K-02 → Draft SZL-000013), Cancelled (K-03); çok alanlı Draft SZL-000014 (K-04 D kökü + C Blok Depo 1 C kökü). Opus ONAY; düşük notlar (Converted HoldUntil ileri, Expired değiştiren null) ana oturumda düzeltildi.
- DB drop + update (3 F2b migration'ı) + uygulama açılışında seed: hatasız, log temiz (bilinen EF uyarıları). Seed'li DB'de tam paket **1645/1645**.

## Q7 durumu — TAMAM (2026-11-30)

- **Q7a** (`Integration/PreAllocations/{AcceptanceKit, PreAllocationAcceptanceTests}`, `Integration/Leases/LeaseOccupancyAcceptanceTests`): §3.1 Kat 1 uçtan uca; §4.1 kural 1–8 (kural 6 DB check `CK_Alanlar_Bayraklar`, servis tarafı `sharedNotPreAllocatable`; kural 9 mevcut `PreAllocationServiceTests`/`ExpirationServiceTests`); 4 yön × self/ata/torun çakışma; kardeşler; sayısal önek iki yönde; Ended/Terminated son gün dahil, ertesi gün serbest; kapsam; grup K65; önizleme → `ShownPreAllocationIds` uçtan uca. İlk koşuda 3 + sonra 1 kırık, hepsi test kurulum/iddia hatası (üretim hatası yok).
- **Q7b** (`Integration/Concurrency/*`, `Architecture/Spaces/LockOrderArchitectureTests`): Kat 1 ↔ Ofis 101 taslak yarışı, taslak ↔ ön tahsis süre dolumu, ön tahsis Create ↔ taslak (deterministik kilit bekleme + 3 turluk paralel); kilit sırası taraması tüm kiracı kilidi çağrı yerlerinde. Mevcutla kapsananlar: `SpaceConcurrencyTests`, `ReservationSpaceLockTests`, `PermissionScopeArchitectureTests`, `SpaceControllerArchitectureTests`. Harness'teki geniş denetim kaydı silme kaldırıldı.
- Opus ONAY (ikisi; notlar kapatıldı). Tam paket **1680/1680**; koşu öncesi/sonrası tüm tablo satır sayıları aynı.

## Q1a — İş saati (`IBusinessClock`)

- **Dosyalar:** yeni `App/.../IBusinessClock` + `Inf` uygulaması (TimeProvider + saat dilimi), DI kaydı; `SystemSettings` tanımına saat dilimi anahtarı (varsayılan `Europe/Istanbul`; Windows'ta çözümleme `TimeZoneInfo.FindSystemTimeZoneById` IANA/Windows ikisini de dener); `ReservationBusinessRules.GetCurrentTime` ve `ResolveTimeZone`, `ReservationPolicySettings.TimeZoneId` kaldırılır; `FormatHelpers` aynı kaynağa; `LeaseExpirationService` `DateTime.Now` → clock.
- **Testler:** saat dilimi çevirisi (UTC→İstanbul), ayar yoksa varsayılan, elle saat (`MutableTimeProvider` deseni) ile `LeaseExpirationService`.
- **Kabul:** mevcut rezervasyon ve sözleşme süre dolumu testleri yeşil; yeni testler yeşil.

## Q1b — `SpaceOccupancyPolicy`, `PreAllocationPolicy` (Q1a ile paralel; yalnız `Dom` + `T/Unit`)

- **`SpaceOccupancyPolicy`** (`Dom/Spaces/`): spec §5.2 — `LeaseHoldRange` (Active/Draft/RevisionRequested/Ended → `[start,end]`, Terminated → `[start, terminationDate]`), `GetBlockers(target, records, exclusions)` ata/torun/kendisi, aynı grup birbirini engellemez, aynı kiracının sözleşmeleri dışlanmaz; `DetermineState` (Empty/PreAllocated/PartiallyOccupied/Occupied, Kiralanamaz torunlar hesaba girmez).
- **`PreAllocationPolicy`** (`Dom/Spaces/`): spec §5.3 — `IsActive` (`now < holdUntil`, eşitlikte bitmiş), `GetCreateViolations` (Kiralanabilir + `IsPreAllocatable` + aktif + paylaşımsız, `holdUntil > now`, `start <= end`), `CanExtend`, `CanCancel`, `PlanOnDraft` (kendi alanındaki dönüşür, diğer aktifler — ata/torun dahil — kaldırılır).
- **`PreAllocationStatus` enum** bu kartta (`Active=1, Converted=2, Removed=3, Expired=4, Cancelled=5`).
- **Testler:** örnek tablolu; analiz §3.1 Kat 1 senaryosu; durum aralıkları; dışlamalar; grup; `now == HoldUntil`.
- **Kabul:** `T/Unit` yeni testleri yeşil; DB'ye dokunmaz.

## Q2 — `PreAllocation` şeması (tek yazıcı, tek başına; migration fazı)

- **Dosyalar:** `Dom/Models/Entities/PreAllocation.cs` (spec §4.2 tablo), `Inf/Persistence/Configurations/Spaces/PreAllocationConfiguration.cs` (FK Restrict, check sıra ve `[Durum] <> 2 OR [SozlesmeId] IS NOT NULL`, iki index silinmemişler), `ApplicationDbContext` DbSet; `IPreAllocationRepository` + uygulama (aktifleri kiracıya göre, alana/yol önekine ve tarih kesişimine göre, süresi dolan adaylar, koşullu durum UPDATE `WHERE Durum = 1` etkilenen satır sayısı döner); `SpaceRepository.GetOpenRecordsAsync` ön tahsis bayrağı (aktif = `Durum=1 AND now < TahsisBitis`), `HasHistoryAsync` ön tahsisi sayar; `SeedDataService.ClearDomainDataAsync` ön tahsisi alanlardan önce siler.
- **Ana oturum:** `migrations add AddPreAllocations` → `dbcontext info` (DB adı) → drop + update → uygulama bir kez (seed).
- **Testler:** repository sorguları (aktiflik sınırı, yol öneki `/5/`–`/50/`), açık kayıt bayrağı ile `SpaceService` m²/pasifleştirme reddi, geçmişli alan silinmez.
- **Kabul:** tam paket yeşil.

## Q3 — Kilit protokolü (spec §6.1)

- **Dosyalar:** `ISpaceLockRepository`/`SpaceLockRepository`: `AcquireTenantPreAllocationLockAsync(IEnumerable<int> tenantIds)` (`KiraTakip.PreAllocation.Tenant.{id}`, Id artan, Exclusive); kök kilidinde Id artan sıra garanti. `ReservationService` yazma yolları (Create, CreateRequest, Approve, Update, Cancel, CancelTenant, Reject): transaction → kök **Shared** → `Reservation.Space` Exclusive (Id artan) → alan aktif + `Reservable` yeniden kontrol. `ReservationCompletionService`: kök Shared + alan kilidi, sonra `Reservation.Completion`. `SpaceService` kök kilitleri sırası değişmez.
- **Sözleşme yolları bu kartta değil** (Q5a).
- **Testler:** rezervasyon ↔ alan pasifleştirme eşzamanlılığı (spec §11 F2b kabul); kilit sırası mimari testi (rezervasyon yolu kök kilidinden önce alan kilidi almaz).
- **Kabul:** rezervasyon testleri + yeni testler yeşil.

## Q4a — `PreAllocationService` + süre dolumu (Q5a ile paralel)

- **Dosyalar:** `App/Services/Spaces/PreAllocationService.cs` (+ arayüz, DTO'lar): Oluştur (transaction → kiracı kilidi → kök kilidi → `GetCreateViolations` → doluluk `SpaceOccupancyPolicy`, kiracının kendi kayıtları dahil → INSERT), Uzat (yalnız aktif, yeni `HoldUntil > now`, aynı kilitler), İptal (yalnız aktif → `Cancelled`), liste/detay (kapsam serviste: alan kullanıcının kapsamında). `App/Services/Spaces/PreAllocationExpirationService.cs` (adaylar `Durum=1 AND HoldUntil <= now` → kiracı + kök kilidi → koşullu UPDATE `Expired`; reader okumaz). `Web/HostedServices/PreAllocationExpirationBackgroundService.cs` (`LeaseExpirationBackgroundService` deseni, `PeriodicTimer`) + ayar sınıfı varsayılanları (E2) + kayıt.
- **Zaman:** işlem anı kilitlerden sonra bir kez `IBusinessClock`'tan.
- **Testler:** oluştur/uzat/iptal kuralları, kapsam dışı alan reddi, süre dolumu (elle saat), koşullu UPDATE çakışması.
- **Kabul:** yeni testler yeşil.

## Q5a — Çok alanlı sözleşme taslağı (Q4a ile paralel)

- **Dosyalar:** `LeaseReviewDtos.cs` (Create/Update/Resubmit: `IReadOnlyList<int> SpaceIds` + gösterilen ön tahsis listesi + `ConfirmPreAllocationRemoval`; `RentedArea` kalkar, E4), `LeaseDraftEditDto` (alan listesi), `LeaseService` (Create/Update/Resubmit/Approve/Extend/Terminate), `LeaseApplicationRules` (doğrulama, `ActivateAsync`, `EnsureExtensionAllowedAsync`), `LeaseGroupService`, `ILeaseRepository`/`LeaseRepository` (`HasOverlappingActiveLeaseAsync` → doluluk kayıtları sorgusu: tarih kesişen sözleşme + aktif ön tahsis, hedef alanın ata/torun yolları; `GetSelectableSpacesAsync` dokunulmaz → Q5b'deki ağaç sorgusu), `ReplaceLeaseAreasAsync` N alan.
- **Taslak sırası (spec §6.3):** 1) girdi → 2) kilitsiz doğrulama: her alan Kiralanabilir + aktif, K52 `FindNestedPairs`, paylaşımlı alan yalnız grup akışında, kiracı kategorisi, alan tekrarı yok → 3) transaction → kiracı kilidi → aktif ön tahsisleri oku → kök kümesi (alanlar + dönüşecek/kaldırılacak ön tahsis alanları) → kök kilitleri Id artan → 4) ön tahsisleri yeniden oku, gösterilen listeyle karşılaştır; farklı ya da yeni kök → dur (`Lease.PreAllocationListChanged`) → 5) `PlanOnDraft`; kaldırılacak biri kapsam dışıysa engel (K65; ad/tarih gösterilmez); kaldırma onayı yoksa dur → 6) her alan `GetBlockers` (dönüşecek + kaldırılacak dışlanır) → 7) yaz: sözleşme + `SozlesmeAlanlari` (anlık kopya, `KiralananAlan` = alan m²) + ön tahsis koşullu UPDATE (`Converted` + `LeaseId` / `Removed` + neden "Başka alan için taslak: SZ-…").
- **Tek açık başvuru kuralı** her alan için korunur.
- **Onay:** kök kilitleri → doluluğu yeniden kontrol → **çok alanlıysa engel** (`Lease.MultiSpaceApprovalDisabled`) → bugünkü akış. `ActivateAsync` ilk alan varsayımı tek alan şartıyla korunur.
- **Uzatma:** kök kilitleri → uzatılan dönem için doluluk (yeni policy) → bugünkü akış.
- **Fesih:** `TerminationDate ∈ [StartDate, EndDate]` (`Lease.TerminationDateOutOfRange`); grup feshi aynı.
- **Grup:** Create/Update/Resubmit/Approve/Extend/Terminate/Restructure aynı kilit protokolü; grup taslağında K24/K45 ve K65 her üye kiracı için (kiracı kilitleri Id artan); doluluk aynı grup Id'siyle dışlanır.
- **Silinen taslak:** dönüşmüş ön tahsis geri gelmez (K45).
- **E9 (Onur, 2026-11-30):** aynı kiracının taslaktaki alanda tarihleri taslak dönemiyle **kesişen** aktif ön tahsisi dönüşür; aynı alandaki **kesişmeyen** ön tahsis **dokunulmaz** (aktif kalır). Diğer alanlardakiler (ata/torun dahil) K24 gereği kaldırılır. `PreAllocationPolicy.PlanOnDraft` taslak dönemini ve ön tahsis tarihlerini alacak şekilde değişir (Q1b testleri güncellenir).
- **Zaman:** `IBusinessClock`.
- **Testler:** (Q7'de geniş kabul) bu kartta: çok alanlı taslak oluştur/güncelle/yeniden gönder, K52 reddi, ata/torun çakışması, Ended/Terminated aralığı, onay engeli, fesih sınırı, dönüşen/kaldırılan ön tahsis, K65, liste değişti.
- **Kabul:** sözleşme + grup testleri yeşil; çözüm derlenir (Web Q5b'ye kadar tek alanı listeye sarar — derleme için en dar uyarlama, davranış Q5b'de).

## Q4b — Ön tahsis ekranları ve izinler (Q5b ile paralel)

- **Dosyalar:** `PermissionCatalog` `Internal.PreAllocation` (`Module`, `Create`, `Extend`, `Cancel`) + katalog kaydı; `docs/permission-catalog.md`; rol seed'i (`SeedDataService` iç roller); `Web/Controllers/PreAllocationController.cs` (Index liste + filtre, Create GET/POST — alan ağacından gelinebilir `?spaceId=`, Extend POST, Cancel POST; her POST kendi izni); `Views/PreAllocation/*`; `_Sidebar.cshtml` Alanlar altında "Ön Tahsisler"; alan ağacı düğümünde "Ön tahsis et" bağlantısı (`Views/Space/_TreeNode.cshtml`, yalnız `IsPreAllocatable` + izin).
- **Testler:** mimari (her `[HttpPost]` kendi izni), izin kataloğu testleri.
- **Kabul:** yeni + izin testleri yeşil; ekranlar Onur'un tarayıcı denemesine.

## Q5b — Ağaç seçici ve sözleşme formu (Q4b ile paralel)

- **Dosyalar:** `Views/Shared/_SpaceTreePicker.cshtml` (+ küçük JS, Alpine; Tailwind, inline style ve hex yok); `LeaseController` GET JSON `SpaceTree(rootId, startDate, endDate, tenantId, leaseId?)` (Lease modül izni; servis kapsamı uygular; düğümde durum: seçilebilir / dolu / ön tahsisli / kiracının kendi ön tahsisi), Create/Draft/UpdateDraft/Resubmit çok alan; ön tahsis hatırlatma listesi + "kaldırmayı onaylıyorum" kutusu; `CreateLeaseViewModel`, `LeaseDraftViewModel`, validator'lar (en az 1 alan); `_LeaseSpaceSelect*` → seçici; grup formu tek paylaşımlı alan (seçici paylaşımlı modda). Servis tarafı ağaç sorgusu `LeaseService`/`LeaseRepository`'ye (Q5a sonrası, aynı dosyalara sıralı dokunulur).
- **Testler:** controller izin mimarisi; ağaç JSON kapsam testi (kapsam dışı kök boş/Forbidden).
- **Kabul:** testler yeşil; Onur tarayıcıda dener.

## Q6 — Seed (tek yazıcı)

- **Dosyalar:** `SeedDataService` / `SpaceSeedData`: aktif, süresi dolmuş, dönüşmüş, iptal ön tahsis örnekleri; çok alanlı taslak (farklı köklerden, K31); `ClearDomainDataAsync` sırası (Q2'de eklendiyse doğrula).
- **Ana oturum:** drop + update + seed; uygulama açılır, log temiz.
- **Kabul:** seed hatasız; tam paket yeşil.

## Q7a ‖ Q7b — Kabul testleri

- **Q7a integration (`T/Integration/PreAllocations/`, `T/Integration/Leases/`):** analiz §3.1 Kat 1 senaryosu; analiz §4.1 kuralları 1–9; ata/torun çakışmaları; Sona erdi ve feshedilmiş sözleşmenin tuttuğu aralıklar; grup üyelerinde K24/K45/K65; kapsam: kapsam dışı alanda ön tahsis listelenmez/oluşturulamaz.
- **Q7b eşzamanlılık + mimari (`T/Integration/Concurrency/`, `T/Architecture/`):** aynı anda Kat 1 + Ofis 101 taslağı (biri kazanır); alt alan ekleme ↔ üstü pasifleştirme; rezervasyon ↔ pasifleştirme (Q3'te yazıldıysa doğrula); taslak ↔ başka kökteki ön tahsisin süre dolumu. Mimari: ön tahsis ve sözleşme yollarında kilit sırası, arka plan servisi reader okumaz, `PreAllocationController` POST izinleri.
- **Kabul:** tam paket yeşil; koşu öncesi/sonrası tablo satır sayıları aynı.

## Son denetim

Birleşik değişiklik + tam test sonucu → 1 opus denetçi. Sonra `PROGRESS.md`, spec §11 F2b işareti, Vault iş notu; isteğe bağlı Codex.

**Sonuç — ONAY (2026-11-30):** Kritik/Önemli bulgu yok. Kilit sırası, kapsam, izinler, migration'lar (canlı veriye yalnız yeni tablo + koşullu INSERT), B01 (tekil + grup onay ve uzatma kapalı), test temizliği tutarlı.
- Düşük, kapatıldı: önizleme kapsam dışı `SpaceIds`'i yok sayar (`LeaseService.GetPreAllocationPreviewAsync`, test `PreAllocationPreview_ShouldIgnoreSpaceOutsideScope`).
- Düşük, açık (F2a'dan kalma, E1 gereği ayrı iş): `LeaseApplicationRules` onay/eski yollarında `LeaseActivityLog.TransactionDate`/`ActionDate = DateTime.UtcNow`; F2b yolları `clock.Now` yazıyor → aynı kolonda UTC/yerel karışık. **Kapandı 2026-12-01 (Onur: standart iş saati):** onay ve taslak kaydı `clock.Now`, ekranda `ToLocalTime` kalktı; sonra **tüm proje** iş saatine geçti (aşağıda "Zaman standardı"); geçmiş verisi o işin migration'ıyla çevrilir. **Dağıtım şartı:** uygulama açılışta migration çalıştırmaz; bu migration yeni kod kayıt yazmaya başlamadan, aynı bakım penceresinde uygulanmalı, yoksa yeni kayıtlar ikinci kez +3 saat kayar. Tam paket 1703/1703, opus ONAY.
- **Zaman standardı (2026-12-01, Onur: tüm projede tek standart Türkiye iş saati):** DB'ye yazılan ve iş kuralında kullanılan her zaman `IBusinessClock.Now/Today`; ekran çevirmez (`ToLocalTime` ve `FormatHelpers` çevirisi kalktı). `DateTime.UtcNow/Now/Today`, `DateTimeOffset.UtcNow/Now`, `TimeProvider.System` yasak; mimari test `BusinessTimeArchitectureTests` (izinli: `BusinessClock`, `SecureTokenService` — Unix saniye HMAC, saklanan son tarih `ToBusinessTime` ile çevrilir —, DI kaydı, tasarım zamanı fabrikası). `ApplicationDbContext` CreatedAt/UpdatedAt clock'tan. Migration `NormalizeTimesToBusinessTime`: eski kodun UTC yazdığı sütunlar (42 tablonun CreatedAt/UpdatedAt'i, HareketGecmisleri/SanalPosIslemOlaylari CreatedAt, belge geçersizlik, davet ve şifre sıfırlama tarihleri, sanal POS tarihleri, AlanTarihcesi.Tarih, mağaza hesap geçerliliği, inceleme geçmişi, işlem geçmişinde yalnız Creation) +3 sa çevrilir; `DateTime.Now` ile yazılanlar zaten TR (Onur: canlı sunucu UTC+3), dokunulmaz; Down sütun bazında simetrik. Test `NormalizeTimesMigrationTests`, `TokenExpiryBusinessTimeTests`. Denetim turunda bulunan: şifre sıfırlama/davet son tarihi token servisinden UTC geliyordu (şifre sıfırlama hiç çalışmayacaktı) → düzeltildi. 2 yazıcı + opus denetçiler ONAY; tam paket 1706/1706. **Dağıtım şartı:** migration tekrar çalıştırılmaya dayanıklı değil (her çalışmada +3 sa). Uygulama durdurulur, migration canlı DB'ye tek kez uygulanır, sonra yeni kod başlatılır; arada ne eski ne yeni kod DB'ye yazmamalı (büyük tablolar için bakım penceresi).
- **Codex F2b-sonrası denetimi (2026-12-01):** SON-01 (orta) grup üyesinde tekil `RegenerateAsync`/`UpdateDueDateAsync` grup sürümünü değiştirmiyordu → Onur kararı: grup sürümüne katılır (kök kilidi + `ILeaseRepository.TouchGroupAsync`); testler `MemberRegenerate_…`, `MemberDueDateUpdate_…`. SON-02 (tarih migration'ı sınıflandırması) zaman standardı işiyle kapandı: migration artık sütun bazında, tahmin yok. Önceki F2B-01/02 ve endpoint izinleri: bulgu yok. Not: tarih migration'ı saat dilimini 'Turkey Standard Time' sabit kullanır; canlıda `General.BusinessTimeZoneId` değiştirilmişse uyumsuz.
- Gözlem: Approve kilidi sözleşmenin o anki köklerine alınır; eşzamanlı UpdateDraft alanı başka köke taşırsa tutarsızlık oluşmaz (taslak yeni kökte doluluk olarak kayıtlı); alan değişiminde RowVersion değişmemesi F2a'dan.
- Açık (önceki kartlardan): F2a düşük izin notları (E7); F3 notları (Q5b durumu); Onur tarayıcı denemesi (Q4b/Q5b ekranları).
- Tam paket **1681/1681**.

**Codex denetimi (2026-12-01):** iki bulgu, ikisi düzeltildi; opus ONAY; tam paket **1684/1684**.
- F2B-01 (yüksek): UpdateDraft/ResubmitRevision durum+RowVersion'ı kilitten önce sınıyordu; yalnız alan/tarife değişince sözleşme satırı UPDATE olmadığından RowVersion sınanmıyordu; mevcut kök kilitlenmiyordu → eşzamanlı onaydan sonra Active sözleşmeye ikinci alan eklenebiliyordu (B01 aşımı). Yukarıdaki "Gözlem" bu açığı kaçırmıştı. Düzeltme: `LeasePlacementRequest.AdditionalLockPaths` (mevcut kökler de kilitlenir), kilit sonrası `EnsureUnchangedSinceLoadAsync` (`ILeaseRepository.GetDecisionStateAsync`), her güncellemede `UpdatedAt` ile RowVersion değişir. Test `LeaseDraftUpdateVsApprovalConcurrencyTests` (3; düzeltme geri alınınca kırıldığı doğrulandı).
- F2B-02 (orta): `AddBusinessTimeZoneSetting.Down` önceden var olan ayarı da siliyordu → Down bilinçli boş.
- Not (opus, ayrı iş): grup akışlarında (`LeaseGroupService`) RowVersion kontrolü yok; üye kümesi aynı kalıp yalnız tarih/tarife değişirse eski sayfayla grup onayı geçebilir (F2b öncesinden). **Kapandı 2026-12-01:** `SozlesmeGruplari.RowVersion` (migration `AddLeaseGroupRowVersion`), yedi grup işlemi `ExpectedRowVersion` alır, kilit sonrası sürüm yeniden okunur, her işlem sürümü değiştirir (`LeaseErrorCodes.GroupConcurrencyConflict`); test `LeaseGroupConcurrencyTests` (11). Tam paket 1699/1699, opus ONAY.
