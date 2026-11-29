using OpenCvSharp;

namespace CubeGuide.Vision;

/// <summary>Görüntüde bulunan 3×3 yüz: 9 hücre merkezi (satır satır), hücre boyu ve eğim açısı.</summary>
/// <param name="Centers">Hücre merkezleri, piksel (r*3+c sırasıyla; r=0 üst satır, c=0 sol sütun).</param>
/// <param name="CellSize">Bir çıkartmanın yaklaşık kenar uzunluğu (piksel).</param>
/// <param name="AngleDegrees">Yüzün görüntü düzlemindeki eğikliği (-45..45).</param>
/// <param name="MatchedCount">Gerçekten bulunan çıkartma sayısı (diğerleri ızgaradan tahmin edildi).</param>
public sealed record DetectedFace(Point2f[] Centers, float CellSize, float AngleDegrees, int MatchedCount);

/// <summary>
/// Kamera görüntüsünde küp yüzünün 9 çıkartmasını otomatik bulur.
///
/// Yöntem (her adım kodda ayrı fonksiyon):
///  1. Kenar bulma: gri görüntüde Canny kenarları, sonra kalınlaştırma (dilate). Çıkartmaların arasındaki
///     siyah plastik ve renk sınırları kapalı çizgiler oluşturur.
///  2. Bölgeler: kenarların dışında kalan her kapalı bölge bir aday. Kare olmayan, çok küçük/büyük,
///     içi boşluklu adaylar atılır.
///  3. Kafes uydurma: Adayların çoğunun eğim açısı ve aralığı (pitch) bulunur; görüntü bu açıyla
///     döndürülmüş gibi düşünülüp adaylar 3×3 bir kafese oturtulur. En çok adayı kafese oturtan yerleşim seçilir.
///     Bulunamayan 1-3 çıkartmanın yeri kafesten tahmin edilir (parmak veya yansıma örtse bile).
///
/// Böylece kullanıcının küpü ekranda tam bir yere hizalaması gerekmez; küp biraz eğik, uzak veya
/// kenarda olabilir.
/// </summary>
public static class StickerDetector
{
    /// <summary>Algılama için görüntü bu genişliğe küçültülür (hız için).</summary>
    private const int WorkWidth = 640;

    /// <summary>Kabul için kafese oturan en az aday sayısı.</summary>
    public const int MinimumMatches = 6;

    /// <summary>
    /// Önce hız için küçültülmüş görüntüde aranır; bulunamazsa (küp uzak/küçükse çıkartmalar küçültmede
    /// birkaç piksele iner) tam çözünürlükte bir kez daha denenir.
    /// </summary>
    public static DetectedFace? Detect(Mat bgr)
    {
        DetectedFace? face = DetectAtWidth(bgr, WorkWidth);
        if (face is null && bgr.Width > WorkWidth)
            face = DetectAtWidth(bgr, Math.Min(bgr.Width, WorkWidth * 2));
        return face;
    }

    private static DetectedFace? DetectAtWidth(Mat bgr, int workWidth)
    {
        double scale = bgr.Width > workWidth ? (double)workWidth / bgr.Width : 1.0;
        using var small = new Mat();
        if (scale < 1) Cv2.Resize(bgr, small, new Size(), scale, scale, InterpolationFlags.Area);
        else bgr.CopyTo(small);

        List<Candidate> candidates = FindSquareCandidates(small);
        DetectedFace? face = FitLattice(candidates);
        if (face is null) return null;

        // Çalışma ölçeğinden asıl görüntü ölçeğine dön.
        float inverse = (float)(1 / scale);
        return face with
        {
            Centers = face.Centers.Select(p => new Point2f(p.X * inverse, p.Y * inverse)).ToArray(),
            CellSize = face.CellSize * inverse,
        };
    }

    // ------------------------------------------------------------------ 1-2: kare adaylar

    internal readonly record struct Candidate(Point2f Center, float Side, float AngleDegrees);

    internal static List<Candidate> FindSquareCandidates(Mat bgr)
    {
        using Mat edges = EdgeMap(bgr);
        using var regions = new Mat();
        Cv2.BitwiseNot(edges, regions);
        Cv2.FindContours(regions, out Point[][] contours, out _, RetrievalModes.List, ContourApproximationModes.ApproxSimple);
        return FilterSquares(contours, bgr.Height);
    }

