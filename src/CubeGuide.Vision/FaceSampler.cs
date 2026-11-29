using CubeGuide.Core;
using CubeGuide.Core.Scanning;
using OpenCvSharp;

namespace CubeGuide.Vision;

/// <summary>Bir hücrenin (karenin) ölçümü.</summary>
public sealed record CellReading(LabColor Color, CubeColor LiveGuess, double GlareFraction, bool HasGlare);

/// <summary>9 hücrenin ölçümü, hücrelerin görüntüdeki yerleri ve görüntü kalitesi.</summary>
/// <param name="CellCenters">Hücre merkezleri (görüntü pikseli), satır satır.</param>
/// <param name="CellSize">Hücre (çıkartma) kenar uzunluğu, piksel.</param>
/// <param name="AngleDegrees">Yüzün eğikliği.</param>
/// <param name="FromDetection">true: çıkartmalar otomatik bulundu; false: sabit kılavuz ızgara kullanıldı.</param>
public sealed record FaceReading(
    CellReading[] Cells, Point2f[] CellCenters, double CellSize, double AngleDegrees, bool FromDetection,
    double Sharpness, bool IsBlurry, bool HasGlare, bool IsTooDark)
{
    public bool QualityOk => !IsBlurry && !HasGlare && !IsTooDark;

    /// <summary>
    /// Küp aşırı parlak (pozlama fazla): 9 karenin en az 7'si beyaza yakın (açıklık ≥ 90). Bu durumda açık renkler
    /// beyaza kayar ve okunan renkler güvenilmez. Gerçek karelerle ayarlandı: doğru okunan 8 karede en çok 6 kare,
    /// renkleri solmuş 2 karede 8 ve 9 kare bu açıklığın üstündeydi.
    /// </summary>
    public bool IsWashedOut => Cells.Count(c => c.Color.L >= 90) >= 7;

    /// <summary>Bu karede yüz bulunamadı; az önce bulunan yer kullanıldı (bkz. <see cref="FaceSampler.Analyze"/>).</summary>
    public bool IsHeldDetection { get; init; }

    /// <summary>Okumanın yeri, sonraki karelerde "az önce bulunan yer" olarak kullanılmak üzere.</summary>
    public DetectedFace ToDetectedFace() => new(CellCenters, (float)CellSize, (float)AngleDegrees, 9);
    public LabColor[] Colors => Cells.Select(c => c.Color).ToArray();
    public CubeColor[] Guesses => Cells.Select(c => c.LiveGuess).ToArray();

    /// <summary>Kullanıcıya gösterilecek kalite uyarısı; sorun yoksa boş.</summary>
    public string QualityMessage =>
        IsTooDark ? "Görüntü çok karanlık; ışığı artırın veya küpü ışığa çevirin."
        : HasGlare ? "Bazı karelerde parlama/yansıma var; küpü biraz eğin."
        : IsBlurry ? "Görüntü bulanık; küpü sabit tutun."
        : "";
}

/// <summary>
/// Görüntüden 9 çıkartmanın rengini okur.
///
/// Önce <see cref="StickerDetector"/> ile çıkartmalar otomatik aranır; bulunursa her çıkartma kendi
/// yerinden okunur (küp eğik, uzak veya kenarda olabilir). Bulunamazsa ekrandaki sabit kılavuz ızgara
/// kullanılır. Her hücrenin yalnızca İÇ bölgesi okunur (kenar çizgisi ve gölge karışmasın).
/// </summary>
public static class FaceSampler
{
    /// <summary>
    /// Sabit ızgaranın, görüntünün kısa kenarına oranı.
    ///
    /// Neden küçük? 5,7 cm'lik bir küp, tipik bir web kamerasında (dikey görüş açısı ≈ 43°) görüntü yüksekliğinin
    /// %62'sini kaplamak için ≈ 11 cm'ye kadar yaklaştırılmalıdır. Çoğu laptop kamerası bu kadar yakına netleme
    /// yapamaz (bir kısmı sabit odaklıdır): görüntü bulanıklaşır, otomatik odak "avlanır". %40 ≈ 18-20 cm'dir;
    /// kameraların çoğu burada nettir ve 720p'de bir çıkartma yine ≈ 90 piksel olur.
    /// </summary>
    public const double GridFraction = 0.40;

    /// <summary>Yüz, görüntü yüksekliğinin bu oranından büyükse küp kameraya fazla yakındır (netleme zorlaşır).</summary>
    public const double TooCloseFraction = 0.62;

