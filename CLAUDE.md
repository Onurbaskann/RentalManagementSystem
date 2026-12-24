# CLAUDE.md — KiraTakip AI Asistan Kuralları

> Bu dosya her session başında **otomatik** yüklenir. Token tasarrufu için
> kısa tutulmuştur. Detaylar `docs/` altındadır.

> **alan-hiyerarsisi dalı — veritabanı kuralı (Onur, 2026-11-26):** Bu klasörün (`KiraTakip-alan`, worktree) tek veritabanı `DBTeknoPark_Test`.
> Migration, `dotnet ef database update`, uygulama ve testler yalnız bu DB ile çalışır. Ana klasörün (`KiraTakip`, `main`) test DB'si
> Onur'un sunum/günlük kullanımı içindir; bu klasörden ona hiçbir şekilde bağlanılmaz, connection string elle değiştirilmez.
> Kilit: `DatabaseFixture.cs` ve `SeedingExtensions.cs` başka DB adında hata verir. Dal main'e birleşirken bu not ve kilit geri alınır.
> **Canlı (Onur, 2026-12-07):** Uzak sunucudaki `DBTeknoPark` bu dalın canlı DB'sidir. Geliştirmede ona dokunulmaz:
> `BranchDatabaseGuard` canlıyı yalnız deploy edilmiş uygulamanın (Development dışı ortam) açılışında kabul eder; migration (EF araçları),
> Excel aktarımı ve Development ortamındaki uygulama yalnız `DBTeknoPark_Test`'e bağlanır. Canlı migration'ı gerekirse
> `dotnet ef migrations script` ile SQL üretilir, Onur kendisi çalıştırır.
> **DESİS aktarım DB'si (Y1, 2026-12-16):** `DBMulkYonetim_Test` yalnız DESİS aracı, EF migration ve web için kabul edilir (Development'ta da, Onur 2026-12-18; demo seed bu DB'de çalışmaz);
> bağlantı yalnız `ConnectionStrings__DefaultConnection` ortam değişkeniyle verilir. Veri silen yol (`--clear-domain`) bu DB'de kapalıdır (`EnsureClearableDatabase`).
> `DBTeknoPark_Test` canlıyla aynı sunucuda, canlının kopyasıdır (gerçek alan/kiracı verisi içerir; seed temizliği bu veriyi siler).
> Aynı sunucudaki `KiraTakipDb` gerçek eski veridir: ona hiçbir şekilde bağlanılmaz.
> **Kurum (2026-12-24):** Kurum `Institution:Code` ile seçilir (`EgeTeknopark` = Özel, `EgeUniversitesi` = Kamu); boş ya da bilinmeyen kodda uygulama açılmaz.
> Her DB'de tek satırlık `KurumDamgasi` vardır; kodla uyuşmazsa Web ve Excel aracı açılmaz. Damga `DBTeknoPark_Test`'te `EgeTeknopark`, `DBMulkYonetim_Test`'te `EgeUniversitesi`.
> Hedef DB adı her kurumda `DBMulkYonetim` (testte `_Test`), kurumu sunucu ayırır. `launchSettings.json` git'te değil; şablon `launchSettings.example.json`.

## Proje Özeti

KiraTakip — taşınmaz/birim kira ve rezervasyon takip uygulaması.
**Stack:** .NET 9.0 MVC · EF Core (SQL Server) · ASP.NET Identity + Claims
permission · Tailwind CSS · Alpine.js · xUnit (test projesi .NET 10.0).
**Aktif faz:** Her session başında `docs/PROGRESS.md` dosyasını oku — `Aktif faz:` satırı güncel fazı belirler.

## Doküman Haritası (önce buraya bak, sonra dosya aç)

| Dosya | Boyut | Ne zaman okunur |
|---|---|---|
| `docs/PROGRESS.md` | küçük | Her oturumda oku; aktif çalışma ve fazı buradan belirle |
| `docs/PROGRESS-HISTORY.md` | arşiv | Yalnız tarihsel bir karar gerektiğinde ilgili bölümü kısmi oku; tamamını yükleme |
| `docs/MASTER-PLAN.md` | büyük | Sadece aktif faz satırı + ilgili bölüm (`offset`/`limit` ile) |
| `docs/phase-N-*.md` | büyük | **Sadece** aktif faza ait olanı yükle |
| `docs/refactor-*.md` | büyük | Sadece üzerinde çalışılan refactor için |
| `docs/permission-catalog.md` | orta | Sadece yetki/permission görevlerinde |
| `docs/auth-spec.md`, `bina-ofis-birim-spec.md`, `kiraci-sozlesme-finans-spec.md`, `project-spec-canonical.md` | çok büyük (570–1248 satır) | Sadece o domain'de değişiklik varsa **kısmi** oku |

## Token / Context Kuralları