    /// <summary>Çıkartmaları birbirinden ayıran çizgiler (beyaz = sınır). Tanı için de kullanılır.</summary>
    internal static Mat EdgeMap(Mat bgr)
    {
        using var gray = new Mat();
        Cv2.CvtColor(bgr, gray, ColorConversionCodes.BGR2GRAY);
        // Hafif yumuşatma: gürültüyü azaltır ama küçük küpte birkaç piksellik boşlukları silmez.
        Cv2.GaussianBlur(gray, gray, new Size(3, 3), 0);

        // Eşikler görüntünün parlaklığına göre (karanlık ve aydınlık ortamda da çalışsın)...
        double median = Median(gray);
        double high = Math.Max(30, 1.1 * median), low = Math.Max(10, 0.45 * median);
        // ...ama görüntüdeki GERÇEK kenarların gücünü aşamaz. Parlak, açık renkli bir küp görüntünün çoğunu
        // kaplayınca ortalama parlaklık ≈ 220 olur ve eşik ≈ 240'a çıkar; çıkartmasız küpün soluk parça çizgileri
        // (gerçek karelerde ölçüldü) bunun çok altında kalır ve yüz bulunamaz. Bu yüzden eşik, eğim büyüklüğünün
        // %90'lık diliminden yüksek olamaz. Yalnızca AŞAĞI çekilir: klasik küplerde davranış değişmez.
        double strongEdges = GradientPercentile(gray, 0.90);
        if (strongEdges < high)
        {
            high = Math.Max(30, strongEdges);
            low = Math.Max(10, high * 0.4);
        }
        var edges = new Mat();
        Cv2.Canny(gray, edges, low, high);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        Cv2.Dilate(edges, edges, kernel, iterations: 1);

        // Çıkartmalar arası siyah boşluklar: sabit eşik değil YEREL eşik. Bir piksel çevresinin (15×15)
        // ortalamasından belirgin biçimde koyuysa boşluk sayılır. Böylece ince boşluklar ve gölgeli taraf da yakalanır.
        using var darkGaps = new Mat();
        Cv2.AdaptiveThreshold(gray, darkGaps, 255, AdaptiveThresholdTypes.MeanC, ThresholdTypes.BinaryInv, 15, 12);
        Cv2.BitwiseOr(edges, darkGaps, edges);

        // Tamamen karanlık alanlar (gövde, gölge) da kenar sayılır.
        using var dark = new Mat();
        Cv2.Threshold(gray, dark, Math.Max(25, 0.35 * median), 255, ThresholdTypes.BinaryInv);
        Cv2.BitwiseOr(edges, dark, edges);
        return edges;
    }

    private static List<Candidate> FilterSquares(Point[][] contours, int height)
    {
        double minSide = height * 0.035, maxSide = height * 0.30;
        var result = new List<Candidate>();
        foreach (var contour in contours)
        {
            double area = Cv2.ContourArea(contour);
            if (area < minSide * minSide * 0.6 || area > maxSide * maxSide) continue;

            RotatedRect box = Cv2.MinAreaRect(contour);
            float w = box.Size.Width, h = box.Size.Height;
            if (w < minSide * 0.6 || h < minSide * 0.6) continue;
            float aspect = Math.Max(w, h) / Math.Min(w, h);
            if (aspect > 1.35) continue;                       // kare değil
            if (area / (w * h) < 0.72) continue;               // içi dolu kare değil (L, halka vb.)

            // Dilate kenarları içeri ittiği için gerçek çıkartma biraz daha büyüktür.
            float side = (float)Math.Sqrt(area) + 4;
            result.Add(new Candidate(box.Center, side, NormalizeAngle(box.Angle)));
        }
        return RemoveNested(result);
    }

    /// <summary>
    /// Aynı çıkartmanın iki konturu (dış ve iç sınır) çakışan iki aday üretir; bunlardan yalnızca büyüğü kalır.
    /// DİKKAT: Yalnızca BENZER boyuttaki adaylar birleştirilir. Aksi halde yüzün tamamının dış sınırı
    /// (büyük bir kare) içindeki 9 çıkartmayı "çakışan" sayıp silerdi.
    /// </summary>
    private static List<Candidate> RemoveNested(List<Candidate> candidates)
    {
        var kept = new List<Candidate>();
        foreach (var c in candidates.OrderByDescending(c => c.Side))
        {
            bool duplicate = kept.Any(k => k.Side < c.Side * 1.5 && Distance(k.Center, c.Center) < k.Side * 0.5);
            if (!duplicate) kept.Add(c);
        }
        return kept;
    }

