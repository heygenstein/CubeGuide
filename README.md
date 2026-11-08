# CubeGuide

Gerçek 3×3 Rubik küpünüzü adım adım çözdürmeyi hedefleyen WPF masaüstü uygulaması (.NET 10).

## Çalıştırma

**Terminal olmadan:** `publish\CubeGuide.Desktop.exe` dosyasına çift tıklayın (kısayolunu masaüstüne koyabilirsiniz).
Bu bilgisayarda .NET 10 Masaüstü Çalışma Zamanı kurulu olmalıdır (geliştirme bilgisayarında zaten var).

Kod değiştikten sonra exe'yi yeniden üretmek için:

```powershell
dotnet publish src/CubeGuide.Desktop -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish
```

Geliştirirken:

```powershell
dotnet run --project src/CubeGuide.Desktop    # uygulama
dotnet test                                   # testler
```

## Proje düzeni

| Proje | İçerik |
|---|---|
| `src/CubeGuide.Core` | Saf C# (WPF bağımlılığı yok). Küp durumu, hamleler, doğrulama, karıştırma, Türkçe talimatlar. |
| `src/CubeGuide.Desktop` | WPF arayüzü, ViewModel'ler (CommunityToolkit.Mvvm), 3D çizim (HelixToolkit.Wpf 3.1.2). |
| `src/CubeGuide.Solver` | Kociemba iki aşamalı çözücü adaptörü + değiştirilmeden kopyalanmış MIT kodu (`ThirdParty/RubiksCube`, bkz. `NOTICE.md`). |
| `src/CubeGuide.Vision` | OpenCvSharp4 (Apache-2.0): kamera akışı (`WebcamSource`), ızgaradan renk örnekleme, bulanıklık/parlama tespiti (`FaceSampler`), test için yapay kamera. |
| `tests/CubeGuide.Tests` | xUnit testleri (Core, çözücü, adım takibi, JSON, tarama, OpenCV). |

### Kamerayla tarama (Aşama 3)

- `Core/Scanning/ScanSession.cs`: 6 yüzün sırası ve yönü (hangi yüz kameraya, hangisi yukarı), 90° döndürme.
- `Core/Scanning/ScanColorClassifier.cs`: Merkez kareleri o ışıktaki referans renk olur; Macar algoritmasıyla
  "her renkten tam 9" kısıtı altında en iyi atama; yakın kalan kareler "belirsiz" işaretlenir.
- `Core/Scanning/LabColor.cs`: Parlaklıktan bağımsız renk uzaklığı (a/(L+16), b/(L+16)).
- `Core/Scanning/StabilityTracker.cs`: Renkler birkaç kare boyunca değişmeyince "sabit" der.
- `Core/Scanning/ScanOrientationFixer.cs`: Yan tutulmuş yüzleri bulur (4⁶ yön birleşimini dener); tek çözüm varsa düzeltir ve not düşer.
- `Vision/StickerDetector.cs`: Çıkartmaları otomatik bulur (kenarlar + yerel eşik → kare adaylar → 3×3 kafes uydurma).
  Küp eğik, uzak, kenarda veya çıkartmasız olabilir; bulunamazsa sabit ızgaraya düşer.
- `Vision/FaceSampler.cs`: Hücre okuma (ortanca Lab), parlama ↔ parlak beyaz ayrımı (kenar halkası), kontrasta göre
  normalize edilmiş netlik ölçüsü, fotoğraf için 4 köşeden perspektif düzeltme, Türkçe karakterli yoldan resim okuma.
- `Vision/SyntheticCubeRenderer.cs`: Testler için gerçekçi yapay kamera görüntüsü (eğiklik, perspektif, ışık farkı,
  beyaz dengesi, parlama, gürültü, bulanıklık, dağınık arka plan).
- `Desktop/ScanWindow.xaml`: Canlı görüntü (ayna görünümü) + bulunan çıkartma işaretleri + 3D yön rehberi + fotoğraf yedeği.
  Analiz arka planda yapılır. Taranan renkler ana ekrana aktarılır; kullanıcı "Kontrol ettim" demeden çözüm oluşturulamaz.

### Tasarım

**Yapı:** Üç aşamalı akış: 1 · Küpü gir → 2 · Kontrol et → 3 · Çöz. Ortada her zaman 3D küp vardır; sağ panel
yalnızca bulunulan aşamanın araçlarını gösterir (`MainViewModel`: `IsInputStage`, `IsReviewStage`, `IsSolveStage`).
Çözerken ekranda yalnızca büyük hamle kartı, talimat ve düğmeler kalır.

**Görsel dil — "küpün kendisi":** `Desktop/Themes/Theme.xaml`
- Sıcak kâğıt zemin (`Controls/PaperBackground.xaml`); küpün siyah gövdesi ve renkleri öne çıkar.
- Renkler küpün altı renginden gelir, her birinin tek anlamı vardır: yeşil = devam, mavi = bilgi,
  turuncu = geri alma, kırmızı = hata, sarı = dikkat. Küpte olmayan renk (mor, camgöbeği) kullanılmaz.
- Hamle rozeti ve çözüm çipleri, döndürülen yüzün merkez renginde siyah kenarlı çıkartmalardır.
- Uygulama BOŞ küple açılır (renksiz, cam gibi kareler). Kamerayla tararken tarama ekranındaki 3D küp canlı dolar:
  kameraya dönük yüz okunan renklerle yarı saydam önizlenir, "Bu yüzü al" deyince renkler kalıcı olur.
  Ayna görünümünde 3D küp de aynalanır (yalnızca çizim; kaydedilen veri etkilenmez).
- Düğmeler dokunsaldır: basınca yüzeyleri aşağı iner. Neon parlama yok; yumuşak gölgeler var.

