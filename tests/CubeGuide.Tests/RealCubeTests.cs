using CubeGuide.Core;
using CubeGuide.Core.Scanning;
using CubeGuide.Vision;
using Xunit.Abstractions;

namespace CubeGuide.Tests;

/// <summary>
/// GERÇEK kamera senaryosu: kullanıcının kendi küpünün 6 yüzü, kendi web kamerasından (2026-11-09).
///
/// Neden önemli? Algılama ve renk okuma önce yalnızca yapay görüntülerle geliştirilmişti; testler geçiyordu ama
/// kullanıcının gerçek küpünde hiçbir şey çalışmıyordu. Bu küp yapay sahnelerde olmayan üç zorluğu birlikte taşır:
///  - çıkartmasız: parçalar arası siyah çerçeve yok, yalnızca ince ve yüz kenarına varmadan solan çizgiler,
///  - açık (pastel) renkler: pembe(kırmızı), şeftali(turuncu), nane(yeşil); beyazı bile hafif lila,
///  - parlak ışıkta bazı parça ortaları kamerada 255'e kesiliyor.
///
/// Görüntüler gizlilik için küpün çevresine kırpıldı, küp dışı pikselleştirildi. Yüzlerin hangi yönde tutulduğu
/// bilinmiyor; bu yüzden "doğru yön birleşimi" araması da sınanır (uygulamanın yaptığı gibi).
/// </summary>
public class RealCubeTests(ITestOutputHelper output)
{
    private static readonly Face[] Faces = [Face.U, Face.R, Face.F, Face.D, Face.L, Face.B];