    // ------------------------------------------------------------------ 3: kafes uydurma

    internal static DetectedFace? FitLattice(List<Candidate> candidates)
    {
        if (candidates.Count < MinimumMatches) return null;

        DetectedFace? best = null;
        double bestScore = double.MinValue;

        // Benzer boyuttaki adaylar aynı yüze aittir; her olası boyut grubunu dene.
        foreach (var reference in candidates)
        {
            var group = candidates.Where(c => Math.Abs(c.Side - reference.Side) < reference.Side * 0.35).ToList();
            if (group.Count < MinimumMatches) continue;

            float angle = MedianAngle(group);
            float pitch = EstimatePitch(group, reference.Side);
            DetectedFace? face = BestPlacement(group, angle, pitch);
            if (face is null) continue;

            // Puan: oturan aday sayısı önce; eşitlikte görüntü merkezine yakınlık değil, büyüklük (yakındaki küp).
            double score = face.MatchedCount * 1000 + face.CellSize;
            if (score > bestScore)
            {
                bestScore = score;
                best = face;
            }
        }
        return best;
    }

    private static DetectedFace? BestPlacement(List<Candidate> group, float angleDegrees, float pitch)
    {
        double radians = angleDegrees * Math.PI / 180;
        double cos = Math.Cos(-radians), sin = Math.Sin(-radians);
        // Adayları eğimin tersine döndür: kafes eksenlere paralel olsun.
        var aligned = group.Select(c => new Point2d(c.Center.X * cos - c.Center.Y * sin, c.Center.X * sin + c.Center.Y * cos)).ToArray();

        int bestCount = 0;
        double bestResidual = double.MaxValue;
        (int Index, int Row, int Col)[]? bestMatches = null;

        // Her adayı sırayla 9 hücreden biri varsayıp kafesin başlangıç noktasını bul; en çok oturanı seç.
        for (int seed = 0; seed < aligned.Length; seed++)
        {
            for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                double ox = aligned[seed].X - c * pitch, oy = aligned[seed].Y - r * pitch;
                var matches = new List<(int, int, int)>();
                double residual = 0;
                var used = new bool[9];
                for (int i = 0; i < aligned.Length; i++)
                {
                    double gx = (aligned[i].X - ox) / pitch, gy = (aligned[i].Y - oy) / pitch;
                    int col = (int)Math.Round(gx), row = (int)Math.Round(gy);
                    if (row < 0 || row > 2 || col < 0 || col > 2) continue;
                    double error = Math.Abs(gx - col) + Math.Abs(gy - row);
                    if (error > 0.45 || used[row * 3 + col]) continue;
                    used[row * 3 + col] = true;
                    matches.Add((i, row, col));
                    residual += error;
                }
                if (matches.Count > bestCount || (matches.Count == bestCount && residual < bestResidual))
                {
                    bestCount = matches.Count;
                    bestResidual = residual;
                    bestMatches = matches.ToArray();
                }
            }
        }

        if (bestMatches is null || bestCount < MinimumMatches) return null;

        // En küçük kareler: x = ox + col·px, y = oy + row·py (eşleşen adaylarla). Böylece eksik hücreler tahmin edilir.
        var (ox2, px) = LinearFit(bestMatches.Select(m => ((double)m.Col, aligned[m.Index].X)));
        var (oy2, py) = LinearFit(bestMatches.Select(m => ((double)m.Row, aligned[m.Index].Y)));
        if (px < pitch * 0.6 || py < pitch * 0.6) return null; // tek satır/sütun: güvenilmez

        var centers = new Point2f[9];
        double back = Math.Cos(radians), backSin = Math.Sin(radians);
        for (int r = 0; r < 3; r++)
        for (int c = 0; c < 3; c++)
        {
            var match = bestMatches.FirstOrDefault(m => m.Row == r && m.Col == c);
            double x, y;
            if (bestMatches.Any(m => m.Row == r && m.Col == c))
            {
                x = group[match.Index].Center.X;
                y = group[match.Index].Center.Y;
            }
            else
            {
                double ax = ox2 + c * px, ay = oy2 + r * py;
                x = ax * back - ay * backSin;
                y = ax * backSin + ay * back;
            }
            centers[r * 3 + c] = new Point2f((float)x, (float)y);
        }

