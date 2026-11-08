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
    /// <summary>Sabit ızgaranın, görüntünün kısa kenarına oranı.</summary>
    public const double GridFraction = 0.62;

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

    /// <summary>Kamera karesi: önce otomatik algılama, olmazsa sabit ızgara.</summary>
    public static FaceReading Analyze(Mat frame)
    {
        using Mat bgr = EnsureBgr(frame);
        DetectedFace? detected = StickerDetector.Detect(bgr);
        if (detected is not null)
            return Read(bgr, detected.Centers, detected.CellSize, detected.AngleDegrees, fromDetection: true);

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
        using Mat bgr = EnsureBgr(image);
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
            // İç bölge neredeyse tamamen doymuş: halkanın rengi karar verir.
            var (ringColor, _, _) = MedianLab(surrounding);
            if (ringColor is { } ring && ring.RelativeChroma >= ScanColorClassifier.WhiteChromaLimit && ring.L > 15)
                return new CellReading(ring, ScanColorClassifier.GuessLive(ring), glareFraction, HasGlare: true);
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

        magnitude.GetArray(out float[] gradients);
        gray.GetArray(out byte[] intensities);
        double strongEdge = Percentile(gradients, 0.98);
        double contrast = Percentile(intensities.Select(b => (float)b).ToArray(), 0.95)
                        - Percentile(intensities.Select(b => (float)b).ToArray(), 0.05);
        if (contrast < 15) return 0; // neredeyse düz görüntü: kenar yok
        return 100 * strongEdge / (8 * contrast); // Sobel 3×3 eğimi 8 ile ölçeklenmiştir
    }

    private static double Percentile(float[] values, double fraction)
    {
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        return sorted[(int)Math.Clamp(fraction * (sorted.Length - 1), 0, sorted.Length - 1)];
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
