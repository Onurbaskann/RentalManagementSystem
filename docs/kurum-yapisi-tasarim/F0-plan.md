# F0 planı: bugünkü faturalama davranışını kilitleyen testler

> 2026-12-24. Kaynak: `30-f0-karakterizasyon.md`, `19-test-durumu.md`. **Üretim kodu değişmez.**
> Amaç: F2'de takvim kararı ayardan `IBillingRules`'a taşınırken davranışın değişmediğini kanıtlamak.

## Adımlar

Her adım ayrı commit olur. Sırayla yürüyen tek bir yazma ajanı (Sonnet) çalışır, her adımı bir Opus denetçi kontrol eder.

### F0.1 Test fabrikası (mekanik)
- Yeni `tests/KiraTakip.Tests/Support/Charges/TestChargeGeneration.cs`:
  ```csharp
  internal static class TestChargeGeneration
  {
      public static ChargeGenerationService Create(ApplicationDbContext context,
          IOperationalPolicyProvider? policy = null, IPermissionScopeReader? scope = null);
  }
  ```
  - Varsayılan policy `new TestOperationalPolicyProvider()`.
  - Varsayılan scope `TestScopes.Global()`.
  - Clock `TestBusinessClock.Create()`.
  - Diğer bağımlılıklar mevcut kurulumlardaki somut tiplerle aynıdır.
- `ChargeGenerationService`'i doğrudan kuran 19 yer bu fabrikaya geçer (liste `30-…` §a).
- Test mantığı değişmez. Yalnız kurulum satırı değişir.
- **Neden:** F2'de constructor değiştiğinde 19 yer yerine tek yer güncellenir.
- Doğrulama: değişen test sınıfları hedefli koşulur. Sonuçlar geçişten önceki koşuyla aynı olmalıdır.

### F0.2 Harness yardımcıları
- `LeaseServiceTestHarness`'a iki metot eklenir:
  - `CreateActiveLeaseWithChargesAsync(seed, start, end, graceDays, period, rent)`: taslak, aktif, dondurulmuş, tahakkuku üretilmiş sözleşme.
  - `CurrentChargesAsync(leaseId)`: değiştirilmemiş tahakkukları dönem sırasıyla döndürür.
- Mevcut testler bu metotlara taşınmaz. Yeni metotlar yalnız yeni testler içindir.

### F0.3 Karakterizasyon testleri
- Yeni `tests/KiraTakip.Tests/Integration/Charges/InstitutionBillingCharacterizationTests.cs`:
  - Koleksiyon `Database collection`.
  - Her test bir transaction içinde çalışır, sonunda rollback yapılır.
- Kurum seçimi test sınıfı içindeki tek bir yardımcıdan yapılır: `UsePrivate()` / `UsePublic()`.
  - Bugün bu yardımcı ayarı (`AnchoredMonthly`) değiştirir. F2'de yalnız bu yardımcı değişir.
- Senaryolar (tutarlar `30-…` §c):

| # | Kurum | Senaryo |
|---|---|---|
| 1 | Özel | Aylık, 2027-10-21 → 2028-10-20: 13 tahakkuk, kıst 11/30 ve 20/30, vadeler |
| 2 | Özel | 1 + 2028-03-05 fesih: Mart kalır, Nisan ve sonrası iptal (**soru S-F0-2**) |
| 3 | Özel | 2027-12-20 bitişli sözleşme 2028-02-29'a uzatılır (**soru S-F0-1**) |
| 4 | Kamu | 3 aylık, 3000, ek süre 9: dönemler, vadeler, son dönem 438,20 |
| 5 | Kamu | Yıllık 12000: 12000, 12000, 3024,66 |
| 6 | Kamu | 5 + 2028-06-10 fesih: 3. dönem iptal |
| 7 | Kamu | 5 + uzatma (kısa dönem yenilenir); dönem başı olmayan tarihte yeniden üretim reddedilir. Çalıştırılarak belirlendi: yenilenen 3. dönem (2029-03-01..2030-02-28) 12.000 |
| 8 | Kamu | Aylık, 31 Ocak başlangıç: ay sonu kayması, vadeler, son kıst 32,26 |
| 9 | Kamu | Rapordaki aylık tutar üretilen tahakkukla eşleşir (`FrozenMonthlyAmountTests`'e eklenir). Çalıştırılarak belirlendi: yıllıkta da "aylık" tutar 32.000 = yıllık tahakkuk, 12'ye bölünmez (Onur'a soruldu) |
| 10 | — | 4 ve 5, bayrak açık ve kapalı (Theory) çalıştırıldığında aynı sonucu verir |

- Koddan kesinleşmeyen değerler (7'deki fiyat, 9'daki yıllık "aylık" tutar) testte bugünkü çıktıyla yazılır. Planda bunlar "çalıştırılarak belirlendi" diye işaretlenir.

## Kapsam dışı
- Üretim kodu değişmez.
- Mevcut testlerin mantığı değişmez.
- Mevcut 120 dönem, TÜFE ve dondurma ×N testleri tekrar yazılmaz.

## Kabul
- F0.1'den sonra değişen sınıfların tümü geçer.
- F0.3 testleri bugünkü kodla geçer.
- Tüm test paketi koşulmaz. Yalnız şu sınıflar koşulur:
  - `InstitutionBillingCharacterization`
  - `FrozenMonthlyAmount`
  - fabrika geçişinde değişen sınıflar
  - `Architecture`

## Onur'un cevapları (2026-12-24)
- **S-F0-1 = A:** Bu bir hata. Özel'de de uzatmada eksik günler tamamlanacak: ödenmemiş tahakkuk yenilenecek, ödenmiş tahakkuk için fark borcu açılacak. Düzeltme F0'dan önce ayrı küçük bir iş olarak yapılır (D1). Senaryo 3 düzeltilmiş davranışı test eder.
- **S-F0-2 = B:** Fesih ayı kıstla kesilir. Örnek: 5 Mart fesih → 1.000 × 5/30 = 166,67. Bu da ayrı bir düzeltme (D2). Ödenmiş ay ve Kamu'ya uygulanıp uygulanmayacağı Onur'a soruldu.
- D2 ayrıntısı:
  - (a) A: Fesih ayı ödenmişse ya da korunuyorsa tahakkuka dokunulmaz, fazla ödeme uyarıyla listelenir (K53 ile aynı). İadeyi Onur elle yapar.
  - (b) A: Kıst kuralı iki kurumda da aynıdır (ortak kod). Örnek: yıllık 12.000, dönem 2028-03-01..2029-02-28, fesih 2028-06-10 → 12.000 × 102/365 = 3.353,42.
- S-F1-1: Bu dalın Özel test DB'si `DBTeknoPark_Test`. `KiraTakipDb_Test` main'indir; bu daldan ona bağlanılmaz.

## Sorular (Onur)
- **S-F0-1:** Özel sözleşme 20 Aralık'ta bitiyordu, Aralık tahakkuku 1-20 Aralık için kesildi (666,67). Sözleşme Şubat sonuna uzatılınca 21-31 Aralık hiç faturalanmıyor.
  - Kod takvim ayında var olan ayı atlıyor (`ChargeGenerationService.cs:74-80`).
  - Kamu tarafı (`:82-118`) aynı durumda eski tahakkuku yeniler ya da fark borcu açar.
  - Bu bir hata gibi duruyor. Hataysa F0 bunu kilitlemez; ayrı bir düzeltme olarak ele alınır.
- **S-F0-2:** Özel'de 5 Mart'ta feshedilen sözleşmenin Mart tahakkuku tam ay olarak kalıyor (kıst yapılmıyor). Bilinçli kural mı?