        float cellSize = (float)group.Select(g => (double)g.Side).OrderBy(s => s).ElementAt(group.Count / 2);
        return new DetectedFace(centers, cellSize, angleDegrees, bestCount);
    }

    private static (double Intercept, double Slope) LinearFit(IEnumerable<(double X, double Y)> points)
    {
        var list = points.ToList();
        double mx = list.Average(p => p.X), my = list.Average(p => p.Y);
        double sxx = list.Sum(p => (p.X - mx) * (p.X - mx));
        if (sxx < 1e-9) return (my, 0);
        double slope = list.Sum(p => (p.X - mx) * (p.Y - my)) / sxx;
        return (my - slope * mx, slope);
    }

    /// <summary>Komşu adaylar arası tipik uzaklık (çıkartma + boşluk).</summary>
    private static float EstimatePitch(List<Candidate> group, float side)
    {
        var nearest = group.Select(a => group.Where(b => !b.Equals(a)).Select(b => Distance(a.Center, b.Center))
                                             .Where(d => d > side * 0.8).DefaultIfEmpty(side * 1.15f).Min())
                           .OrderBy(d => d).ToList();
        return nearest[nearest.Count / 2];
    }

    /// <summary>
    /// Kareler 90°'de bir kendini tekrarlar: 44° ile -44° neredeyse aynı yöndür. Sıradan ortalama/ortanca
    /// bunu bilmez. Çözüm: her açıyı 4 ile çarpıp birim çember üzerinde ortalamak (dairesel ortalama),
    /// sonra 4'e bölmek. Böylece ±45° sınırındaki açılar doğru birleşir.
    /// </summary>
    private static float MedianAngle(List<Candidate> group)
    {
        double sin = group.Sum(g => Math.Sin(4 * g.AngleDegrees * Math.PI / 180));
        double cos = group.Sum(g => Math.Cos(4 * g.AngleDegrees * Math.PI / 180));
        return NormalizeAngle((float)(Math.Atan2(sin, cos) / 4 * 180 / Math.PI));
    }

    /// <summary>MinAreaRect açısını -45..45 aralığına getirir.</summary>
    private static float NormalizeAngle(float angle)
    {
        while (angle > 45) angle -= 90;
        while (angle <= -45) angle += 90;
        return angle;
    }

    private static float Distance(Point2f a, Point2f b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// Eğim büyüklüğünün (Canny'nin kullandığı |gx|+|gy|, Sobel 3×3) verilen dilimi. Görüntüdeki kenarların
    /// gerçekte ne kadar güçlü olduğunu söyler.
    /// </summary>
    private static double GradientPercentile(Mat gray, double fraction)
    {
        using var gx = new Mat();
        using var gy = new Mat();
        Cv2.Sobel(gray, gx, MatType.CV_16S, 1, 0);
        Cv2.Sobel(gray, gy, MatType.CV_16S, 0, 1);
        using var ax = new Mat();
        using var ay = new Mat();
        Cv2.ConvertScaleAbs(gx, ax, 0.25); // 0..1020 → 0..255 (çözünürlük için 4'e bölünür)
        Cv2.ConvertScaleAbs(gy, ay, 0.25);
        using var sum = new Mat();
        Cv2.Add(ax, ay, sum); // 255'te doyar; yeterli (yalnızca dilim aranıyor)
        using var hist = new Mat();
        Cv2.CalcHist([sum], [0], null, hist, 1, [256], [new Rangef(0, 256)]);
        double total = sum.Rows * sum.Cols, count = 0;
        for (int i = 0; i < 256; i++)
        {
            count += hist.At<float>(i);
            if (count >= total * fraction) return i * 4; // asıl ölçeğe dön
        }
        return 1020;
    }

    private static double Median(Mat gray)
    {
        using var hist = new Mat();
        Cv2.CalcHist([gray], [0], null, hist, 1, [256], [new Rangef(0, 256)]);
        double total = gray.Rows * gray.Cols, sum = 0;
        for (int i = 0; i < 256; i++)
        {
            sum += hist.At<float>(i);
            if (sum >= total / 2) return i;
        }
        return 128;
    }
}
