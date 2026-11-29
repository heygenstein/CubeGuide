using OpenCvSharp;

namespace CubeGuide.Vision;

/// <summary>
/// İkinci algılayıcı: 3×3 ızgara ŞABLONUNU görüntü üzerinde kaydırarak yüzü bulur.
///
/// Neden gerekli? <see cref="StickerDetector"/> her çıkartmayı ayrı bir KAPALI kare olarak arar. Çıkartmasız
/// (özellikle açık renkli/pastel) küplerde parçalar arası çizgi incedir ve yuvarlak köşeler yüzünden yüzün dış
/// kenarına varmadan solar; parçalar birbirine "sızar", kapalı kare oluşmaz. Gerçek kamera karelerinde
/// 9 parçanın ancak 0-3'ü bulunabiliyordu.
///
/// Bu yöntem tek tek parçaya güvenmez; TÜM çizgilerin kanıtını toplar. Bir yerleşim (merkez, kenar, açı) için:
///   puan = iç çizgiler (2 dikey + 2 yatay) üzerindeki kenar yoğunluğu
///        + ½ · dış kenar üzerindeki kenar yoğunluğu
///        − parçaların İÇİNDEKİ kenar yoğunluğu (parça içi düz olmalı).
/// Düz bir duvarın iç çizgisi yoktur; saç gibi her yeri kenarlı bir dokunun da içi düz değildir: ikisi de düşük puan alır.
///
/// Arama kabadan inceye: önce seyrek bir ızgarada tüm yerleşimler puanlanır, sonra en iyilerin çevresi sıklaştırılır.
/// </summary>
public static class GridFitDetector
{
    private const int WorkWidth = 640;

    /// <summary>Kabul eşiği: iç çizgiler ile parça içi arasındaki yoğunluk farkı (0..1). Gerçek karelerle ayarlandı.</summary>
    public const double AcceptScore = 0.30;

    /// <param name="previous">Önceki karede bulunan yüz (varsa): önce onun çevresine bakılır, bulunamazsa tüm görüntü aranır.</param>
    public static DetectedFace? Detect(Mat bgr, DetectedFace? previous = null) => DetectWithScore(bgr, previous).Face;

    internal static (DetectedFace? Face, double Score) DetectWithScore(Mat bgr, DetectedFace? previous = null)
    {
        double scale = bgr.Width > WorkWidth ? (double)WorkWidth / bgr.Width : 1.0;
        using var small = new Mat();
        if (scale < 1) Cv2.Resize(bgr, small, new Size(), scale, scale, InterpolationFlags.Area);
        else bgr.CopyTo(small);

        using var map = EvidenceMap.From(small);
        (Pose Pose, double Score) best = (default, double.MinValue);
        if (previous is not null)
        {
            // Önceki yüzün yeri çalışma ölçeğine çevrilir: merkez = orta hücre, kenar = 3 hücre.
            var middle = previous.Centers[4];
            var hint = new Pose(middle.X * scale, middle.Y * scale, previous.CellSize / 0.86 * 3 * scale, previous.AngleDegrees);
            best = Track(map, hint);
        }
        if (best.Score < AcceptScore) best = Search(map);
        if (best.Score < AcceptScore) return (null, best.Score);

        float inverse = (float)(1 / scale);
        var centers = new Point2f[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                var p = best.Pose.At(c + 0.5, r + 0.5);
                centers[r * 3 + c] = new Point2f((float)p.X * inverse, (float)p.Y * inverse);
            }
        // Okunan iç bölge hücre boyunun yarısı kadar olduğundan, parça kenarına taşmaması için biraz küçük verilir.
        float cellSize = (float)(best.Pose.Side / 3 * 0.86) * inverse;
        return (new DetectedFace(centers, cellSize, (float)best.Pose.AngleDegrees, 9), best.Score);
    }

    // ------------------------------------------------------------------ yerleşim

    internal readonly record struct Pose(double CenterX, double CenterY, double Side, double AngleDegrees)
    {
        /// <summary>Izgara koordinatı (0..3, 0..3) → görüntü pikseli.</summary>
        public Point2d At(double gx, double gy)
        {
            double t = AngleDegrees * Math.PI / 180, cell = Side / 3;
            double ux = Math.Cos(t), uy = Math.Sin(t);
            double dx = (gx - 1.5) * cell, dy = (gy - 1.5) * cell;
            return new Point2d(CenterX + dx * ux - dy * uy, CenterY + dx * uy + dy * ux);
        }
    }