- `PROGRESS.md` kısa aktif kayıttır; oturum başında okunabilir.
- Arşiv `PROGRESS-HISTORY.md` dosyasını **limit'siz okuma**; yalnız tarihsel araştırmada ilgili bölümünü aç.
- `MASTER-PLAN.md` ve `phase-*.md` dosyalarını **limit'siz `Read` ile çekme**.
  Önce başlıkları tara (ilk ~120 satır), sonra ilgili bölümü `offset`+`limit` ile oku.
- **Aktif faz dışındaki** `phase-N-*.md` ve `refactor-*.md` dosyalarını "context için" açma.
- Aynı dosyayı bir session'da iki kez okuma.
- Kod araması için **`Glob` ve `Grep`** kullan; klasör tarama / `ls -R` yapma.
- `bin/`, `obj/`, `_Migrations.SQLite.archive/` klasörlerini görmezden gel
  (arşiv ve build çıktıları).
- Cevaplar kısa; dosya referansı `[path:line](path#Lline)` formatında.
- Tamamlanan aktif fazı `PROGRESS.md` dosyasında işaretle; ayrıntıyı ilgili plan dosyasında tut.

## Güncellik Önceliği

Dokümanlar çakıştığında bu sıra geçerlidir (üstteki daha güncel):

1. `CLAUDE.md` (bu dosya) — anlık kurallar ve mimari sabitler
2. `docs/PROGRESS.md` — aktif çalışma ve faz
3. Aktif çalışmanın detaylı plan/spec dosyası — güncel uygulama kararları
4. `docs/MASTER-PLAN.md` — genel faz haritası ve mimari kararlar özeti
5. `docs/PROGRESS-HISTORY.md` — tamamlanmış çalışmaların tarihsel arşivi
6. `docs/phase-N-*.md` / `docs/refactor-*.md` — diğer uygulama detayları
7. `docs/project-spec-canonical.md`, `auth-spec.md` vb. — başlangıç vizyonu / tarihsel kararlar

`docs/project-spec-canonical.md` ve diğer büyük spec dosyaları **tarihsel** içerik taşıyabilir; güncel mimari kararlar için yukarıdaki kaynaklara bak.

## Veri Durumu

Proje şu an **geliştirme/dummy veri** aşamasındadır. Sistemde gerçek üretim verisi yoktur. Tablo, kolon, migration ve model sadeleştirme kararlarında geriye dönük üretim verisi koruma kaygısı öncelikli değildir; ancak migration etkileri ve dokümantasyon değişiklikleri net yazılmalıdır.

## Komutlar (doğrulanmış)

Çözüm dosyası: `KiraTakip.slnx`

```powershell
# Build (çözüm)
dotnet build KiraTakip.slnx

# Çalıştır
dotnet run --project src/KiraTakip.Web/KiraTakip.Web.csproj

# Testler
dotnet test tests\KiraTakip.Tests\KiraTakip.Tests.csproj
# Not: Testler artık DBTeknoPark_Test şemasını KENDİLİĞİNDEN migrate ETMEZ (tests/KiraTakip.Tests/Infrastructure/DatabaseFixture.cs).
# Yeni migration eklediyse çalıştırmadan önce "DB güncelle" komutunu elle koş; entity model'de migration'a
# dökülmemiş bir değişiklik varsa testler net bir InvalidOperationException ile erken durur.

# EF migration ekle
dotnet ef migrations add <Name> --project src/KiraTakip.Infrastructure/KiraTakip.Infrastructure.csproj --startup-project src/KiraTakip.Web/KiraTakip.Web.csproj

# DB güncelle
dotnet ef database update --project src/KiraTakip.Infrastructure/KiraTakip.Infrastructure.csproj --startup-project src/KiraTakip.Web/KiraTakip.Web.csproj

# Migration geri al (son migration'a kadar)
dotnet ef database update <PreviousMigrationName> --project src/KiraTakip.Infrastructure/KiraTakip.Infrastructure.csproj --startup-project src/KiraTakip.Web/KiraTakip.Web.csproj
```

**Not:** Uygulama lokalde çalışırken `dotnet build` MSB dosya kilidi hatası verir;
CS derleme hatası yoksa bu normaldir, çıktıyı buna göre yorumla.

## Dil ve Stil

- Kullanıcıyla **Türkçe** konuş.
- Açıklama yerine eylem; gerekçe sadece sorulduğunda.
- Kod yorumlarını gereksiz ekleme (`CLAUDE` ana kuralı geçerli).
- Cevaplar kısa, başlık ve madde spam'i yapma.

## Yapma Listesi

- "Sadece okumak için" `dotnet build` / `dotnet run` koşma.
- `dotnet ef` komutlarını `--project` / `--startup-project` bayrakları olmadan deneme.
- `docs/` altındaki büyük spec dosyalarını tamamen `Read` ile çekme.
- Aktif faz dışındaki phase dosyalarını "context için" yükleme.
- Magic string yazma — `Authorization/RoleNames.cs`, `AppClaimTypes.cs`,
  `PermissionCatalog` sabitlerini kullan.
