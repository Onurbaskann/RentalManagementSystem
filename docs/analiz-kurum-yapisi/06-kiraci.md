# 06 — Kiracı alanı ve kiracı paneli

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; kanıtlar dosya:satır. Sentez: [00-sentez.md](00-sentez.md).
> Kısaltmalar: `App` = src/KiraTakip.Application, `Web` = src/KiraTakip.Web, `Dom` = src/KiraTakip.Domain, `Inf` = src/KiraTakip.Infrastructure.

**Sonuç:** Kimlik, iletişim, kullanıcı, rol, davet ve kapsam çekirdeği ortak. Ayrışma sınıflandırmada (kategori, sektör) ve zorunlu alanlarda. DESİS aktarımı bugün yer tutucularla geçiyor.

## 1. Harita
- Entity: `Dom/Models/Entities/Tenant.cs:7-52`. Alanlar: Kategori (zorunlu), Sektör (nullable), tür Tüzel/Gerçek, KiracıNo, TCKN/VKN (tek `TaxNo` alanı), vergi dairesi, sicil, MERSİS, iletişim. Yetkili/temsilci entity'si yok; yetkili = kiracıya bağlı kullanıcı + rol.
- Kurallar: `Dom/Tenants/TenantInputRules.cs`, `TenantNumberPolicy.cs`, `App/Services/Tenants/{TenantService,TenantInputGuards,TenantUserService,TenantPanelService,SectorService,TenantCategoryService}.cs`.
- Web: Tenant, TenantUser, TenantRole, TenantProfile, TenantPanel, AdminTenantUser, AdminSector, AdminTenantCategory controller'ları.
- Kategori ve Sektör tek `Category` tablosunda `CategoryType` ile ayrılıyor (`SectorService.cs:19`, `TenantCategoryService.cs:19`).

## 2. Kural envanteri

| Kural | Nerede | Sınıf | Gerekçe |
|---|---|---|---|
| TCKN algoritması / VKN 10 hane | TenantInputRules.cs:25-47 | ORTAK | Ulusal kural |
| Gerçek kişide vergi dairesi, sicil, MERSİS yok | TenantInputRules.cs:49-51; TenantService.cs:106-115,168-177 | ORTAK | Hukuki |
| TaxNo zorunlu ve tekil (silinmemişlerde) | TenantInputGuards.cs:44-53; TenantConfiguration.cs:27-30 | ORTAK (zorunluluk KATEGORİ ADAYI) | DESİS'te eksik kimlik var, sahte no üretiliyor |
| Ad, telefon, e-posta, adres zorunlu | TenantInputGuards.cs:34-92 | KATEGORİ ADAYI | DESİS'te telefon, e-posta, vergi dairesi için yer tutucu (DesisTenantPlanner.cs:~78-99) |
| KiracıNo `KRC-000000`, ilk boş numara | TenantNumberPolicy.cs:5-22 | AYAR (ön ek) | Kurum kendi numara biçimini isteyebilir |
| Kategori zorunlu ve aktif | TenantService.cs:258-265; Validator:18-19 | Alan ORTAK, değer listesi KURUM ADAYI | Aynı zamanda tarife ekseni |
| Sektör zorunlu ve aktif | TenantService.cs:267-274; Validator:21-22; _Form.cshtml:120 | KATEGORİ ADAYI | `sectorId` null da hata veriyor, oysa entity nullable |
| Kiracı oluşturma yalnız global yetkili | TenantService.cs:65,213-217 | ORTAK | Kapsam modeli |
| Kapsam: kiracı, sözleşme alanlarından görünür | TenantRepository.cs:207-219 | ORTAK | |
| Geçmişi olan kiracı silinemez | TenantService.cs:197-200; TenantRepository.cs:200-205 | ORTAK | |
| Zorunlu evrak, kişi türüne göre; yalnız oluşturmada kontrol | TenantService.cs:104,277-297; DocumentService.cs:233-237 | AYAR | Evrak türleri DB'de; kurum farkı veriyle çözülür |
| Kiracı No/TaxNo çakışmasında yeniden deneme | TenantService.cs:233-253 | ORTAK | |
| İlk yetkili daveti: global + özel izin, rol "Kiracı Yöneticisi" | TenantService.cs:74-79; TenantUserService.cs:243-276 | ORTAK | DESİS'te portal açılacak mı bilinmiyor |
| Davet: sistem rolü kısıtı, e-posta tekilliği, alan seçimi | TenantUserService.cs:170-240 | ORTAK | |
| Kiracı rolleri (izin listesi) | TenantRoleController.cs; PermissionCatalog.cs:384-396 | ORTAK katalog, hazır roller AYAR | |
| Vade aciliyeti: gecikmiş / ≤7 gün | TenantPanelSchedulePolicy.cs:19-27 | AYAR | |
| Panel grafiği son 6 ay | TenantPanelService.cs:91 | ORTAK | |
| Pasif kiracı girişi engellenir | AccountController.cs:64; TenantRepository.cs:165-173 | ORTAK | |

