# P7f — Kapsam işlem matrisi

Kaynak: 4 okuma ajanı (2026-11-27), Codex denetimi 6 sonrası; rev. 4: Codex denetimi 7 düzeltmeleri; rev. 5: Codex 8 N01. Kart: [`refactor-alan-f2a-parcalar.md`](refactor-alan-f2a-parcalar.md) `## P7f`.

**Sınıflar** (Codex 7: sınıf ve mimari test **operasyon** bazlıdır — aynı servis K ve I/S metot taşıyabilir; S/B/I operasyonların çağrı yolu reader okumaz, K girişleri doldurulmamış reader'da hata verir)
- **K** kullanıcı kapsamlı: servis kapsamı `IPermissionScopeReader`'dan okur; liste repo süzgeciyle, tekil kayıt hedef alanın `Includes`'u ile; kapsam dışı → Forbidden (tekilde mevcut koda göre NotFound/Forbidden korunur).
- **KT** K + kiracı eşleşmesi (kiracı portalı): alan kapsamı VE `TenantId` birlikte.
- **G** izinle global: kapsam okunmaz; yalnız policy. "Yalnız global kullanıcı" şartı taşıyan işlem G değil K'dır (reader `GlobalAccess`).
- **B** bootstrap/anonim/token: kapsam okunmaz, reader'a bağlanmaz.
- **S** sistem bakım/arka plan/settlement: kapsam okunmaz, reader'a bağlanmaz.
- **I** yetkilendirilmiş hedefin internal çözümü: çağıran hedefi yetkilendirmiştir; kapsam okunmaz (ata zinciri, hesap, iç yardımcı). Dışarıdan (controller) doğrudan çağrılamaz ya da çağıran K metottan sonra çağırır.

Kısaltma: Svc=`src/KiraTakip.Application/Services`, Web=`src/KiraTakip.Web/Controllers`.

## 1. Alan, rezervasyon, tarife, mağaza (paket F2)

| Metot | Sınıf | Kontrol / değişiklik |
|---|---|---|
| SpaceService.GetRootsAsync, GetTreeAsync, GetDetailAsync, GetHistoryAsync, GetAddressAsync, UpdateAddressAsync, UpdateAsync, Deactivate/Activate/DeleteAsync, GetDeletePreviewAsync | K | `scope` parametresi kalkar, reader. Repo `GetRootRowsAsync(scope)` kalır |
| SpaceService.CreateAsync | K | Kök: `HasGlobalAccess`; alt: ebeveyn `Includes` (bugünkü kural) |
| SpaceService.EnsureInScopeAsync | K | Controller çağrısı kalkar; servis içi yardımcı |
| SpaceService.GetActiveOptionsAsync | G | Tek G katalog API'si (PaymentStoreRouting, E3). AdminUserService K girişinde sonucu reader kapsamıyla keser (S2/D1); metot çağırana göre gizlice farklı davranmaz |
| SpaceScopeService.BuildAsync | B | Reader okumaz (kapsamı üreten zincir) |
| SpaceRateService.GetListAsync, SaveAsync | K | Hedef alan `Includes`; ~~Save'de `NotRentable` → `SPACE_RATE_NOT_RENTABLE` (S5)~~ (2026-12-04 Onur kararıyla kaldırıldı; üst tarife mirası). Controller `EnsureInScopeAsync` kalkar |
| SpaceRateService.DeleteAsync | K | Codex 7 R03: imza `DeleteAsync(expectedSpaceId, rateId)`; `tarife.SpaceId == expectedSpaceId` **ve** alan `Includes` ayrı ayrı kontrol; controller `GetListAsync` aitlik ön kontrolü kalkar |
| SpaceRateService.GetDescendantRatesAsync | K | Seçili alan `Includes` (K14: üst alana yetkili alt ağacın tamamına yetkilidir); alt ağaç tek sorgu `Path.StartsWith && Id != seçili`, silinmişler hariç; repo reader almaz |
| SpaceService.GetDescendantReservationRulesAsync | K | Aynı: seçili alan `Includes`, alt ağaçtaki kendi kuralları (miras değil), silinmişler hariç |
| SpaceService.GetEditLockInfoAsync | K | Alan `Includes`; kilit `SpaceChangePolicy.IsAreaLocked(GetOpenRecordsAsync)`, `UpdateAsync` ile aynı kural |
| SpaceAttributeService.GetValuesAsync, SaveValuesAsync | K | Hedef alan `Includes`; GetValues no-tracking okuma |
| SpaceAttributeService tanım CRUD ve GetTypeSuggestionsAsync, SpaceTypeService, ReservationService.GetRateRuleChargeTypeOptionsAsync | G | S4 katalog |
| ReservationService liste (GetAll/Page/CancelledCount), GetFormOptionsAsync, GetCalendarAsync, GetRateRuleSpaceOptionsAsync (bellek süzgeci → repo), GetRateRulesPagedAsync | K | Repo scope non-nullable |
| ReservationService.GetSpaceReservationsPageAsync, GetSpaceReservationCountAsync (alan detayı Rezervasyonlar sekmesi, Faz 2) | K | Hedef alan `EnsureAccessScope(path)` (reader); repo `Space.Path.StartsWith` + aktör kapsamı non-nullable parametre |
| ReservationService GetById, CheckAvailability, Cancel/Approve/Reject, TransferToCharge, GetRateRuleById, SaveRateRule (mevcut + hedef alan), ToggleRateRuleStatus | K | `EnsureAccessScope(path)` reader'dan |
| ReservationService Tenant* (GetTenantReservations*, GetTenantById, CancelTenant, GetTenantCalendar), CreateRequestAsync (kiracı yolu) | KT | Kiracı sahipliği + kapsam |
| ReservationService.CalculateAsync, CreateRequestAsync, UpdateAsync | K + I | Hedef alan K; miras kural (`GetActiveForSpaceAsync`) I. Seçilen kiracı (Codex 10 U01): iç kullanıcıda D2 `IsInScopeAsync` (Update'te yalnız kiracı değişirse), kiracı kullanıcısında kendi TenantId; kapsam dışı = bulunamadı yanıtı |
| ReservationBusinessRules.EnsureAccessScope | K | Parametre kalkar, reader enjekte; diğer kurallar değişmez |
| ReservationCompletionService | S | Reader'a bağlanmaz |
| RateHierarchyService.GetParentForAsync | I | İki tüketici: `LeaseController.Details:114` (önce kapsamlı `LeaseService.GetDetailsAsync`) ve alan detayı Tarifeler sekmesi `SpaceController.Tree` (önce kapsamlı `GetTreeAsync`/`GetDetailAsync`, Faz D 1b); ikisi de yetkili hedefle çağrılır, hedefin atasının adı/tarifesi gösterilir (D5); ürün sahibi alan detayında da onayladı (2026-12-04) |
| SpaceRateResolver, RateResolverService, BatchRateResolver, PaymentStoreResolver | I | Kapsam süzgeci yok; hedef yetkisi çağıranda |
| PaymentStoreRoutingService (+BusinessRules) | G | E3 |
| Ölü: ReservationService.CreateAsync, RateHierarchyService.GetReservationParentAsync | — | D6: çağıran yoksa silinir |

Ata zinciri sorguları (I, süzgeçsiz kalır): `ReservationRateOverrideRepository.GetActiveForSpaceAsync/GetInheritedForSpaceAsync`, `PaymentStoreRoutingRepository.GetResolutionCandidateAsync`, `SpaceRateRepository.GetActiveRatesAsync/GetParentRowsAsync`, `SpaceRepository.GetPathsAsync/GetAncestorsAsync`, `SpaceService.CreateCoreAsync/UpdateCoreAsync` içindeki `AnyReservableAsync/HasReservableDescendantAsync`.

## 2. Belge ve tahakkuk (paket F3)

| Metot | Sınıf | Kontrol / değişiklik |
|---|---|---|
| DocumentService.GetListAsync, GetListsAsync (toplu), DownloadAsync, DeleteAsync | K / KT | S3: sözleşme ve ödeme belgesi → sahip bağlamı + alan kapsamı (+ kiracı kullanıcıda TenantId); kiracı (şirket) belgesi → TenantId / iç kullanıcıda kiracı kapsamı (D2, D3). `AccessScope` null = kontrolsüz yolu kalkar. Toplu listede kapsam dışı sahipler boş |
| DocumentService.UploadAsync (generic) | K / KT | DocumentController girişi; generic izin tablosu (sahip türü × izin) yalnız bu girişe |
| Belge özel girişleri (Codex 7 R04) | K / KT + I | (a) Sözleşme taslağına yükleme (`LeaseController.UploadDraftDocument`): `Lease.UploadDraftDocument` izni + sahiplik + alan kapsamı; `Lease.Edit` aranmaz. (b) Yeni kayıt belge çekirdeği I: `TenantService.CreateAsync:91`, taslak oluşturma `:660`, `PaymentService.ReportTenantPaymentAsync:178` — yalnız aynı işlemde oluşturulan kaydın Id'siyle; dış girdiden `bypass` bayrağı yok. Kiracı `Tenant.Payment.Report` ile kendi dekontunu ekler, `Internal.Payment.UploadReceipt` aranmaz |
| DocumentService.GetTypesAsync | G | |
| DocumentController `BuildAccessScopeAsync` (izin → sahip türü, cache) | — | Servise (ör. `IDocumentAccessPolicy`) taşınır; controller cache okumaz |
| ChargeService.GetListAsync, GetPagedAsync, GetIndexOptionsAsync, GetDetailsAsync | K | GetDetails'e kapsam (ChargeController:53 ve PaymentService `IsOutsideScope` buraya) |
| ChargeService.GetTenantDetailsAsync, GetTenantChargeIndexAsync | KT | |
| ChargeService.GetCurrentLeaseChargeAsync, GetManualLeaseChargeSummaryAsync, GetTenantLeaseDataAsync | I | Çağıran sözleşmeyi yetkilendirmiş; nullable scope kalkar |
| ChargeService.UpdateDelaysAsync | S | E4 |
| ChargeService.UpdatePaidAmountAsync | I / S | Ödeme onay/ret (I, ödeme önceden yetkilendirildi); online tamamlama (S, E1). K yardımcılarına (GetDetails/GetTenantDetails) bağlanmaz |
| ChargeGenerationService Generate/Regenerate/CancelFuture/RecalculatePendingDueDates | I | Seed (S) ve sözleşme servisleri |
| ChargeGenerationService.ComposeLineItemsAsync | K + I | İkiye bölünür: dış giriş (`GetDefaultLineItems`) K; I çekirdek **tüm iç çağıranlar** için: `LeaseApplicationRules:247` ve `GenerateForLeaseAsync:62` (seed ve Regenerate buradan geçer). Çekirdek `LeaseRepository.GetDetailsAsync:223` yerine filtresiz isimli iç sorgu kullanır. Dış giriş kiracıyı da D2 ile yetkilendirir (Codex 10 U02; kapsam dışı = `Tenant.NotFound`) |
| ManualChargeService liste, Create, Cancel, GetActiveLeases, GetActiveSpaces | K | |
| ManualChargeService.GetManualChargeTypesAsync | G | |
| ChargeReminderService | K | |
| Ölü: ManualChargeService.GetAllAsync | — | D6 |

## 3. Sözleşme ve grup (paket F4)

| Metot | Sınıf | Kontrol / değişiklik |
|---|---|---|
| LeaseService GetAll/Paged/TerminatedCount, GetSelectableSpaces, CreateDraft, GetDraftForEdit, Update/Resubmit/RequestRevision/Approve/DeleteDraft, Extend/Terminate/UpdateDueDate/Regenerate, GetDefaultLineItems | K | Statik `EnsureLeaseInScope/EnsureSpaceInScope` → reader'dan okuyan örnek metot |
| LeaseService.GetSpaceLeasesPageAsync, GetSpaceLeaseCountAsync (alan detayı Sözleşme Geçmişi sekmesi, Faz 2) | K | Hedef alan `IsSpaceInScope` (Forbidden/NotFound); repo alt ağaç + `ApplyAllAreasScope` (K32) |
| LeaseService.GetSpaceLeaseSummariesAsync (alan kartında ve seçili düğümde aktif kiracı etiketi, sözleşme/grup linki ve "Dolmak üzere"; Faz 2, 2. tur) | K | Yalnız kapsamdaki alanlar; sözleşmenin tüm alanları kapsamda değilse alan sözlükten çıkar (ad, link ve rozet yok; kart yalnız Dolu rozeti), K32. Görünmeyen satır repository sınırında sıfırlanır (Id 0, ad boş, grup/durum/tarih varsayılan). `LeaseId` yalnız tüm satırlar aynı sözleşmeyse, `LeaseGroupId` yalnız `LeaseId` boşken ve tüm satırlar aynı dolu gruptaysa dolu. `IsExpiringSoon` alanı tutan tüm sözleşmeler Active/Terminated ve `LeaseOccupancyPolicy.IsExpiringSoon` (eşik `Lease.ExpiringSoonStatusDays`) ise true. Sözleşme seçimi doluluk rozetiyle aynı `SpaceOccupancyPolicy.LeaseHoldRange` kuralı. Alanın kendi sözleşmesi yoksa en yakın atanın (alanın `Path` zincirinden) sözleşmesinin kiracısı gösterilir; kendi sözleşmesi öncelikli. Ata sözleşmesi kapsam dışı alan içeriyorsa (veya ata alanda görünmez sözleşme varsa) aynı K32 kuralıyla alan sözlükten çıkar. Ata alanlar kapsam süzgecinden geçmez, görünürlük sözleşme düzeyinde belirlenir |
| LeaseService.GetDetailsAsync | K | LeaseController:66 kontrolü servise; repo `GetDetailsAsync(id, scope)` |
| LeaseService.GetByTenantAsync | K | LeaseController:91 süzgeci servise |
| LeaseService.GetReviewHistoryAsync | K | Önce sözleşme yetkisi, sonra tarihçe |
| LeaseService.GetTenantDetailsAsync, GetTenantPortalLeasesPageAsync | KT | |
| LeaseService.GetBySpaceAsync, GetDepositsAsync | I | LeaseController Details/TenantController/TenantLeaseController yetkilendirmiş |
| LeaseGroupService tüm public (Create/Update/Resubmit/Delete/Approve/Extend/Terminate/Restructure/GetDetail) | K | |
| LeaseGroupService.GetLinkByLeaseIdAsync | I | |
| LeaseApplicationRules.ValidateApplicationDataAsync, ActivateAsync | K | Parametre kalkar |
| LeaseApplicationRules.EnsureExtensionAllowed, EnsureRateOverrides, AddReview | I | |
| LeaseExpirationService | S | |
| StatisticsService | I | Saf hesap ya da yetkilendirilmiş sözleşme |
| Ölü: LeaseService.GetTenantPortalLeasesAsync | — | D6 |

## 4. Ödeme, banka, rapor (paket F5)

| Metot | Sınıf | Kontrol / değişiklik |
|---|---|---|
| PaymentService GetAll/Paged/GetById/GetCreationContext/Create/Approve/Reject | K | Creation context kapsam kontrolü ChargeService.GetDetails'e devredilir |
| PaymentService.ReportTenantPaymentAsync | KT | İç belge yüklemesi S3 |
| OnlinePaymentService.InitiateAsync | KT | E1 |
| OnlinePaymentService.CompleteAsync | S | E1: yalnız TenantId; kapsam okunmaz |
| BankTransactionService.ImportAsync, GetImportStoreOptionsAsync | G | S1 |
| BankTransactionService.GetAllAsync, GetPagedAsync, GetByIdAsync | G + K | S1: eşleşmemiş global; eşleşmiş yalnız ödeme kapsamdaysa (listede, sayfalamada, toplamda, detayda; D7) |
| BankTransactionService Match/Unmatch/GetPaymentCandidates | K | Ödeme kapsamı |
| BankTransactionService.GetTransactionCandidatesAsync | K | Ödeme kapsamı serviste (bugün yalnız controller) |
| ReportService.GetMonthlyCollectionReportAsync | K | Rapor repo imzalarına non-nullable scope; mağaza/borç tipi filtre seçenekleri G |
| Ölü: PaymentService.GetPayableLineItemsAsync | — | D6 |

## 5. Kiracı, kullanıcı, davet, ana ekran (paket F6)

| Metot | Sınıf | Kontrol / değişiklik |
|---|---|---|
| TenantService GetAll/Paged/GetDetails/Update/Delete | K | `DeleteAsync` parametresi kalkar |
| TenantService.CreateAsync, GenerateTenantNoAsync (dış giriş) | K (yalnız global erişim) | Codex 7 R01: servis içinde `reader.GlobalAccess` değilse Forbidden; TenantController:92,107 kontrolü ve `CanCreate` servisten. Create/retry içindeki numara çekirdeği I |
| TenantService.GetProfileAsync | KT | Kendi kiracısı |
| TenantService.IsInactiveAsync | B | Login |
| TenantPanelService.GetDashboardAsync | KT | |
| TenantUserService.GetTenantUsersPage, ToggleUserActive, CancelInvitation, ResendInvitation | K (iç: E2) / KT (portal) | Davetin kiracıya aitliği doğrulanır Hedef kullanıcı/davet D1 `IsWithin` (Onur 2026-11-30; Toggle/Cancel/Resend/GetForEdit/Edit) |
| TenantUserService.GetInviteData, SendInvitation, GetTenantUserForEdit, EditTenantUser | K / KT | S2 (boş seçim / tüm alanlar yalnız yetkiliye; kapsam dışı eski atamalar korunur), E2, D4. AdminTenantUserController sabit global kapsam kalkar |
| TenantUserService.TrySendInitialRepresentativeInvitationAsync | I | Yalnız global yetkilendirilmiş kiracı oluşturma akışının iç adımı (bağımsız dış giriş kalırsa global şartlı K); E2; her hatayı yutan `catch` daraltılır |
| TenantUserService.EnsureTenantManagerExistsAsync | I | |
| AdminUserService GetIndex/Page | G | |
| AdminUserService GetFormOptions, GetEditData, Update, ToggleActive, SendInvitation, Cancel/ResendInvitation | K | S2; hedef kullanıcının kapsamı yöneticinin kapsamında olmalı |
| InvitationService.SendAsync, CancelAsync, ResendAsync | I | Kontrol çağıranda |
| InvitationService.ValidateAsync, AcceptAsync | B | Accept'teki cache temizliği commit sonrası |
| InvitationService.GetPendingAsync | G | |
| Ölü: TenantUserService.GetTenantUsersListAsync, InvitationService.MarkExpiredAsync | — | D6 |
| HomeController | — | Kapsamlı toplamalar `IHomeDashboardService`'e; controller cache/reader okumaz. Banka eşleşmemiş sayısı G; `UpdateDelaysAsync` S |
| AccountController Login/Invite/ForgotPassword/ResetPassword | B | |

## 6. Altyapı (paket F1)

- `IPermissionScopeReader` (GlobalAccess, SpaceScope, IsSpaceInScope; doldurulmadıysa `InvalidOperationException`) iş servislerine; `IPermissionScopeInitializer.InitializeUser(UserScopeDto)` yalnız `YetkiKapsamiActionFilter`. Tek concrete scoped kayıt, iki arayüz aynı örneğe yönlenir (iki ayrı `AddScoped` değil); ikinci başlatma hata. **Sistem başlatıcı yok:** S/I/B sınıfı kod reader'a hiç bağlanmaz (arka plan ve seed reader okumaz).
- **Hata sayfası (Codex 8 N01):** `Program.cs:34` `UseExceptionHandler("/Home/Error")` aynı request ve aynı scoped servislerle MVC'yi yeniden çalıştırır. Filter başlatmayı request başına bir kez yapar: initializer zaten aynı `userId` ile başlatıldıysa filter tekrar çağırmaz, farklı kullanıcıyla başlatılmışsa hata. `InitializeUser`'ın ikinci doğrudan çağrıda hata vermesi korunur. `HomeController.Error` kapsam tüketmez ve `[SkipPermissionScope]` benzeri işaretle filter'ın başlatmasından muaftır; böylece ilk yükleme (cache) başarısız olduysa hata sayfası aynı yüklemeyi tekrarlamaz. Reader bu yolda doldurulmamış kalır; global fallback yok.
- Filter oturum açmış her MVC isteğinde doldurur; `userId` yoksa doldurmaz (okuyan hata alır). `PermissionCatalog.ScopeAware`/`IsScopeAware` silinir. Uygulamada minimal API, hub, Razor Pages yok (doğrulandı); yeni böyle bir giriş eklenirse aynı başlatma gerekir.
- `PermissionScopeCacheService`: `UserPermissionCacheService`'teki sürüm (`VersionKey`) + kilit deseni; miss sonunda sürüm değiştiyse `Set` yapılmaz; `Invalidate/InvalidateMany` sürümü yeniler, `InvalidateAll` global generation.
- **Codex 7 R02:** singleton `IPermissionScopeCache` yalnız `GetAsync` ve sürüm korumalı ham `Invalidate/InvalidateMany/InvalidateAll` taşır. Yeni **scoped** `IPermissionScopeCacheInvalidator` (`UserPermissionCacheInvalidator` gibi; istek `DbContext` + `PermissionCacheTransactionState`) `InvalidateAfterCommit/InvalidateManyAfterCommit`'i yönetir: transaction yoksa hemen, varsa kuyruğa. `PermissionCacheTransactionInterceptor` commit'te aynı scoped state'ten iki cache'i de temizler, rollback'te atar. Kuyruk transaction Id bazında; kullanıcı izni ve kapsam kuyrukları birbirini silmez; sync/async commit/rollback birlikte; iç içe transaction dış kuyruğu silmez. Singleton scoped bağımlılık almaz, transaction aramak için yeni DI scope açmaz.
- Anlık `Invalidate` çağrıları scoped invalidator'ın AfterCommit'ine: `TenantUserService:109,383`, `AdminUserService:252`, `InvitationService:180`, `SpaceService:337`.

## Onur kararları D1–D7 (2026-11-27: önerilerin tamamı onaylandı)

- **D1** İç kullanıcı yönetimi: dar kapsamlı yönetici yalnız kapsamı kendi kapsamının içinde kalan iç kullanıcıları düzenleyebilir/pasifleştirebilir/davet edebilir; global ya da daha geniş kullanıcıya dokunamaz; atama listesi kendi kapsamıyla sınırlı. Karar: evet.
- **D2** "Kapsamdaki kiracı": kiracının en az bir sözleşmesi (açık ya da kapanmış) kullanıcının kapsamındaki bir alandaysa — bugünkü `TenantRepository` kapsam kuralı. Karar: bugünkü kural korunur (F6'da doğrulanır).
- **D3** Sözleşmesiz kiracının şirket belgeleri ve kullanıcıları dar kapsamlı iç kullanıcıya görünmez (yalnız global). Karar: evet (E2 ve kiracı oluşturma kuralıyla tutarlı).
- **D4** Kiracı portalında "tüm alanlara erişim" = kiracının tüm alanları; dar kapsamlı kiracı yöneticisi bunu veremez. Karar: evet.
- **D5** Sözleşme taslağındaki üst alan tarife kartı, yetkili alanın kapsam dışındaki atasının adını ve tarifesini gösterir (fiyatın kaynağı). Karar: kabul.
- **D6** Çağıranı olmayan metotlar silinir: `ReservationService.CreateAsync`, `RateHierarchyService.GetReservationParentAsync`, `ManualChargeService.GetAllAsync`, `LeaseService.GetTenantPortalLeasesAsync`, `PaymentService.GetPayableLineItemsAsync`, `TenantUserService.GetTenantUsersListAsync`, `InvitationService.MarkExpiredAsync`. Karar: evet (testlerde kullanılıyorsa test P7c/P7d'de silinir/çevrilir).
- **D7** Kapsam dışı ödemeye eşleşmiş banka hareketi listede ve toplamlarda hiç görünmez (maskeleme yok). Karar: evet.