    internal static (Pose Pose, double Score) Search(EvidenceMap map)
    {
        // 1) Kaba arama. Yüz kenarı: görüntü yüksekliğinin %18'i ile %70'i arası.
        // (Yarı çözünürlükte aramak denendi: ince çizgiler kayboluyor, gerçek karelerde yüz kaçıyordu.)
        int w = map.Width, h = map.Height;
        var candidates = new List<(Pose Pose, double Score)>();
        double[] angles = [-12, 0, 12];
        for (double side = h * 0.18; side <= h * 0.70; side *= 1.08)
        {
            int step = Math.Max(3, (int)(side / 14));
            for (double cy = side / 2; cy <= h - side / 2; cy += step)
                for (double cx = side / 2; cx <= w - side / 2; cx += step)
                    foreach (double angle in angles)
                    {
                        var pose = new Pose(cx, cy, side, angle);
                        double score = Score(map, pose);
                        if (score > 0.12) candidates.Add((pose, score));
                    }
        }
        if (candidates.Count == 0) return (default, 0);

        // 2) En iyi birkaç yerleşimin çevresinde ince arama (birbirine çok yakın olanlar tek sayılır).
        var seeds = new List<(Pose Pose, double Score)>();
        foreach (var c in candidates.OrderByDescending(c => c.Score))
        {
            if (seeds.Any(s => Math.Abs(s.Pose.CenterX - c.Pose.CenterX) < c.Pose.Side / 4 &&
                               Math.Abs(s.Pose.CenterY - c.Pose.CenterY) < c.Pose.Side / 4)) continue;
            seeds.Add(c);
            if (seeds.Count == 6) break;
        }

        (Pose Pose, double Score) best = (default, double.MinValue);
        foreach (var seed in seeds)
        {
            var refined = Refine(map, seed.Pose, rounds: 3, firstMove: seed.Pose.Side / 12);
            if (refined.Score > best.Score) best = refined;
        }
        return best;
    }

    /// <summary>
    /// Takip: küp bir önceki karede bulunduysa yalnızca o yerin ÇEVRESİ aranır (birkaç milisaniye).
    /// El hareketiyle küp kareler arasında hücrenin yarısı kadar kayabilir; ilk adım buna göre geniştir.
    /// </summary>
    internal static (Pose Pose, double Score) Track(EvidenceMap map, Pose previous) =>
        Refine(map, previous, rounds: 4, firstMove: previous.Side / 6);

    /// <summary>Yerel iyileştirme: konum, boyut ve açıda küçük adımlarla en iyi puana tırmanır; adımlar her turda küçülür.</summary>
    private static (Pose Pose, double Score) Refine(EvidenceMap map, Pose start, int rounds, double firstMove)
    {
        var current = (Pose: start, Score: Score(map, start));
        for (int round = 0; round < rounds; round++)
        {
            double move = firstMove / (round + 1);
            double angleStep = 4.0 / (round + 1);
            var improved = current;
            foreach (double dx in new[] { -move, 0, move })
            foreach (double dy in new[] { -move, 0, move })
            foreach (double ds in new[] { 0.95, 1.0, 1.05 })
            foreach (double da in new[] { -angleStep, 0, angleStep })
            {
                var p = current.Pose;
                var pose = new Pose(p.CenterX + dx, p.CenterY + dy, p.Side * ds, p.AngleDegrees + da);
                double score = Score(map, pose);
                if (score > improved.Score) improved = (pose, score);
            }
            current = improved;
        }
        return current;
    }

    /// <summary>
    /// Bir yerleşimin puanı. Çizgi uçları (dış kenara yakın %10) örneklenmez: çıkartmasız küpte çizgi orada solar.
    /// </summary>
    /// <summary>Puanın bileşenleri (tanı ve ayar için).</summary>
    internal readonly record struct ScoreParts(
        double SeamMean, double SeamWeakest, double BorderMean, double BorderWeakestSide,
        double InsideBest7, double InsideAll9, double InsideWorstCell)
    {
        public override string ToString() =>
            $"çizgi {SeamMean:0.00}/zayıf {SeamWeakest:0.00} | kenar {BorderMean:0.00}/zayıf yan {BorderWeakestSide:0.00} | " +
            $"iç 7 {InsideBest7:0.00}/9 {InsideAll9:0.00}/en kötü {InsideWorstCell:0.00}";
    }

    internal static double Score(EvidenceMap map, Pose pose) =>
        Parts(map, pose) is { } p ? (0.5 * p.SeamMean + 0.5 * p.SeamWeakest + 0.5 * p.BorderMean) / 1.5 - p.InsideAll9 : -1;

