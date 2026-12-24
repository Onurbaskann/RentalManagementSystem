# F1 planı: kurum iskeleti, DB damgası ve launch profilleri

> 2026-12-24. Kaynak: `31-f1-di-konfig.md`, `32-f1-damga-koruma.md`, `16-…`, `17-…`. Kararlar `01-degerlendirme.md` §5.
> **Davranış değişmez.** Bu fazda profil hiçbir servis tarafından okunmaz; kural arayüzü F2'de gelir.

## Adımlar
Her adım ayrı commit. Tek yazma ajanı (Sonnet) sırayla çalışır; her adımı Opus denetçi kontrol eder.

### F1.1 Kurum kimliği ve kayıt
- `src/KiraTakip.Application/Institutions/` (namespace `KiraTakip.Institutions`):
  - `InstitutionCodes`: `EgeTeknopark`, `EgeUniversitesi` sabitleri.
  - `InstitutionCategory`: `Private`, `Public`.
  - `InstitutionProfile`: `sealed record (string Code, InstitutionCategory Category)`.
  - `InstitutionModule.AddInstitutionModule(this IServiceCollection, IConfiguration)`:
    - `configuration["Institution:Code"]` okunur.
    - Açık `switch`, birebir karşılaştırma (ordinal).
    - Kod boş ya da bilinmiyorsa `InvalidOperationException` atılır. Mesaj anahtar adını, gelen değeri ve geçerli kodları içerir.
    - Profil singleton instance olarak kaydedilir.
- `KiraTakip.Application.csproj`'a `Microsoft.Extensions.Configuration.Abstractions` eklenir.
- Çağrı noktaları:
  - `Web/Program.cs`: `AddWebModule`'den sonra, `AddTransactionalProxies`'ten önce.
  - `tools/…/ImportServices.cs`: `:50` sonrası.
- Testlerin config'ine `Institution:Code = EgeTeknopark` eklenir:
  - `LifecycleHost`, `TransactionalProxyResolutionTests`: anahtar ve modül çağrısı.
  - `ImportServicesTests`, `ServiceInputMapperTests`, `DesisActorBootstrapTests`: yalnız anahtar.
  - `ProductionErrorPipelineTests`: `UseSetting`.
- Yeni `tests/…/Architecture/InstitutionArchitectureTests.cs`:
  1. Her kod doğru profili kurar (ValidateOnBuild + ValidateScopes; tek singleton kayıt).
  2. Boş, boşluklu ya da bilinmeyen kodda açılış hata verir.
  3. Kurum adları (`EgeTeknopark|EgeUniversitesi`) `src` ve `tools` altında yalnız `Institutions` klasöründe geçer.
- **Onur'un işi:** Web appsettings ve appsettings.Development'a `"Institution": { "Code": "EgeTeknopark" }` ekler. Test projesinin appsettings'i gerekmez. Bu eklenmeden uygulama açılmaz.

### F1.2 DB damgası
- Entity `InstitutionStamp`:
  - Tablo `KurumDamgasi`; kolonlar `Id` (her zaman 1) ve `KurumKodu` (50, zorunlu).
  - `BaseEntity`'den **türemez**. Soft-delete filtresi damgayı gizleyebilirdi.
  - Tek satır CHECK kısıtıyla zorlanır (`[Id] = 1`).
  - HasData ile **yazılmaz**.
- Configuration, DbSet ve migration `AddInstitutionStamp`.
- `src/KiraTakip.Infrastructure/Persistence/InstitutionStampGuard.EnsureAsync(db, configuredCode)`:
  - Damga yoksa ya da config ile uyuşmuyorsa `InvalidOperationException` atar.
  - DB'ye hiçbir şey yazmaz.
- Çağrı noktaları:
  - Web `SeedingExtensions.SeedAsync`: `IdentitySeedService`'ten önce, her ortamda.
  - Araç: `desis` ve `apply`/`validate` yollarında, DI kurulduktan sonra ve ilk yazmadan önce.
- Kontrol konmayan yerler:
  - `dry-run`: DB'ye yazmıyor.
  - EF design-time: tablo yokken migration'ı engeller.
