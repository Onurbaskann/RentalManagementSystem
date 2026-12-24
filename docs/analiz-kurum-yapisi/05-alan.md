# 05 — Alan (Spaces)

> Kurum bazlı yapı analizi, okuma ajanı raporu (2026-12-24). Yalnız okuma; kanıtlar dosya:satır. Sentez: [00-sentez.md](00-sentez.md).
> Kısaltmalar: D=`src/KiraTakip.Domain`, A=`src/KiraTakip.Application/Services`, W=`src/KiraTakip.Web`, X=`tools/KiraTakip.ExcelAktarim/Desis`.

**Sonuç:** "Alan yapısı büyük ölçüde ortak" tahmini doğrulandı. Domain ve servislerde Ege/teknopark/kamu koşulu yok. Farklar veride (tür, attribute, ağaç düzeni), aktarım aracında, seed'de ve metinlerde. Alan tarafında türetilmiş servise şimdilik ihtiyaç görünmüyor.

## 1. Harita
- `Space`: `ParentId`, `SpaceTypeId`, `Code`, `Area`, `Usage`, `Path`, `Depth` (D/Models/Entities/Space.cs:10-37). Yanında `SpaceAddress`, `SpaceType` (+varsayılan attribute), `SpaceAttributeDefinition/Value`, `SpaceRate`, `PreAllocation`.
- Kullanım: Kiralanabilir, Rezerve edilebilir, Kiralanamaz (D/Models/Enums/SpaceEnums.cs:3-8).
- Faturalanan m² sözleşme satırında: `LeaseArea.RentedArea` (D/Models/Entities/LeaseArea.cs:13).
- Servisler: A/Spaces (Space, Type, Attribute, Rate, Occupancy, Scope, PreAllocation). DI: `src/KiraTakip.Application/DependencyInjection/ApplicationModule.cs:56-64`.

## 2. Kural envanteri
| Kural | Nerede | Sınıf | Gerekçe |
|---|---|---|---|
| Path ve en çok 20 seviye | D/Spaces/SpaceTreePolicy.cs:7-12 | ORTAK | Teknik |
| Üst alan değiştirilemez | D/Spaces/SpaceChangePolicy.cs:71 | ORTAK | Kapsam ve geçmiş Path'e bağlı |
| m² >0, 2 ondalık; açık sözleşmede kilitli | SpaceChangePolicy.cs:50-80 | ORTAK | |
| Alt m² toplamı üstü aşarsa yalnız uyarı | SpaceChangePolicy.cs:112-113 | AYAR | Kurum engel/otomatik toplam isteyebilir |
| Açık kayıt varken kullanım değişmez; iç içe rezerve alan yok | SpaceChangePolicy.cs:115-140 | ORTAK | |
| Pasifleştirme ve silme engelleri | SpaceChangePolicy.cs:89-105 | ORTAK | |
| Kök oluşturma yalnız global yetkiliye | A/Spaces/SpaceService.cs:235 | ORTAK | |
| Kökte dört adres alanı zorunlu | SpaceService.cs:266-283, 451-453 | KATEGORİ ADAYI | Kamuda kök mülkiyet düğümü; DESİS "eksik" işaretiyle dolduruyor (X/DesisImporter.cs:520) |
| Kod aynı üst altında tekil, boşsa addan üretilir | SpaceService.cs:241-243, 286-288; SpaceConfiguration.cs:20-27 | KATEGORİ ADAYI | Kamuda envanter kodunun global tekilliği/zorunluluğu garanti değil |
| Ön tahsis yalnız aktif kiralanabilir alana | D/Spaces/PreAllocationPolicy.cs:18-40 | ORTAK; KURUM ADAYI | Kamuda ön tahsis var mı belirsiz |
| Ön tahsis çakışma ve kiracı kapsamı | A/Spaces/PreAllocationService.cs:100-121 | ORTAK | |
| Rezervasyon yalnız `Reservable` | D/Reservations/ReservationSpacePolicy.cs:7-8 | ORTAK | |
| Doluluk: yaprak kiralanabilir birim sayılır | D/Spaces/SpaceOccupancyPolicy.cs:99-134; SpaceService.cs:67-88 | ORTAK; sayım birimi AYAR | Adet yerine m² istenebilir |
| Feshedilen sözleşme alanı fesih tarihine kadar tutar | SpaceOccupancyPolicy.cs:151-161 | ORTAK | |
| Kapsam = kök yolları | A/Spaces/SpaceScopeService.cs; A/Identity/SpaceAssignmentPolicy.cs | ORTAK | |
| Fiyat çözümü: alan → atalar → genel tarife (eksen: kiracı kategorisi + tahakkuk türü) | A/Pricing/SpaceRateResolver.cs:16-58 | KATEGORİ ADAYI | Kamuda bedel ihale/sözleşme kaynaklı olabilir; en güçlü hook adayı |
| Faturalanan m²: girilen → kayıtlı → alan m²; değiştirmek ayrı yetki | A/Leases/LeaseApplicationRules.cs:141-157; PermissionCatalog.cs:105 | ORTAK; kaynak m² AYAR | Açık/kapalı alan ayrımı hesaba girmiyor |
| Tür ve attribute yönetimi, tip doğrulama | A/Spaces/SpaceTypeService.cs:95-102; SpaceAttributeService.cs:47-50, 143-158 | ORTAK | Veriyle yapılandırılıyor |