    internal static ScoreParts? Parts(EvidenceMap map, Pose pose)
    {
        // Izgara tamamen görüntünün içinde olmalı (dışarı taşan yerleşim puan alamaz).
        foreach (var (gx, gy) in new[] { (0.0, 0.0), (3.0, 0.0), (3.0, 3.0), (0.0, 3.0) })
        {
            var corner = pose.At(gx, gy);
            if (corner.X < 0 || corner.Y < 0 || corner.X >= map.Width || corner.Y >= map.Height) return null;
        }

        // Dönüş bir kez hesaplanır: nokta = merkez + (gx−1,5)·hücre·u + (gy−1,5)·hücre·v
        double t = pose.AngleDegrees * Math.PI / 180, cell = pose.Side / 3;
        double ux = Math.Cos(t) * cell, uy = Math.Sin(t) * cell;
        double ox = pose.CenterX - 1.5 * ux + 1.5 * uy, oy = pose.CenterY - 1.5 * uy - 1.5 * ux;
        double Sample(double gx, double gy) => map.Sample(ox + gx * ux - gy * uy, oy + gx * uy + gy * ux);

        // İç çizgiler 12 PARÇADA ölçülür (4 çizgi × 3 hücre boyu). Gerçek küpte hepsinde kanıt vardır.
        // Kapı/pencere kasası gibi rastgele bir yapı, ya da bir sütun KAYMIŞ ızgara (bir sütunu küpün dışında,
        // ör. yüzün üstünde) birkaç parçada hiç kanıt bulamaz; en zayıf parçalar bunu ortaya çıkarır.
        Span<double> segments = stackalloc double[12];
        int n = 0;
        foreach (double line in new[] { 1.0, 2.0 })
            for (int cellIndex = 0; cellIndex < 3; cellIndex++)
            {
                double vertical = 0, horizontal = 0;
                for (int i = 0; i < 4; i++)
                {
                    // Hücre boyunun orta %70'i; dış uçta (cellIndex 0 ve 2'nin dış yarısı) çizgi soluk olabilir ama
                    // ortası yine görünür.
                    double s = cellIndex + 0.15 + 0.7 * i / 3;
                    vertical += Sample(line, s);
                    horizontal += Sample(s, line);
                }
                segments[n++] = vertical / 4;
                segments[n++] = horizontal / 4;
            }
        segments.Sort();
        double seamMean = 0;
        foreach (double s in segments) seamMean += s;
        seamMean /= 12;
        double weakest = (segments[0] + segments[1] + segments[2]) / 3;

        const int borderSamples = 10;
        double left = 0, right = 0, top = 0, bottom = 0;
        for (int i = 0; i <= borderSamples; i++)
        {
            double s = 0.3 + 2.4 * i / borderSamples;
            left += Sample(0, s);
            right += Sample(3, s);
            top += Sample(s, 0);
            bottom += Sample(s, 3);
        }
        double border = (left + right + top + bottom) / (4 * (borderSamples + 1));
        double borderWeakest = Math.Min(Math.Min(left, right), Math.Min(top, bottom)) / (borderSamples + 1);

        // Parça içleri: her hücrenin orta bölgesinde 3×3 nokta; parça içi düz olmalı. En kötü 2 hücre sayılmaz:
        // küpü tutan parmaklar bir-iki parçanın üstüne gelebilir.
        Span<double> cells = stackalloc double[9];
        for (int r = 0; r < 3; r++)
        for (int c = 0; c < 3; c++)
        {
            double sum = 0;
            for (int a = 0; a < 3; a++)
            for (int b = 0; b < 3; b++)
                sum += Sample(c + 0.25 + 0.25 * a, r + 0.25 + 0.25 * b);
            cells[r * 3 + c] = sum / 9;
        }
        cells.Sort();
        double inside7 = 0, inside9 = 0;
        for (int i = 0; i < 9; i++)
        {
            inside9 += cells[i];
            if (i < 7) inside7 += cells[i];
        }

        return new ScoreParts(seamMean, weakest, border, borderWeakest, inside7 / 7, inside9 / 9, cells[8]);
    }

    // ------------------------------------------------------------------ kanıt haritası

    /// <summary>
    /// Kenar kanıtı (0..1): <see cref="StickerDetector.EdgeMap"/> çizgileri, hafifçe bulanıklaştırılmış.
    /// Bulanıklık sayesinde şablon çizgisi gerçek çizgiden 1-2 piksel kaysa da (perspektif, hafif eğiklik) puan alır.
    /// </summary>
    /// <remarks>
    /// Değerler havuzdan alınan bir tamponda tutulur ve <see cref="Dispose"/> ile geri verilir: her karede yeni
    /// büyük bir dizi oluşturmak büyük nesne yığınını doldurup sık TAM çöp toplamaya (uygulama donması) yol açıyordu.
    /// </remarks>
    internal sealed class EvidenceMap : IDisposable
    {
        private float[] values;
        public int Width { get; }
        public int Height { get; }

        private EvidenceMap(float[] values, int width, int height)
        {
            this.values = values;
            Width = width;
            Height = height;
        }

        public static EvidenceMap From(Mat bgr)
        {
            using Mat edges = StickerDetector.EdgeMap(bgr);
            using var soft = new Mat();
            edges.ConvertTo(soft, MatType.CV_32F, 1.0 / 255);
            Cv2.GaussianBlur(soft, soft, new Size(5, 5), 1.2);
            int count = soft.Rows * soft.Cols;
            float[] data = System.Buffers.ArrayPool<float>.Shared.Rent(count);
            soft.AsSpan<float>().CopyTo(data);
            return new EvidenceMap(data, soft.Width, soft.Height);
        }

        public void Dispose()
        {
            if (values.Length == 0) return;
            System.Buffers.ArrayPool<float>.Shared.Return(values);
            values = [];
        }

        /// <summary>Kenar kanıtı (0..1). Izgara görüntü içinde tutulduğu için dışarısı yalnızca yuvarlama payıdır.</summary>
        public double Sample(double px, double py)
        {
            int x = Math.Clamp((int)(px + 0.5), 0, Width - 1), y = Math.Clamp((int)(py + 0.5), 0, Height - 1);
            return values[y * Width + x];
        }
    }
}