    /// <summary>Hücrenin okunan iç bölgesinin oranı.</summary>
    public const double InnerFraction = 0.5;

    /// <summary>
    /// Netlik bunun altındaysa görüntü bulanık sayılır. Yapay sahnelerde ölçüldü: keskin ≈ 17-25,
    /// σ=3 bulanık ≈ 9-14, σ=5 ≈ 7-10, σ=9 ≈ 5-7. Gerçek kameralar daha yumuşak olduğundan eşik hoşgörülüdür:
    /// yalnızca belirgin bulanıklık engellenir (hareket bulanıklığını ayrıca sabitlik kontrolü yakalar).
    /// </summary>
    public const double BlurThreshold = 10;

    /// <summary>Renkli bir çıkartmada parlama piksellerinin oranı bunu aşarsa yansıma var sayılır.</summary>
    public const double GlareThreshold = 0.25;

    /// <summary>Görüntünün ortasındaki sabit kare ızgara alanı (piksel).</summary>
    public static Rect GridRect(int width, int height)
    {
        int side = (int)(Math.Min(width, height) * GridFraction);
        return new Rect((width - side) / 2, (height - side) / 2, side, side);
    }

    /// <summary>
    /// Kamera karesi: önce otomatik algılama; olmazsa <paramref name="recentDetection"/> (az önce bulunan yer),
    /// o da yoksa sabit ızgara.
    ///
    /// Neden "az önce bulunan yer"? Gerçek kamerada algılama arada bir kare kaçırır (otomatik odak, parmak, yansıma).
    /// O karede sabit ızgaraya atlamak işaretleri zıplatır ve sabitlik sayacını bozar. Kısa bir süre (çağıran
    /// belirler) son bilinen yerden okumak, küp yerinde durduğu sürece aynı renkleri verir; küp hareket ettiyse
    /// renkler değişir ve sabitlik zaten sıfırlanır.
    /// </summary>
    public static FaceReading Analyze(Mat frame, DetectedFace? recentDetection = null)
    {
        using Mat bgr = EnsureBgr(frame);
        // Sis düzeltmesi YALNIZCA küpü BULMAK için kullanılır; renkler her zaman ham görüntüden okunur.
        // Neden? Düzeltmenin gücü karenin geri kalanına bağlıdır (en koyu piksellere). Arka plan değişince aynı
        // çıkartma farklı renk okunur; açık (pastel) renklerde beyaz turuncuya, pembe şeftaliye kayabiliyordu.
        // Altı yüz birbirleriyle karşılaştırıldığı için her yüz AYNI şekilde ölçülmelidir (gerçek karelerle bulundu).
        using Mat enhanced = bgr.Clone();
        RemoveHaze(enhanced);
        // Önce parça parça arama (klasik, siyah çerçeveli küplerde hızlı ve kesin); bulamazsa ızgara şablonu
        // (çıkartmasız / açık renkli küpler). Şablon, az önce bulunan yerin çevresinden aramaya başlar.
        DetectedFace? fresh = StickerDetector.Detect(enhanced) ?? GridFitDetector.Detect(enhanced, recentDetection);
        if ((fresh ?? recentDetection) is { } detected)
            return Read(bgr, detected.Centers, detected.CellSize, detected.AngleDegrees, fromDetection: true)
                with { IsHeldDetection = fresh is null };

        Rect grid = GridRect(bgr.Width, bgr.Height);
        float cell = grid.Width / 3f;
        var centers = new Point2f[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                centers[r * 3 + c] = new Point2f(grid.X + (c + 0.5f) * cell, grid.Y + (r + 0.5f) * cell);
        return Read(bgr, centers, cell * 0.86, 0, fromDetection: false);
    }

    /// <summary>
    /// Fotoğrafta kullanıcının seçtiği dört köşe (sol üst, sağ üst, sağ alt, sol alt) ile yüzü okur:
    /// perspektif düzeltilip 600×600 kareye açılır, sonra 3×3 ızgaradan örneklenir.
    /// </summary>
    public static FaceReading AnalyzeQuad(Mat image, Point2f[] corners)
    {
        if (corners.Length != 4) throw new ArgumentException("Dört köşe gerekli.", nameof(corners));
        using Mat bgr = EnsureBgr(image); // renkler ham görüntüden (bkz. Analyze)
        const int size = 600;
        Point2f[] target = [new(0, 0), new(size, 0), new(size, size), new(0, size)];
        using Mat transform = Cv2.GetPerspectiveTransform(corners, target);
        using var warped = new Mat();
        Cv2.WarpPerspective(bgr, warped, transform, new Size(size, size));

        float cell = size / 3f;
        var centers = new Point2f[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                centers[r * 3 + c] = new Point2f((c + 0.5f) * cell, (r + 0.5f) * cell);
        var reading = Read(warped, centers, cell * 0.86, 0, fromDetection: false);
        // Fotoğraf sabit olduğu için bulanıklık ölçüsü anlamlı değil; yalnızca parlama/karanlık uyarıları kalır.
        return reading with { IsBlurry = false };
    }

    private static FaceReading Read(Mat bgr, Point2f[] centers, double cellSize, double angle, bool fromDetection)
    {
        var cells = new CellReading[9];
        int inner = Math.Max(4, (int)(cellSize * InnerFraction));
        for (int i = 0; i < 9; i++)
        {
            var roi = new Rect((int)(centers[i].X - inner / 2.0), (int)(centers[i].Y - inner / 2.0), inner, inner);
            roi = roi.Intersect(new Rect(0, 0, bgr.Width, bgr.Height));
            if (roi.Width < 3 || roi.Height < 3)
            {
                cells[i] = new CellReading(new LabColor(0, 0, 0), CubeColor.None, 0, false);
                continue;
            }
            using var cell = new Mat(bgr, roi);
            // Çıkartmanın daha geniş bölgesi (kenar halkası dahil): iç bölge tamamen parlamaysa gerçek rengi buradan okunur.
            int outer = Math.Max(inner + 2, (int)(cellSize * 0.85));
            var outerRoi = new Rect((int)(centers[i].X - outer / 2.0), (int)(centers[i].Y - outer / 2.0), outer, outer)
                .Intersect(new Rect(0, 0, bgr.Width, bgr.Height));
            using var surrounding = new Mat(bgr, outerRoi);
            cells[i] = ReadCell(cell, surrounding);
        }

        double sharpness = MeasureSharpness(bgr, centers, cellSize);
        return new FaceReading(
            cells, centers, cellSize, angle, fromDetection,
            sharpness,
            IsBlurry: sharpness < BlurThreshold,
            HasGlare: cells.Any(x => x.HasGlare),
            IsTooDark: cells.Count(x => x.Color.L < 15) >= 3);
    }

    /// <summary>
    /// Hücrenin rengi: parlama pikselleri atılır, kalanların her Lab kanalında ORTANCA değeri alınır.
    /// Ortanca (median), ortalamanın aksine tek tük parlak/karanlık pikselden etkilenmez.
    ///
    /// Parlama kuralı: Doymuş (çok parlak, renksiz) pikseller, çıkartmanın GERİ KALANI renkliyse yansımadır.
    /// İç bölgenin tamamı doymuşsa kenar halkasına bakılır: halka renkliyse parlama çıkartmayı örtmüştür;
    /// halka da beyazsa bu güçlü ışıktaki beyaz bir çıkartmadır (çekimi engellememeli).
    /// </summary>
    private static CellReading ReadCell(Mat innerCell, Mat surrounding)
    {
        var (innerColor, innerSaturated, innerTotal) = MedianLab(innerCell);
        double glareFraction = (double)innerSaturated / Math.Max(1, innerTotal);

        if (innerColor is null || innerTotal - innerSaturated < innerTotal * 0.15)
        {
            // İç bölge neredeyse tamamen doymuş (kamera 255'e kesmiş). Gerçek renk, parçanın kesilmemiş KENAR
            // bölgesinden okunur. DİKKAT: Önceden halka "az renkli" ise sabit beyaz (97,0,0) yazılıyordu; açık renkli
            // (pastel) küplerde turuncu/pembe merkez böylece BEYAZ kaydediliyordu ve tüm sınıflandırma bozuluyordu.
            var (ringColor, _, _) = MedianLab(surrounding);
            if (ringColor is { } ring && ring.L > 15)
            {
                bool coloredRing = ring.RelativeChroma >= ScanColorClassifier.WhiteChromaLimit;
                return new CellReading(ring, ScanColorClassifier.GuessLive(ring), glareFraction, HasGlare: coloredRing);
            }
            return new CellReading(new LabColor(97, 0, 0), CubeColor.White, glareFraction, HasGlare: false);
        }

        LabColor color = innerColor.Value;
        bool isChromatic = color.RelativeChroma >= ScanColorClassifier.WhiteChromaLimit;
        bool hasGlare = isChromatic && glareFraction > GlareThreshold;
        return new CellReading(color, ScanColorClassifier.GuessLive(color), glareFraction, hasGlare);
    }

    /// <summary>Doymuş-beyaz pikseller hariç tutularak her Lab kanalının ortancası.</summary>
    private static (LabColor? Color, int Saturated, int Total) MedianLab(Mat bgrRegion)
    {
        using var continuous = bgrRegion.Clone();
        using var hsv = new Mat();
        Cv2.CvtColor(continuous, hsv, ColorConversionCodes.BGR2HSV);
        using var asFloat = new Mat();
        continuous.ConvertTo(asFloat, MatType.CV_32FC3, 1.0 / 255);
        using var lab = new Mat();
        Cv2.CvtColor(asFloat, lab, ColorConversionCodes.BGR2Lab); // float giriş → L 0..100, a/b gerçek değer

        hsv.GetArray(out Vec3b[] hsvPixels);
        lab.GetArray(out Vec3f[] labPixels);

        var ls = new List<float>(labPixels.Length);
        var as_ = new List<float>(labPixels.Length);
        var bs = new List<float>(labPixels.Length);
        int saturated = 0;
        for (int i = 0; i < labPixels.Length; i++)
        {
            bool saturatedWhite = hsvPixels[i].Item2 >= 245 && hsvPixels[i].Item1 < 30;
            if (saturatedWhite) { saturated++; continue; }
            ls.Add(labPixels[i].Item0);
            as_.Add(labPixels[i].Item1);
            bs.Add(labPixels[i].Item2);
        }
        LabColor? color = ls.Count == 0 ? null : new LabColor(Median(ls), Median(as_), Median(bs));
        return (color, saturated, labPixels.Length);
    }

    /// <summary>
    /// Netlik ölçüsü: kenarların DİKLİĞİ. Keskin bir kenarda parlaklık birkaç pikselde değişir (eğim büyük),
    /// bulanık kenarda yavaş değişir. Hesap:
    ///   1. Yüz bölgesi 300×300'e ölçeklenir (çözünürlük ve uzaklıktan bağımsızlık).
    ///   2. Hafif yumuşatma: kamera gürültüsü bastırılır (yoksa gürültü "keskin" görünür).
    ///   3. Sobel ile eğim büyüklüğü; en güçlü kenarların (%98'lik dilim) eğimi alınır.
    ///   4. Görüntünün kontrastına (parlak %95 − karanlık %5) bölünür: karanlık ortamda da aynı ölçek.
    /// Sonuç kabaca "kenar genişliğinin tersi"dir (×100).
    /// </summary>
    private static double MeasureSharpness(Mat bgr, Point2f[] centers, double cellSize)
    {
        float minX = centers.Min(p => p.X), maxX = centers.Max(p => p.X);
        float minY = centers.Min(p => p.Y), maxY = centers.Max(p => p.Y);
        int pad = (int)(cellSize * 0.6);
        var area = new Rect((int)minX - pad, (int)minY - pad, (int)(maxX - minX) + 2 * pad, (int)(maxY - minY) + 2 * pad)
            .Intersect(new Rect(0, 0, bgr.Width, bgr.Height));
        if (area.Width < 10 || area.Height < 10) return 0;

        using var region = new Mat(bgr, area);
        using var small = new Mat();
        Cv2.Resize(region, small, new Size(300, 300), interpolation: InterpolationFlags.Area);
        using var gray = new Mat();
        Cv2.CvtColor(small, gray, ColorConversionCodes.BGR2GRAY);
        Cv2.GaussianBlur(gray, gray, new Size(5, 5), 1.2);

        using var gx = new Mat();
        using var gy = new Mat();
        Cv2.Sobel(gray, gx, MatType.CV_32F, 1, 0);
        Cv2.Sobel(gray, gy, MatType.CV_32F, 0, 1);
        using var magnitude = new Mat();
        Cv2.Magnitude(gx, gy, magnitude);

        // Dilimler havuzdan alınan tek bir tamponda sıralanarak bulunur. Önceden her karede ≈ 2 MB geçici dizi
        // oluşuyordu; bu büyük nesne yığınına düşüp neredeyse her analizde TAM çöp toplamayı tetikliyordu
        // (tüm uygulama, arayüz dahil, kısa süre durur → kamera açıkken donma hissi).
        float[] buffer = System.Buffers.ArrayPool<float>.Shared.Rent(300 * 300);
        try
        {
            Span<float> values = buffer.AsSpan(0, magnitude.Rows * magnitude.Cols);
            magnitude.AsSpan<float>().CopyTo(values);
            values.Sort();
            double strongEdge = PercentileOfSorted(values, 0.98);

            ReadOnlySpan<byte> intensities = gray.AsSpan<byte>();
            values = buffer.AsSpan(0, intensities.Length);
            for (int i = 0; i < intensities.Length; i++) values[i] = intensities[i];
            values.Sort();
            double contrast = PercentileOfSorted(values, 0.95) - PercentileOfSorted(values, 0.05);
            if (contrast < 15) return 0; // neredeyse düz görüntü: kenar yok
            return 100 * strongEdge / (8 * contrast); // Sobel 3×3 eğimi 8 ile ölçeklenmiştir
        }
        finally
        {
            System.Buffers.ArrayPool<float>.Shared.Return(buffer);
        }
    }

    private static double PercentileOfSorted(ReadOnlySpan<float> sorted, double fraction) =>
        sorted[(int)Math.Clamp(fraction * (sorted.Length - 1), 0, sorted.Length - 1)];

    /// <summary>Görüntünün en koyu kısmı bundan açıksa "sisli" sayılır ve düzeltilir.</summary>
    public const int HazeBlackLevel = 30;

    /// <summary>
    /// Sis/perde düzeltmesi. Arkadan gelen ışık (pencere) veya kirli mercek, görüntünün HER pikseline aynı açık
    /// griyi ekler: Görüntü = (1−h)·Gerçek + h·Perde. Sonuç: hiçbir yer gerçekten koyu değildir, renkler solar
    /// (doygunluk düşer; renkli kareler beyaz sanılır), kenarlar zayıflar (küp bulunamaz).
    ///
    /// Düzeltme: görüntünün en koyu kısımlarının (%1'lik dilim) seviyesi perdenin ölçüsüdür. Bu seviye her
    /// pikselden çıkarılır ve aralık yeniden 0-255'e gerilir. Sis yoksa (en koyu kısım zaten koyuysa) dokunulmaz.
    /// Çıkarılan değer tüm kanallarda aynıdır: renk dengesi bozulmaz, yalnızca perde kalkar.
    /// </summary>
    public static void RemoveHaze(Mat bgr)
    {
        using var darkest = new Mat();
        Mat[] channels = Cv2.Split(bgr);
        try
        {
            Cv2.Min(channels[0], channels[1], darkest);
            Cv2.Min(darkest, channels[2], darkest);
        }
        finally
        {
            foreach (var c in channels) c.Dispose();
        }

        using var hist = new Mat();
        Cv2.CalcHist([darkest], [0], null, hist, 1, [256], [new Rangef(0, 256)]);
        double total = darkest.Rows * darkest.Cols, sum = 0;
        int black = 0;
        for (int i = 0; i < 256; i++)
        {
            sum += hist.At<float>(i);
            if (sum >= total * 0.01) { black = i; break; }
        }
        if (black <= HazeBlackLevel) return;

        // Hafif bir koyu pay bırakılır (gerçek siyah 0 değil, ≈ 15): aşırı düzeltme gürültüyü büyütmesin.
        double offset = black - 15;
        double gain = 255.0 / (255.0 - offset);
        bgr.ConvertTo(bgr, -1, gain, -offset * gain);
    }

    /// <summary>Bazı kameralar 4 kanallı (BGRA) veya gri kare verir; hepsini 3 kanallı BGR'ye çevirir.</summary>
    public static Mat EnsureBgr(Mat frame)
    {
        var bgr = new Mat();
        switch (frame.Channels())
        {
            case 4: Cv2.CvtColor(frame, bgr, ColorConversionCodes.BGRA2BGR); break;
            case 1: Cv2.CvtColor(frame, bgr, ColorConversionCodes.GRAY2BGR); break;
            default: frame.CopyTo(bgr); break;
        }
        return bgr;
    }

    /// <summary>
    /// Dosyadan görüntü okur. Cv2.ImRead Windows'ta Türkçe karakterli yollarda (ör. "Masaüstü") başarısız
    /// olabildiği için dosya bayt olarak okunup bellekte çözülür.
    /// </summary>
    public static Mat? LoadImage(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        var image = Cv2.ImDecode(bytes, ImreadModes.Color);
        if (image.Empty())
        {
            image.Dispose();
            return null;
        }
        return image;
    }

    private static double Median(List<float> values)
    {
        values.Sort();
        int n = values.Count;
        return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2.0;
    }
}