### Aşama 2 dosyaları

- `Core/Solving/ICubeSolver.cs`: Çözücü arayüzü (Core, hangi algoritmanın kullanıldığını bilmez).
- `Core/Solving/KociembaFaceletConverter.cs`: Bizim model ile Kociemba harf dizisi arasındaki açık dönüştürücü.
- `Core/Solving/SolutionFinder.cs`: Önce doğrular, çözücüye kopya verir, dönen çözümü kendi motorumuzda kontrol eder.
- `Core/Solving/SolutionPlayer.cs`: "Hamleyi göster / Tekrar göster / Hamleyi yaptım / Önceki adım / Başa dön" mantığı.
  Onaylanan adım (`CurrentStep`) ile ekranda görünen durum (`DisplayedState`) ayrı tutulur.
- `Core/Persistence/SessionFile.cs`: JSON kayıt ve yükleme; yüklerken her alan doğrulanır.

## Okumaya nereden başlamalı?

1. **`Core/FaceletGeometry.cs`**: Her karenin 3B konumu ve hamle permütasyonlarının *hesaplanması*. En önemli dosya.
2. **`Core/CubeState.cs`**: 54 karelik durum ve `ApplyMove`.
3. **`Core/CubeValidator.cs`**: Durumun fiziksel olarak mümkün olup olmadığının kontrolü.
4. **`Desktop/ViewModels/MainViewModel.cs`**: Hamle kuyruğu ve 2D/3D senkronizasyonu.
5. **`Desktop/Rendering/CubeRenderer3D.cs`**: 3D model ve animasyon.

## Önemli tasarım kararları

- **Koordinatlar:** X sağa (R), Y yukarı (U), Z öne (F). Parça konumları tamsayıdır (−1, 0, 1).
- **Saat yönü:** Döndürülen yüze dışarıdan doğrudan bakışa göre. Matematikte bu, yüz normali etrafında −90°'dir.
- **Kare sırası:** Kociemba'nın `URFDLB` facelet düzeni. Aşama 2'de çözücüye dönüşüm bu sayede basit olacak.
- **Permütasyonlar elle yazılmadı.** Her karenin (konum, normal) çifti döndürülür, yeni yeri bulunur. Elle yazılmış tek tablo
  (köşe/kenar kareleri, `CubieDefinitions`) testlerde geometriyle çapraz kontrol ediliyor.
- **Tek doğruluk kaynağı:** `CubeState`. 2D açılım ve 3D küp her değişiklikten sonra bu durumdan yeniden boyanıyor.
- **Kayan nokta hatası yok:** 3D animasyon yalnızca geçici bir döndürme uygular. Bitince mantıksal durum güncellenir,
  tüm dönüşümler sıfırlanır ve renkler yeniden boyanır. Parçalar her hamleden sonra tam başlangıç koordinatlarına döner.
- **Çakışan hamleler:** Animasyon sürerken basılan hamleler kuyruğa alınır ve sırayla oynatılır. Renk düzenleme o sırada kapalıdır.
- **Kamera bağımsız:** Kamera (Helix "turntable" modu) yalnızca bakış açısını değiştirir; `CubeState`'e hiç dokunmaz.
  Yüz etiketleri (`F · Ön`, `U · Üst`) hangi yüzün hangisi olduğunu her açıdan gösterir.

## Doğrulama neyi kontrol ediyor?

Boş kare → renk başına 9 kare → farklı merkezler (standart düzen dışıysa uyarı) → her köşe/kenar konumunda gerçekten var olan
bir parça ve parça tekrarı → köşe burulması (yönelim toplamı mod 3) → kenar ters dönmesi (mod 2) → köşe/kenar permütasyon paritesi.

## Yol haritası

- [x] **Aşama 1:** Küp motoru, 3D görüntü, elle renk girişi, doğrulama.
- [x] **Aşama 2:** Kociemba tabanlı çözücü, adım adım takip, JSON kayıt.
- [x] **Aşama 3:** Kamera + fotoğraf yedeği. Gerçekçi yapay görüntülerle uçtan uca doğrulandı;
  **gerçek kamerayla henüz denenmedi.**
- [ ] **Aşama 3 (ilk plan):** Uygulama içinde laptop kamerasıyla canlı renk okuma (ana yöntem). Ekranda 3×3 kılavuz ızgara,
      kararlılık kontrolü, merkez rengine göre sınıflandırma, kullanıcı onayıyla "Bu yüzü al".
      Fotoğraf yükleme (köşe seçimi + perspektif düzeltme) yedek yöntem olarak kalır.
- [ ] **Aşama 4:** Kamera taramasının sağlamlaştırılması (yansıma/bulanıklık tespiti, yeniden çekim isteme).

## Geliştirici aracı

```powershell
CubeGuide.Desktop.exe --snapshot cikti.png [--scramble] [--clear] [--moves "R U R'"]
                      [--solve] [--steps "solve,show,replay,confirm,back,restart,confirm-scan"] [--load dosya.json]
                      [--scan-demo [--scan-faces N]] [--photo-demo]
```
`--photo-demo` bulanık bir fotoğrafı Türkçe karakterli klasöre kaydedip yükler, köşe seçimini sınar (`cikti.png.photo.txt`).
`--scan-demo` gerçek kamera yerine yapay kamerayla tüm tarama akışını sürer ve sonucu `cikti.png.scan.txt`'ye yazar.
İşlemleri normal komutlar (kuyruk + animasyon) üzerinden yürütür, ardından pencerenin görüntüsünü PNG olarak kaydedip kapanır.
Pasif bir komut istenirse `cikti.png.errors.txt` dosyasına yazılır.
