# F1 ikinci araştırma: damga ve DB koruması (rapor)

> Okuma ajanı (Sonnet), 2026-12-24. Kod değiştirilmedi, appsettings açılmadı, hiçbir şey çalıştırılmadı. Değerlendirme `F1-plan.md`'de.
> Kısaltmalar: `INF`=src/KiraTakip.Infrastructure, `WEB`=src/KiraTakip.Web, `TOOL`=tools/KiraTakip.ExcelAktarim, `T`=tests/KiraTakip.Tests.

## (a) Guard değişikliği

**Bugünkü hali** (`INF/Persistence/BranchDatabaseGuard.cs`)
- Sabitler :11-13: `DBTeknoPark_Test`, `DBTeknoPark`, `DBMulkYonetim_Test`.
- `EnsureDevelopmentDatabase` :15-16: iki test DB'si.
- `EnsureApplicationDatabase(cs, isDev)` :18-19: Development dışında üçü de kabul.
- `EnsureClearableDatabase` :21-22: yalnız `DBTeknoPark_Test`.
- Ortak denetim `EnsureOneOf` :24-43, OrdinalIgnoreCase.

**Çağrılar**
- `ApplicationDbContextFactory.cs:45`
- `TOOL/DbContextProvider.cs` `LoadConfiguration` (:61)
- `TOOL/Program.cs:107` (Clearable)
- `WEB/Hosting/SeedingExtensions.cs:22-23` (Application)

**En az değişiklik:** imzalar ve çağrılar aynı kalır. `EnsureOneOf` bir koşul (`Func<string,bool>`) ve açıklama metni alır.
- Development: `name.EndsWith("_Test", OrdinalIgnoreCase)`.
- Deploy: `_Test` veya `DBMulkYonetim` veya `DBTeknoPark` (geçiş).
- Clearable **değişmez**. `_Test` kuralı buraya uygulanırsa DESİS verisi silinebilir.