- `_Migrations.SQLite.archive/` içine dokunma (arşiv).

## Mimari Sabitler (hızlı referans)

- **DbContext:** `KiraTakip/Data/ApplicationDbContext.cs` (IdentityDbContext)
- **Roller:** SistemYonetici · KiraciYoneticisi
- **Yetki katmanları:** Rol → Permission (`Property.Create` vb.) → Kapsam (`KullaniciYetkiKapsami` / `AccessScope` row-level)
- **Her write endpoint'in kendi yetkisi vardır (tüm projede zorunlu):** State değiştiren her POST endpoint için endpoint'in adıyla ayrı bir 3. seviye izin oluşturulur (örn. `POST Lease/Terminate` → `Internal.Lease.Terminate`). Yeni write endpoint = yeni izin. Mevcut izinler birleştirilerek yeni bir endpoint korunmaz. GET endpoint'leri modül seviyesindeki izinle korunur. Ayrıntı: `docs/refactor-permission-hiyerarsisi.md` §1.3.
- **Kapsam (row-level) yalnız serviste:** Kapsam kontrolü servis içinde yapılır; işlemi yapan kullanıcının kapsamı `IPermissionScopeReader`'dan işlem anında okunur, parametre/DTO alanıyla taşınmaz. `ISpaceScopeService` kapsam oluşturmak için hedef kullanıcının atamalarını girdi olarak alır. Reader doldurulmadan okunursa hata verir (fail-closed); `YetkiKapsamiActionFilter` oturum açmış her istekte başlatır. Repository kapsamı non-nullable parametreyle alır, reader almaz. Controller kapsam/cache okumaz. Arka plan, seed, anonim ve iç çözüm (S/B/I) yolları reader okumaz. Sınıflar: `docs/refactor-alan-p7f-kapsam-matrisi.md`.
- **Application servis girdisi:** İş girdisi alan Application servis metodu tek bir Input/Query/Command DTO alır. Kimlikler ve diğer iş girdileri DTO'da tanımlanır. Girdi gerektirmeyen metot parametresiz kalabilir. `CancellationToken` ayrı son parametre olabilir. Mevcut `TableQuery` sayfalama girdisidir. Teknik sözleşmeler ve Web katmanındaki `ICurrentUserPermissionService` kuralın kapsamı dışındadır. Architecture testi geçici listedeki eski imzaları denetler. Dönüşüm paketleri listeden yalnız tamamlanan imzaları çıkarır.
- **Controller yalnız iletir (Onur, 2026-12-16):** Controller, view'dan veya dışarıdan gelen girdiyi DTO ile servise aktarır. Servis sonucunu HTTP yanıtına, view'a ya da ModelState'e eşler. Kendisi yalnız `[Authorize]` attribute'u ile endpoint yetkisini ve antiforgery'yi uygular.
  - Girdi geçerliliği, kaydın varlığı ve sahipliği, işlem durumu, işlem yetkisi ve kapsam servisin işidir.
  - **İstek bağlamı DTO'ya konmaz:** Kullanıcı kimliği, kullanıcı türü, kiracı, izinler ve kapsam gibi token veya oturumdan gelen değerler DTO alanıyla taşınmaz. Servis bunları `ICurrentUserContext`, `IPermissionScopeReader` ve Application'daki izin okuma arayüzünden alır. Web veya API tarafındaki uygulama bu arayüzleri HttpContext'ten doldurur.
  - **Yazma servisi kaydı kendisi yükler:** Servis kimlik veya token alır. Entity veya yetki bayrağı DTO ile taşınmaz.
  - **Form kontrolü:** `IValidator<T>` ile yapılan form girdisi kontrolü formda kalabilir. Aynı kural serviste de zorunludur.
  - **Yönlendirme:** Servis kaydın durumunu döner. Sayfa seçimini controller yapar.
  - **Amaç:** Application katmanı MVC'den bağımsız kalmalı. Proje ileride API ve React ön yüze taşınacak.
  - Envanter ve düzeltme paketleri: `docs/refactor-controller-dogrulama-envanteri.md`.
- **Zaman standardı:** Tüm projede zaman Türkiye iş saatidir (`IBusinessClock.Now/Today`); DB'ye iş saatiyle yazılır, ekranda çevrilmez. `DateTime.UtcNow/Now/Today`, `DateTimeOffset.UtcNow/Now`, `TimeProvider.System`, `ToLocalTime`/`ToUniversalTime` yasak (mimari test `BusinessTimeArchitectureTests`).
- **Connection string:** `appsettings.json` → `DefaultConnection` (SQL Server)
- **Seed:** `Infrastructure/Seeding/SeedDataService.cs` (DummyDataService Phase 3'te kaldırıldı)