## 3. Teknopark kavramları
- **Kategori** (seed: Girişimci, Kuluçka, Ticari): `Inf/Persistence/Seeding/SeedDataService.cs:465-479`, `TenantCategorySeedCodes.cs:5-7`. Yalnız etiket değil, **fiyat ekseni**: tarife matrisi Kategori × Borç Tipi × Yıl (`App/Services/Pricing/RateScheduleService.cs:48,85,175`; `BatchRateResolver.cs:66-87`; `LeaseRateFreezeService.cs:82-98`). Kamuda karşılığı yok: DESİS tek sahte kategori "Kiracı" kullanıyor (`tools/KiraTakip.ExcelAktarim/Desis/DesisPlanModels.cs:38-39`).
- **Sektör:** kamuda karşılığı yok; "eksik" sektörü yaratılıyor (DesisPlanModels.cs:40; DesisImporter.cs:336-337). Tenant alanı dışında iş kuralında kullanım bulunmadı (yalnız form, detay, profil, admin, seed).
- **Kuluçka masaları:** yalnız seed verisi (SpaceSeedData.cs:167-170).
- **Ön tahsis:** kiracı entity'sinde yok; ayrı izin modülü (PermissionCatalog.cs:34-39).

## 4. Koda gömülü izler
- Marka "UniMulkTakip": `Web/Views/Shared/_KiraciSidebar.cshtml:58`, `_Sidebar.cshtml:54`, `_Layout.cshtml:6`.
- "Teknopark yönetimi" metinleri: `Help/Sections/_KiraciRezervasyonProfil.cshtml:41`, `_KiraciSozlesmeBorc.cshtml:60`, `_YonetimKiraci.cshtml:15`, `_TarifeHiyerarsisi.cshtml:23`, `_YonetimParametre.cshtml:22`.
- Teknopark kategori/sektör seed'i: `Web/Hosting/SeedingExtensions.cs:75-76`.
- Rol etiketi izinden türetilip iki yerde sabit: `TenantPanelController.cs:36-40`, `_KiraciSidebar.cshtml:43-46`.
- Kodda kurum/kurum tipi parametresi yok (grep: Institution, KurumTipi, Organization, Branding).

## 5. Base servis + hook önerisi
`TenantServiceBase : ITenantService`; akış (`CreateCoreAsync`/`UpdateCoreAsync`) base'te kalır:
- `protected virtual Task EnsureClassificationAsync(categoryId, sectorId)`: kamu override eder. Bugün private (TenantService.cs:258).
- `protected virtual void EnsureFields(input)`: zorunlu alan politikası. `TenantInputGuards` static (satır 8); hook ya da `TenantFieldPolicy` nesnesi. Politika nesnesi daha iyi: aynı kural `TenantFormViewModelValidator.cs`'de tekrar ediyor ve form JS'ine gidiyor (_Form.cshtml:33-47).
- `protected virtual Task<string> GenerateTenantNoAsync()` (219-231).
- `protected virtual Task EnsureRequiredDocumentsAsync(...)` (277): muhtemelen override gerekmez.
- `protected virtual Task OnCreatingAsync(tenant, input)` / `OnCreatedAsync`: kuruma özel alan ve yan etki.

