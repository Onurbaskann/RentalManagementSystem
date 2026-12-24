# Kurum yapısı tasarımı — ilkeler ve süreç

> Tarih: 2026-12-24 · Dal: `alan-hiyerarsisi` · Önceki analiz: `docs/analiz-kurum-yapisi/` (00-sentez + 01..10)
> Bu klasör tasarım aşamasının kaydıdır: araştırma raporları, değerlendirme ve faz planları burada tutulur.

## Onaylanan yön (Onur, 2026-12-24)

- **Yol 2:** Kalıtım zinciri büyük servislerde değil, küçük kural sınıflarında kurulur. Servisler ortak kalır, kuruma göre değişen kararları dar arayüzlerden (`IBillingRules` vb.) alır.
- **Zincir:** `Base` → `Ozel` / `Kamu` (kategori base'leri) → kurum sınıfı (`EgeTeknopark`, `EgeUniversitesi`; ileride başka teknopark ve üniversiteler).
- Kararlar S1–S6, S12: `docs/analiz-kurum-yapisi/00-sentez.md` §8. Kalan kamu istekleri iskelet kurulduktan sonra Onur'dan tek tek gelir.

## İlkeler (Onur)

1. Burası kritik: buradaki hata uzun vadede büyük sorun çıkarır. Acele edilmez.
2. **Generic ve tekrarsız:** kod tekrarı düşük; clean code ve SOLID.
3. **Spagetti yok, okunabilirlik yüksek.**
4. **OVER ENGINEERING YOK.** Yalnız kanıtlı farklar için arayüz açılır; "ileride lazım olur" diye soyutlama yapılmaz. Boş ara sınıf yalnız zincirin gereği olarak (kategori/kurum) bulunur.
5. Halüsinasyonu önlemek için işler küçük parçalara bölünür; büyük kod blokları ve çok sayıda dosya tek seferde değiştirilmez.
6. Her çıktı netleşmiş gereksinimlere göre doğrulanır; sağlam testler yazılır.

## Süreç

1. **Araştırma (bu adım):** Okuma ajanları kodu ayrıntılı inceler; her iddia dosya:satır ile. Raporlar `10-..` ile başlayan dosyalara kaydedilir.
2. **Değerlendirme:** Raporlar birleştirilir; arayüz listesi, sınıf ağacı, kayıt biçimi ve faz bölünmesi önerilir (`01-degerlendirme.md`). Onur onaylar.
3. **Faz ayrımı:** İş küçük fazlara bölünür.
4. **İkinci araştırma:** Her faz için okuma ajanlarıyla yeniden ayrıntılı analiz ve değerlendirme; gözden kaçan kalmasın.
5. **Faz planı:** Her faz ayrıntılı planlanır (`Fx-plan.md`), Onur onaylar.
6. **Uygulama:** Küçük parçalar, yazma ajanı + Opus denetçi, ilgili testler, faz sonunda commit.

## Sınırlar

- Alt ajan sayı sınırı bu iş için kaldırıldı (Onur, 2026-12-24).
- `appsettings*.json` ve `.env` açılmaz; DB yalnız `DBTeknoPark_Test` (DESİS için `DBMulkYonetim_Test`), canlıya bağlanılmaz.
- Tüm test paketi çalıştırılmaz; yalnız ilgili test sınıfları.
