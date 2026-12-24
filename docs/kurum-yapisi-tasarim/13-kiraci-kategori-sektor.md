# R3 — Kiracı kategorisi ve sektör (araştırma raporu)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi. Rapor olduğu gibi kaydedildi; değerlendirme `01-degerlendirme.md`'de.
> `App`=src/KiraTakip.Application, `Web`=src/KiraTakip.Web, `Inf`=src/KiraTakip.Infrastructure, `Dom`=src/KiraTakip.Domain, `Desis`=tools/KiraTakip.ExcelAktarim/Desis.

**Zorunluluk durumu**
- Kategori: `Tenant.TenantCategoryId` int (Dom/Models/Entities/Tenant.cs:9-10), FK `IsRequired` (Inf/Persistence/Configurations/Properties/TenantConfiguration.cs:31-34). `20261126113618_MakeTenantCategoryRequired.cs:21-22` NOT NULL, default 0.
- Sektör: DB'de nullable (Tenant.cs:12-13; config:35-37). Uygulamada zorunlu (App/Services/Tenants/TenantService.cs:267-274).
- İkisi de `Kategoriler` tablosunda `CategoryType` ile ayrılıyor (Dom/Models/Entities/Category.cs:22-26).

## (a) Dokunma noktaları

| Katman | Yer | Kamu'da gereken |
|---|---|---|
| Sunucu | TenantService.cs:103,119-120,166,171-172,258-275 | Girdi yok sayılır: kategori = varsayılan, sektör = null |
| Sunucu | Web/Validators/TenantFormViewModelValidator.cs:18-22 | İki kural koşullu olur |
| Sunucu | Web/Controllers/TenantController.cs:191-199, **224-225** (`TenantCategoryId!.Value`) | Alan gizlenince 224 patlar |
| Sunucu | App/Services/Spaces/SpaceRateService.cs:60,84-90; Web/Controllers/SpaceController.cs:86,141,272 | Id varsayılana zorlanır, liste tek kategoriye süzülür |
| Sunucu | App/Services/Pricing/RateScheduleService.cs:48,84-96,175; AdminRateController.cs:55,123-145 | Matris yalnız varsayılan kategoriyle kurulur ve kaydedilir |
| Sunucu | AdminTenantCategory ve AdminSector controller'ları | Kapatılır (URL ile de erişilememeli) |
| Ön yüz | Web/Views/Tenant/_Form.cshtml:14,30-31,110-127 | İki select gizlenir; `grid-cols-3` boşluk bırakır |
| Ön yüz | Tenant/Index.cshtml:37,61-63; Details.cshtml:24-25,116-127 | Gizlenir |
| Ön yüz (portal) | TenantProfile/Index.cshtml:26-35; TenantLease/Details.cshtml:100-102 | Gizlenir |
| Ön yüz | Lease/_LeaseForm.cshtml:12; Lease/Index.cshtml:113-115; Lease/Details.cshtml:165-167; ManualCharge/Index.cshtml:138-140 | Kategori etiketi gizlenir |
| Ön yüz (tarife) | Space/Tree.cshtml:79,835-866,890-958,998-1006,1122-1134; AdminRate/Detail.cshtml:18,39,55; Shared/_ParentRateCard.cshtml:6,21 | Kategori sütunu ve select gizlenir, hidden değer kalır |
| Menü/yardım | Shared/_Sidebar.cshtml:35-36,191-203; Help/Sections/_YonetimParametre.cshtml:22-23; _TarifeHiyerarsisi.cshtml:23; _YonetimTasinmaz.cshtml:67 | Gizlenir veya metin değişir |
| İzin | App/Authorization/PermissionCatalog.cs:160-174,372-373,429-430 | Katalog kalabilir |
| Araç (DESİS) | Desis/DesisPlanModels.cs:38-40,134-137; DesisCatalogPlanner.cs:14-17; DesisImporter.cs:332-345,553,568 | Sektör oluşturma kalkar |
| Araç (Özel Excel) | ServiceImporter.cs:87-94,139-192 | Değişmez |
| Seed | Web/Hosting/SeedingExtensions.cs:75-76; Inf/Persistence/Seeding/SeedDataService.cs:465-567; SpaceSeedData.cs:260-276 | Aşağıda |
| Test | Architecture/Tenants/TenantArchitectureTests.cs; Unit/Tenants/TenantInputRulesTests.cs:115-182; Integration/Tenants/TenantInputRulesServiceTests.cs; Unit/ExcelAktarim (Desis) | Özel korunur; Kamu için yok sayma, varsayılan kategori ve tarife eşleşmesi testleri |

