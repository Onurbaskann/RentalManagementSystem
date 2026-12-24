# D planı: uzatmada eksik gün (D1) ve fesih dönemi kıstı (D2)

> 2026-12-24. Kaynak: okuma ajanı raporu (aşağıda özet). Kararlar Onur: D1 = hata, düzeltilecek; D2 = fesih dönemi kıstla kesilir, iki kurumda aynı; fesih dönemi ödenmişse/korunuyorsa dokunulmaz, uyarıyla listelenir. F0'dan önce yapılır.
> CGS = `src/KiraTakip.Application/Services/Charges/ChargeGenerationService.cs`.

## D1 Uzatmada eksik gün (Özel)
- Bugün: `GenerateForLeaseAsync` takvim dalı (CGS:74-80) o ay için tahakkuk varsa ayı atlıyor. Bu yüzden uzatmada eski kısmi son ay tamamlanmıyor.
- Çözüm: takvim dalı silinir, çapalı dal (CGS:82-118) herkese uygulanır. Böylece iki yol tek yola iner (kod kopyası azalır):
  - Ödenmemiş ve korunmayan kısa ay: iptal edilir ve tam ay yeniden kesilir (`ReplacesChargeId`).
  - Ödenmiş ya da korunan kısa ay: aradaki fark için "uzatma farkı" borcu açılır.
- Takvimde `GetPeriodEnd` tam ay için ay sonunu verir; karşılaştırma doğru çalışır. Tamamlanan ay eski fiyatla kesilir, yeni fiyat sonraki ayın 1'inden başlar (mevcut kural).
- Bilinen uç durum (Kamu'da bugün de var): korunan kısa ay için fark açıldıktan sonra ödeme geri alınırsa çift borç oluşabilir. Kapsam dışı.

## D2 Fesih dönemi kıstı (iki kurum)
- Etkin bitiş: CGS içinde tek yardımcı `BillingEnd(lease) => lease.TerminationDate ?? lease.EndDate`. Dönem listesi, dönem sonu ve kıst bu değeri kullanır. Entity ve policy değişmez.
- `GenerateForLeaseAsync` gövdesi özel bir çekirdeğe taşınır: `GenerateCoreAsync(lease, replaced, onlyPeriodStart)`. Public metot yalnız "sözleşme aktif" kontrolünü yapıp çekirdeği çağırır. Bunun nedeni: fesih anında sözleşme artık Terminated durumda.
- `CancelFutureChargesAsync`:
  1. İlk ele alınan dönem artık fesih tarihini içeren dönemdir: takvimde ayın 1'i, çapalıda içeren dönemin başı.
  2. Fesih dönemi tahakkuku:
     - İptal edilmiş ya da `PeriodEnd <= fesih` ise dokunulmaz.
     - Ödenmiş, kısmi ödenmiş ya da korunuyorsa dokunulmaz ve uyarı listesine (`RetainedChargeDto`) eklenir.
     - Aynı dönemde "fark" borcu (Manual) varsa dokunulmaz ve uyarı listesine eklenir.
     - Diğer durumlarda iptal edilir (`IsReplacedByRegeneration`), sonra çekirdek yalnız o dönem için çağrılır ve kıstlı yeni tahakkuk kesilir.
  3. Sonraki dönemler bugünkü gibi iptal edilir.
- Fesih günü dahildir: son kullanım günü fesih günüdür (doluluk kuralı da aynı: `SpaceOccupancyPolicy.cs:160`).
- Örnekler:
  - Özel, aylık 1.000, fesih 5 Mart → 166,67.
  - Kamu, yıllık 12.000, dönem 2028-03-01..2029-02-28, fesih 2028-06-10 → 3.353,42.
- Kurallar aynen kalır:
  - İlk ay tek seferlik kalem kıstlanmaz.
  - Takvimde kıst /30.
  - Kalemler ve KDV güncel dondurulmuş tarifeden yeniden hesaplanır.
  - Muafiyette tutar 0 ise yeni tahakkuk kesilmez.
- Grup sözleşmeleri aynı metotlardan geçer; grup servisi değişmez.

## Testler
- Güncellenecekler:
  - `FrozenRateChargeGenerationTests` (~396-425): uzatmada Mart yenilenir.
  - `AnchoredMonthlyChargeGenerationTests` (~213-230) ve `BillingPeriodChargeGenerationTests` (~236-248): fesih dönemi artık kıstlı ve değiştirilmiş.
- Koşturulup bakılacaklar:
  - `LeaseExtensionTests`
  - `LeaseExtensionPaymentStoreTests`
  - `FrozenMonthlyAmountTests`
  - `RegenerationEngineTests`
  - `LeaseGroupLifecycleTests`
- Yeni testler (`Integration/Charges/TerminationAndExtensionProrationTests.cs`):
  - Takvimde uzatma, ay ödenmemiş: ay yenilenir.
  - Takvimde uzatma, ay ödenmiş: fark borcu açılır.
  - Takvimde fesih 5 Mart: 166,67.
  - Yıllık fesih: 3.353,42.
  - Fesih dönemi ödenmiş: tahakkuk aynı kalır, uyarı listesinde döner.
  - Dönem sonunda fesih: değişiklik olmaz.
  - Dönem başında fesih: 1 gün kesilir.
  - Fark borcu olan dönemde fesih: tahakkuk aynı kalır, uyarı listesinde döner.
- Yalnız ilgili sınıflar koşulur; tüm paket koşulmaz.

## Uygulama
- Tek yazma ajanı (Sonnet) çalışır: önce D1, sonra D2, ayrı commit'lerle. Her adımı bir Opus denetçi inceler.

## Bilinen tutarsızlık (kapsam dışı)
- `SpaceRepository.cs:144` ve `PaymentStoreRoutingRepository.cs:200` `TerminationDate > today` karşılaştırmasıyla fesih gününü hariç sayıyor.