    private static FaceReading Read(Face face)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "RealCube", $"{face}.png");
        using var image = FaceSampler.LoadImage(path) ?? throw new FileNotFoundException(path);
        return FaceSampler.Analyze(image);
    }

    [Theory]
    [InlineData(Face.U)]
    [InlineData(Face.R)]
    [InlineData(Face.F)]
    [InlineData(Face.D)]
    [InlineData(Face.L)]
    [InlineData(Face.B)]
    public void StickerlessPastelFace_IsFound(Face face)
    {
        var reading = Read(face);
        Assert.True(reading.FromDetection, $"{face}: küp bulunamadı (sabit çerçeveye düşüldü)");
        Assert.All(reading.Guesses, g => Assert.NotEqual(CubeColor.None, g));
    }

    [Fact]
    public void SaturatedCenter_IsReadFromPieceEdge_NotForcedToWhite()
    {
        // Şeftali (turuncu) merkezin ortası kamerada kesiliyordu ve sabit beyaz (97,0,0) yazılıyordu.
        LabColor center = Read(Face.L).Colors[4];
        Assert.True(center.A > 6, $"turuncu merkez kırmızı-yeşil ekseninde nötr okundu: {center}");
        Assert.NotEqual(new LabColor(97, 0, 0), center);
    }

    /// <summary>
    /// Altı yüzün hepsi aynı fiziksel küpten. Tek bir parça bile yanlış okunursa hiçbir yön birleşiminde geçerli
    /// küp çıkmaz; bu yüzden bu test 54 karenin hepsinin doğru okunduğunu sınar.
    /// </summary>
    [Fact]
    public void AllSixFaces_ProduceTheUsersValidCube()
    {
        var session = new ScanSession();
        foreach (var face in Faces)
        {
            int step = ScanSession.Steps.ToList().FindIndex(s => s.Face == face);
            session.Capture(step, Read(face).Colors);
        }

        ScanResult result = session.Classify(); // uygulamanın yaptığı: sınıflandır + otomatik yön düzeltme
        var validation = CubeValidator.Validate(result.Cube);
        foreach (var face in FaceInfo.All)
            output.WriteLine($"{face}: " + string.Join(" ", Enumerable.Range(0, 9).Select(i => result.Cube[(int)face * 9 + i].ToString()[..2])));
        output.WriteLine(string.Join("\n", result.Notes));
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));

        // Merkezler standart düzende adlandırılmalı (pastel olsa da): U beyaz, R kırmızı, F yeşil, D sarı, L turuncu, B mavi.
        foreach (var face in FaceInfo.All)
            Assert.Equal(CubeState.StandardCenterColor(face), result.Cube[(int)face * 9 + 4]);
    }

    /// <summary>
    /// Uygulama küpü kullanıcının küpünün GERÇEK tonlarıyla çizer. Bu küpte "kırmızı" açık pembe, "turuncu"
    /// şeftali, beyaz hafif lila: standart canlı renkler değil, kameranın ölçtüğü tonlar kaydedilmeli.
    /// </summary>
    [Fact]
    public void Shades_AreTheUsersPastelColors_NotStandardOnes()
    {
        var session = new ScanSession();
        foreach (var face in Faces)
            session.Capture(ScanSession.Steps.ToList().FindIndex(s => s.Face == face), Read(face).Colors);
        var shades = session.Classify().Shades;

        Assert.Equal(6, shades.Count);
        foreach (var (color, lab) in shades)
        {
            var (r, g, b) = lab.ToRgb();
            output.WriteLine($"{color}: Lab {lab.L:0},{lab.A:0},{lab.B:0} → RGB {r},{g},{b}");
            // Hepsi açık (pastel): standart küpün koyu kırmızı/mavi/yeşili değil.
            Assert.True(lab.L > 65, $"{color} beklenenden koyu: L={lab.L:0}");
        }
        // Pembe (kırmızı) ile şeftali (turuncu) ayrı tonlar: pembe mavimsi, şeftali sarımsı.
        Assert.True(shades[CubeColor.Red].B < shades[CubeColor.Orange].B - 8,
            $"pembe {shades[CubeColor.Red]} / şeftali {shades[CubeColor.Orange]}");
        Assert.True(shades[CubeColor.Red].RelativeChroma < 30, "kırmızı standart canlı kırmızı gibi ölçülmüş");
    }

    // ------------------------------------------------------------------ Akşam: karanlık oda, ekran ışığı

    private static FaceReading ReadFile(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "RealCube", $"{name}.png");
        using var image = FaceSampler.LoadImage(path) ?? throw new FileNotFoundException(path);
        return FaceSampler.Analyze(image);
    }

    /// <summary>
    /// Karanlık odada küp ekran ışığıyla aydınlanıyor; kamera odaya göre pozladığı için küp aşırı parlak. Küp yine de
    /// bulunmalı (yakın tutulmuş, görüntünün yarısı kadar büyük).
    ///
    /// "Evening-Washed2" bilerek YOK: o karede renkler neredeyse tamamen beyaza kaymış, parça çizgileri de silik;
    /// tam karede küp kıl payı bulunuyor, kırpılmış hâlinde bulunamıyor. O kare için asıl beklenti, "solmuş" diye
    /// tanınması (pozlama düşürülür, kullanıcı uyarılır): bkz. <see cref="WashedOutFrames_AreRecognized"/>.
    /// </summary>
    [Theory]
    [InlineData("Evening-Washed1")]
    [InlineData("Evening-Ok1")]
    [InlineData("Evening-Ok2")]
    public void EveningFrames_CubeIsFound(string name) =>
        Assert.True(ReadFile(name).FromDetection, $"{name}: küp bulunamadı");

    /// <summary>
    /// Renkleri solmuş (aşırı pozlanmış) kareler tanınmalı ki uygulama pozlamayı düşürsün ve kullanıcıyı uyarsın;
    /// doğru okunan kareler ise yanlışlıkla "solmuş" sayılmamalı.
    /// </summary>
    [Theory]
    [InlineData("Evening-Washed1", true)]
    [InlineData("Evening-Washed2", true)]
    [InlineData("Evening-Ok1", false)]
    [InlineData("Evening-Ok2", false)]
    [InlineData("U", false)]
    [InlineData("R", false)]
    [InlineData("F", false)]
    [InlineData("D", false)]
    [InlineData("L", false)]
    [InlineData("B", false)]
    public void WashedOutFrames_AreRecognized(string name, bool washed)
    {
        var reading = ReadFile(name);
        output.WriteLine($"{name}: açıklık ≥ 90 olan kare {reading.Colors.Count(c => c.L >= 90)}/9");
        Assert.Equal(washed, reading.IsWashedOut);
    }

    /// <summary>
    /// İyi pozlanmış akşam karelerinde her kare doğru renge en yakın olmalı (referans: kullanıcının küpünün
    /// sabah taramasından çıkan tonları). Doğru renkler fotoğraflardan gözle okundu.
    /// </summary>
    [Theory]
    [InlineData("Evening-Ok1", "Bl Or Bl Gr Gr Ye Re Wh Wh")]
    [InlineData("Evening-Ok2", "Wh Ye Bl Gr Wh Wh Re Re Ye")]
    public void WellExposedEveningFrames_ReadCorrectColors(string name, string expected)
    {
        var session = new ScanSession();
        foreach (var face in Faces)
            session.Capture(ScanSession.Steps.ToList().FindIndex(s => s.Face == face), Read(face).Colors);
        var shades = session.Classify().Shades;

        var reading = ReadFile(name);
        string[] want = expected.Split(' ');
        var got = reading.Colors.Select(c => shades.MinBy(s => c.ChromaticDistanceTo(s.Value)).Key.ToString()[..2]).ToArray();
        output.WriteLine($"{name}: beklenen {expected} | okunan {string.Join(" ", got)}");
        Assert.Equal(want, got);
    }

    /// <summary>Gerçek kareler hızlı analiz edilmeli (canlı kamerada saniyede birkaç kez çalışır).</summary>
    [Fact]
    public void Analysis_IsFastEnough()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "RealCube", "U.png");
        using var image = FaceSampler.LoadImage(path)!;
        FaceSampler.Analyze(image); // ısınma (JIT)
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 3; i++) FaceSampler.Analyze(image);
        double ms = watch.ElapsedMilliseconds / 3.0;
        output.WriteLine($"Ortalama analiz: {ms:0} ms");
        Assert.True(ms < 1500, $"analiz {ms:0} ms sürdü");
    }
}