- Test DB'leri (Claude yapar):
  - `DBTeknoPark_Test`: `database update` ve `INSERT … (1, N'EgeTeknopark')`.
  - `DBMulkYonetim_Test`: env bağlantısıyla `database update` ve `INSERT … (1, N'EgeUniversitesi')`.
- Testler (transaction içinde, sonunda rollback):
  - Damga yok.
  - Damga farklı kodda.
  - Damga eşleşiyor.
  - Config boş.
- Canlı `DBTeknoPark`: deploy zamanında Onur'a idempotent migration script'i ve `IF NOT EXISTS … INSERT` verilir. F1'de canlıya dokunulmaz.

### F1.3 DB adı koruması (en küçük değişiklik)
- `BranchDatabaseGuard`'ın deploy listesine `DBMulkYonetim` eklenir.
- Development listesi aynı kalır: `DBTeknoPark_Test`, `DBMulkYonetim_Test`.
- "Silinebilir DB" listesi aynı kalır.
- **Neden "`_Test` ile biten her ad" kuralı değil:** o kural ana klasörün `KiraTakipDb_Test`'ini de kabul ederdi. Kesin ad listesi daha güvenli. Hedef ad zaten her kurumda aynı olduğu için liste kısa kalır.
- `DatabaseFixture` ve `SeedingExtensions`'taki ad kilitleri F1'de değişmez. `DBTeknoPark_Test` silinince (main birleşmesinden sonra) ayrı bir işle taşınır.

### F1.4 Launch profilleri
- `launchSettings.json`'un yedeği scratchpad'e alınır.
- Bu worktree'de dosyanın `skip-worktree` işareti kaldırılır.
- `.gitignore`'a `**/Properties/launchSettings.json` eklenir ve dosya `git rm --cached` ile git takibinden çıkarılır.
- Profiller:
  - Mevcut `http`, `https` ve `IIS Express` kalır.
  - Yeni `EgeTeknoTest`: `Institution__Code=EgeTeknopark`.
  - Yeni `EgeKamuTest`: `Institution__Code=EgeUniversitesi`.
  - Yeni profillerde `ConnectionStrings__DefaultConnection=Server=<IP>;Database=DBMulkYonetim_Test;User Id=<KULLANICI>;Password=<SIFRE>;TrustServerCertificate=True` bulunur. Değerleri Onur girer.
- Repoya şifresiz `launchSettings.example.json` şablonu konur. Yeni klonda kopyalanıp doldurulur.
- **Dikkat:** main'e birleşince diğer çalışma kopyalarında takipten çıkarılan dosya silinir. Birleşmeden önce Onur yedek almalı.

### F1.5 Belgeler
- `CLAUDE.md` dal notu güncellenir: `Institution:Code`, damga ve `DBMulkYonetim` hedef adı.
- `PROGRESS.md`'ye aktif iş satırı eklenir.

## Kapsam dışı
- `IBillingRules` (F2).
- Özellik bayrakları (F4–F5).
- Seed ayrımı (F6).
- Araçların kurum kilidi (F6).
- `DBTeknoPark` adlarının kaldırılması.

## Kabul
- Build 0 hata.
- Hedefli testler: `InstitutionArchitecture`, `InstitutionStamp`, `DependencyInjectionArchitecture`, `TransactionalProxyResolution`, `ImportServices`, `ServiceInputMapper`, `DesisActorBootstrap`, `ProductionErrorPipeline`, `Architecture`.
- Web her iki test profiliyle açılır (Onur bağlantı değerlerini girdikten sonra).

## Sorular (Onur)
- **S-F1-1:** `DBTeknoPark` ve `DBTeknoPark_Test`'i "diğer dalın" diye anlattın. `CLAUDE.md`'ye göre ise bu dalın testleri `DBTeknoPark_Test`'te koşuyor ve canlısı `DBTeknoPark`. Ana klasör (main) `KiraTakipDb_Test` kullanıyor. Doğru anlıyorsam ikisi de bu dalın. F1.2'deki migration ve damga `DBTeknoPark_Test`'e yazılacak; onaylıyor musun?