**Kategorinin fiyat zinciri (değişmez):** dondurma LeaseRateFreezeService.cs:82,94,608; çözüm SpaceRateResolver.cs:23-58, RateResolverService.cs:33-53, BatchRateResolver.cs:48-99, RateHierarchyService.cs:36-55, LeaseController.cs:130; TÜFE LeaseTufeIncreaseService.cs:147; kaynak LeaseRepository.cs:446,466, LeaseRateRepository.cs:69-91.

Rapor ve istatistik servislerinde kategori/sektör kullanımı yok. Belge türü kapsamı kategoriye değil `TenantType`'a bağlı. DESİS aracında tarife oluşturma yok.

## (b) Varsayılan kategori
**Mevcut mekanizma yok.** Seed yalnız Girişimci, Kuluçka ve Ticari üretiyor (SeedDataService.cs:476-478), yalnız Development'ta (SeedingExtensions.cs:42). "Kiracı" kategorisini yalnız DESİS aracı oluşturuyor (DesisImporter.cs:332-334,348-370).

**En sade çözüm:** sabit kod `KIRACI` (DESİS ile aynı); açılışta yalnız Kamu profilinde idempotent "yoksa ekle" (yer: `SystemSettingDefaults.EnsureMissingAsync` çağrısının yanı, SeedingExtensions.cs:37); okuma tek `GetDefaultIdAsync()` ile, bulunamazsa açık hata. Sistem ayarı, yeni kolon veya `IsDefault` gerekmez.

## (c) Minimum arayüz

```csharp
public interface ITenantFieldPolicy
{
    bool UsesTenantCategory { get; }   // Özel: true, Kamu: false
    bool UsesSector { get; }           // Özel: true, Kamu: false
}
```
- **Değer farkı**, algoritma farkı değil → profil değeri olmalı; Ozel/Kamu base'i değeri verir, kurum yaprağı miras alır.
- "Kapalıysa varsayılanı koy / null yap" akışı serviste tek yerde, ortak kalır.
- Varsayılan kategori kodu arayüze girmez, `const` olur. Görünümler `@inject` ile okur.

**Reddedilenler:** `TenantServiceBase`/`KamuTenantService`; ayrı `ICategoryResolver`/strateji; DB'den yönetilen alan ayarı; Kamu için ayrı view kopyaları; repository/DTO'da kategori adını null döndürmek; kategoriyi nullable yapmak veya tarife anahtarından çıkarmak.

## (d) Riskler
1. **Tarife eşleşmesi:** çözüm kiracının *güncel* kategorisiyle (LeaseRepository.cs:466). Kiracı ile tarife farklı kategoriye düşerse fiyat bulunamaz.
2. **Kamu + Development seed kırılır:** `katMap[Commercial]` (SeedDataService.cs:558-567) kategori seed'i atlanınca KeyNotFound; atlanmazsa Kamu'ya teknopark kategorileri ve demo tarife girer.
3. **Kategori adı değişirse kod da değişir** (TenantCategoryService `UpdateAsync`) ve pasifleştirme mümkün; ikisi de varsayılanı bozar → ekran Kamu'da kapalı olmalı.
4. **Mevcut açık:** SpaceRateService.cs:60 tür ve aktiflik kontrolü yapmıyor; sektör id'si kategori diye kabul edilebilir.
5. **Sıra bağımlılığı:** varsayılan kategori yoksa yeni yıl tarifesi hata verir (RateScheduleService.cs:175-184); kiracı kaydı da yapılamaz.
6. **Güncellemede** gönderilen kategori/sektör sessizce yok sayılmalı; testle kilitlenmeli.
7. **Sıfır tarife:** yeni yıl matrisi 0 değerli satır açıyor (RateScheduleService.cs:189-198). Kirada `<= 0` reddi LeaseRateFreezeService.cs:535; diğer yollar incelenmedi.

## (e) Açık sorular
1. Genel tarife ve alan tarifesi ekranları Kamu'da kategorisiz (tek satır) olarak kalacak mı, tümüyle gizlenecek mi? Öneri: kategorisiz kalsın.
2. Kamu veritabanı hep sıfırdan mı kurulacak? Başka kategorili mevcut veri varsa dönüşüm gerekir.
3. DESİS aracı kurum profilini nasıl seçecek?
4. Kamu için demo/dev seed isteniyor mu?