## 3. Kuruma göre veri alanları
- **Envanter kodu:** ayrı alan yok, `Space.Code` (≤50, D/Spaces/SpaceInputRules.cs:7). DESİS'te yer adından çıkarılıyor, uzunsa kısaltılıyor (X/DesisSpacePlanner.cs:41, 139-144).
- **Mülkiyet ve ilçe:** ağaç düğümü (Mülkiyet → ilçe → yer → nokta); türler `MULKIYET`, `ILCE` (X/DesisPlanModels.cs:41-44, DesisSpacePlanner.cs:110-129).
- **Pafta, ada, parsel, açık/kapalı m², m² bilinmiyor, konum:** attribute (X/DesisCatalogPlanner.cs:35-41).
- **Tapu:** karşılığı yok.
- **Attribute sınırları:** tanımlar tek global liste, kod tekil (SpaceAttributeDefinitionConfiguration.cs:15-18). Zorunluluk, benzersizlik, kurum/kategori alanı yok. Tür bağı yalnız öneri (W/Controllers/SpaceController.cs:370). Değer string (D/Models/Entities/SpaceAttributeValue.cs:15). `src` içinde attribute koduna bakan iş mantığı yok (yalnız seed).

## 4. Gömülü kurum/kategori izleri
- DESİS aracı: varsayılan İzmir/Bornova (X/DesisPlanModels.cs:36-37), sabit çok noktalı kod listesi (:59-60), sabit mülkiyet listesi E.Ü./HAZ/E.Ü.-HAZ (X/DesisSpacePlanner.cs:17-22), ilçe listesi ve addan ilçe tahmini (:24-30, 235-260), KDV 20.
- Teknopark seed'i: `src/KiraTakip.Infrastructure/Persistence/Seeding/SpaceSeedData.cs:14-16`, :82-92 (Kampüs, Bina, Ofis, Masa), :125-177 (Teknokent blokları).
- Metinler: W/Views/Help/Sections/_YonetimAnasayfa.cshtml:29, _YonetimKiraci.cshtml:15, _YonetimTasinmaz.cshtml:32.
- DB adı kilidi: `src/KiraTakip.Infrastructure/Persistence/BranchDatabaseGuard.cs:13-19`.

## 5. Base servis ve hook önerileri
Servisin tamamını türetmek yerine dar politika arayüzü ya da birkaç `protected virtual` hook:
- `SpaceService`: `ValidateRootAddress` (:266-283 ile `UpdateAddressCoreAsync` :386-399 ortak kullanmalı), `ResolveCode/ValidateCode` (:238-243, 286-288), `ValidateExtraAsync(input)`, `OnSavingAsync`.
- `SpaceAttributeService`: `GetRequiredAttributes(spaceType)`, `ValidateValues`.
- `SpaceRateResolver`: fiyat kaynağı zinciri (tahakkuk/sözleşme ile birlikte karar).
- `PreAllocationService`: `IsEnabled`, `ValidateCreate`; özellik kapatılacaksa ayar yeterli.
- Domain politikaları statik (`SpaceChangePolicy` vb.); kural değişirse parametre ya da politika arayüzü gerekir.
- Type, Scope, Occupancy servisleri ortak kalsın.

## 6. Ön yüz değişim noktaları
- W/Views/Space/_SpaceFields.cshtml:48-75 (tür, kullanım, m²), :86-104 (adres): kuruma özel alan için partial yuvası.
- W/Views/Space/Tree.cshtml (1219 satır): aksiyonlar :25-27, kullanım filtreleri :61-63, adres/özellik kartları ~:405-455, fiyat matrisi :830-960, rezervasyon kuralı :1080-1180. Partial'lara bölünmeden kuruma göre yönetmek zor.
- W/Views/Space/Index.cshtml:45, 64-70 ve _SpaceCard.cshtml:25-40: kamuda envanter kodu ve mülkiyet istenebilir.
- Alan seçici: W/Views/Shared/Uni/_UniSpaceTreeSelect.cshtml, W/wwwroot/js/uni-space-tree-select.js:135-158.
- Terimler ("Taşınmaz", "Alan", "Teknopark") için kurum terim sözlüğü.

## 7. Riskler ve açık sorular
Riskler:
- DESİS'te m² bilinmeyen yere 1 m² yazılıyor (X/DesisSpacePlanner.cs:153-160); m² tabanlı fiyat ve doluluk raporlarını bozar.
- Üst düğüm m²'si aktarımda bir kez toplanıyor (`RollUpAreas`); sonra güncellenmiyor.
- Mülkiyet ve ilçe ağaçta; üst alan değiştirilemediği için yanlış ilçe (varsayılan Bornova) taşınamaz.
- Tür ve attribute listeleri global; kurumlar tek DB'yi paylaşırsa kök kodu, tür kodu, attribute kodu çakışır.

Açık sorular:
1. Her kurum ayrı DB ve ayrı kurulum mu?
2. Ege Teknopark ile Ege Üniversitesi aynı alanları (kampüs) paylaşıyor mu?
3. Kamuda envanter kodu zorunlu ve global tekil mi?
4. Ada/parsel/pafta/tapu aranacak, raporlanacak ya da zorunlu olacak mı? Evetse attribute yetmez.
5. Kamuda ön tahsis ve rezervasyon kullanılacak mı?
6. Açık/kapalı m² bedel hesabına ayrı ayrı girecek mi?

İncelenmeyenler: `SpaceController` ve `Tree.cshtml` tamamı (yalnız Grep), `space-scope-tree.js`, `lease-space-select.js`, testler.