**Diğer ad kilitleri** (F1'de aynen kalabilir)
- `T/Infrastructure/DatabaseFixture.cs:28-32`; mesaj :55.
- `T/Integration/Pipeline/ProductionErrorPipelineTests.cs:166-167`.
- `WEB/Hosting/SeedingExtensions.cs:42-61`: Development'ta `runSeed || isDbEmpty` ise `DBTeknoPark_Test` dışında hata verir (:52-54).

**CLAUDE.md:** kural bloğu :6-17, test notu :83.

## (b) Damga tablosu

Emsal `SystemSetting : BaseEntity` (`Domain/Models/Entities/SystemSetting.cs:5-13`). Tek satırlık tablo emsali yok.

Damga `BaseEntity`'den **türememeli**. `BaseEntity` soft-delete, audit ve `Aktif` alanları getirir; `ISoftDeletable` olan her tipe otomatik filtre uygulanır (`ApplicationDbContext.cs:168-173`).

```csharp
[Table("KurumDamgasi")]
public class InstitutionStamp
{
    public int Id { get; set; }
    [Column("KurumKodu")] public string InstitutionCode { get; set; } = string.Empty;
}
// Configurations/Common/InstitutionStampConfiguration
e.Property(x => x.Id).ValueGeneratedNever();
e.Property(x => x.InstitutionCode).HasMaxLength(50).IsRequired();
e.ToTable(t => t.HasCheckConstraint("CK_KurumDamgasi_TekSatir", "[Id] = 1"));
```

- DbSet `ApplicationDbContext.cs:153` civarına eklenir; configuration otomatik taranır (:164).
- Migration: `AddInstitutionStamp` (CLAUDE.md komutları).
- `DatabaseFixture` migration uygulamaz; bekleyen migration'da (:51-59) ve model farkında (:66-73) hata verir. Test DB'leri elle güncellenir.

## (c) Kontrolün yeri ve imzası

Yeni `INF/Persistence/InstitutionStampGuard.cs`. `BranchDatabaseGuard`'a eklenmez, çünkü o geçici bir sınıf.

```csharp
public static class InstitutionStampGuard
{
    public static Task EnsureAsync(ApplicationDbContext db, string? configuredCode, CancellationToken ct = default);
}
```
Config boşsa, damga yoksa ya da uyuşmuyorsa `InvalidOperationException` verir. Hiçbir şey yazmaz.

**Web:** `SeedingExtensions.cs` içinde scope açıldıktan sonra, :27-28 `IdentitySeedService`'ten önce çalışır.
- Production'da da çalışmalı. Production'da `SeedAsync` guard'ı ve `IdentitySeed`'i (yazar) çalıştırır.
- `Program.cs:49` `app.Run`'dan önce geldiği için hata açılışı durdurur.

**Araç**
- `desis`: `ImportServices.Build` sonrası, `DesisImporter.RunAsync`'ten önce. İlk yazma `DesisImporter.cs:164`.
- `apply`/`validate`: `Program.cs:117-118`, `Build` ile `ServiceImporter.RunAsync` arası.
- `dry-run`: yazmıyor; kontrol konmaması önerildi.

**EF design-time:** kontrol olmaz. Aksi halde tablo yokken migration engellenir.

## (d) Test etkisi
- `CreateContext()` açılış yolundan geçmez; entegrasyon testleri etkilenmez. Yalnız migration uygulanmalı.
- `ProductionErrorPipelineTests` gerçek `Program`'ı Production ortamında gerçek DB ile başlatır (:129-130). Bu nedenle:
  - `DBTeknoPark_Test` damgası `EgeTeknopark` olmalı.
  - Testin yanına `UseSetting("Institution:Code", "EgeTeknopark")` eklenmeli.
- Yeni testler:
  - Ad kuralı (DB'siz).
  - Damga yok ya da uyuşmuyor (transaction + rollback).

## (e) SQL'ler
```sql
-- DBTeknoPark_Test
INSERT INTO dbo.KurumDamgasi (Id, KurumKodu) VALUES (1, N'EgeTeknopark');
-- DBMulkYonetim_Test
INSERT INTO dbo.KurumDamgasi (Id, KurumKodu) VALUES (1, N'EgeUniversitesi');
```
Canlı `DBTeknoPark` (Onur): `dotnet ef migrations script --idempotent ... -o <repo dışı>\canli.sql`, sonra:
```sql
IF NOT EXISTS (SELECT 1 FROM dbo.KurumDamgasi)
    INSERT INTO dbo.KurumDamgasi (Id, KurumKodu) VALUES (1, N'EgeTeknopark');
```
Sıra: yedek → script → insert → deploy config'ine `Institution:Code` → deploy. Script canlıda bekleyen tüm dal migration'larını uygular.

## (f) Riskler
1. Damga `HasData` ile yazılmamalı.
2. `ClearDomainDataAsync` (`SeedDataService.cs:2865-2953`) tabloları tek tek siliyor; damga listeye eklenmedikçe kalır. `TOOL/DomainCleaner.cs` tamamen okunmadı.
3. `_Test` kuralı korumayı gevşetir: başka `_Test` DB'leri de kabul edilir. Damga web'i durdurur ama EF `database update`'i durdurmaz.
4. Damga yazılmadan kod açılırsa web, araç ve pipeline testleri durur. Migration ve insert birlikte yapılmalı.
5. `DBTeknoPark_Test` canlıdan yeniden kopyalanırsa damga canlıdan gelir.

## (g) Açık sorular
1. `DBTeknoPark` ve `DBTeknoPark_Test` hangi dalın? CLAUDE.md bunları bu dalın test ve canlı DB'si sayıyor.
2. Boş bir kurum `_Test` DB'sinde web `SeedingExtensions.cs:54`'te durur. F1'de kabul mü?
3. Deploy ortamı `_Test` DB'lerini kabul etmeye devam etsin mi?
4. `dry-run` damga kontrolü yapsın mı?
5. Kod karşılaştırması büyük/küçük harfe duyarlı mı olsun?