`TenantUserService` (607 satır), rol, profil ortak kalsın; hook için kanıt yok. `TenantPanelService` tek servis; kart/blok seti için küçük bir `ITenantPanelProfile` yeterli olabilir. `SectorService`: kamuda menü ve izin kapatılır, türetme gerekmez.

`SaveTenantInput` (~15 pozisyonel parametre, TenantController.cs:213-229) kuruma özel alan eklemeye elverişsiz; DESİS aracı da pozisyonel kuruyor (DesisImporter.cs:~566-569).

## 6. Ön yüz değişim noktaları
- Kiracı formu `Web/Views/Tenant/_Form.cshtml`: tür düğmeleri :90-91; Kategori :110-117; Sektör :119-126; vergi/sicil/MERSİS :149-166 (`rules[type]` ile zaten veri güdümlü, :33-47); davet :202-227. Kurum alan politikası bu `config` JSON'una eklenebilir. `grid-cols-3` sektör gizlenince boşluk bırakır.
- Validator ve ViewModel: `Web/Validators/TenantFormViewModelValidator.cs`, `Models/ViewModels/TenantViewModels.cs`; seçenek doldurma TenantController.cs:191-199.
- Liste/detay/profil: Tenant/Index.cshtml:37,61-63; Details.cshtml:24-25,105-128; TenantProfile/Index.cshtml:60-65.
- Yönetim menüsü: `_Sidebar.cshtml` (Sektör, Kategori parametreleri); izinler PermissionCatalog.cs:160-174,372-373.
- Kiracı menüsü `_KiraciSidebar.cshtml:68-130`: öğeler izin bazlı (:75,:84,:93,:110); Panel ve Profil koşulsuz.
- Panel ana sayfa `TenantPanel/Index.cshtml`: bloklar `canView*` ile (:6-9, :63-263). Kurumda rezervasyon yoksa modül iznini kapatmak yeterli olabilir; rol seed'i kuruma göre değişmeli. Profil başlığı tenant türünden (:274).

## 7. Riskler ve açık sorular
Riskler:
- Kategori fiyat ekseni; kamuda kaldırmak tarife, dondurma ve TÜFE zincirini kırar. Güvenli yol: tek gizli varsayılan kategori.
- Sektör zorunluluğu dört yerde (servis, validator, form, DESİS aracı); biri unutulursa tutarsızlık.
- Yer tutucu TaxNo (`0000…`, TenantPlanner.cs:33-40) ve `eksik-…@` e-postaları gerçek veri gibi görünür. 11 haneli olmadığı için kimliği eksik gerçek kişi "Tüzel" kaydediliyor (DesisTenantPlanner.cs:~60).
- Yer tutucu e-postalı kiracılara davet veya hatırlatma gönderimi riski (hatırlatma tarafı incelenmedi).
- `UpdateCoreAsync` kişi türünü serbestçe değiştirtiyor (TenantService.cs:169); evrak uyumu yeniden kontrol edilmiyor.
- Güncellemede TaxNo tekilliği aktif; silinmiş kayıtlar filtre dışında.

Açık sorular (Onur):
1. Ege Üniversitesi'nde kiracı kategorisine göre farklı fiyat var mı, yoksa fiyat yalnız ihale/sözleşme bedeli mi?
2. Sektör kamuda tamamen gizlensin mi, isteğe bağlı mı kalsın?
3. Kamuda telefon, e-posta, adres, TCKN/VKN eksik kayda izin verilecek mi?
4. DESİS kiracıları portal kullanacak mı (davet, rezervasyon, online ödeme)?
5. Bir veritabanı/uygulama = tek kurum mu? Açılışta bir kez seçim bunu varsayıyor; aksi halde kiracıda kurum ayrımı gerekir, bugün yok.
6. Kamuda ortak girişim, birden çok kiracılı sözleşme, kefil veya yasal temsilci kaydı gerekiyor mu?
