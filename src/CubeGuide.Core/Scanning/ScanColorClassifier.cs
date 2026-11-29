namespace CubeGuide.Core.Scanning;

/// <summary>Tarama sonucu: her karenin rengi ve emin olunamayan kareler.</summary>
public sealed record ScanResult(CubeState Cube, bool[] IsUncertain)
{
    public int UncertainCount => IsUncertain.Count(u => u);

    /// <summary>Kullanıcıya gösterilecek açıklamalar (ör. otomatik yön düzeltmesi).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>
    /// Kullanıcının küpünün GERÇEK renk tonları: her renge atanan 9 karenin kamerada ölçülen ortalaması.
    /// Uygulama küpü standart renkler yerine bu tonlarla çizer (ör. pastel küpte açık pembe, şeftali, nane).
    /// </summary>
    public IReadOnlyDictionary<CubeColor, LabColor> Shades { get; init; } = new Dictionary<CubeColor, LabColor>();
}

/// <summary>
/// Kamera görüntüsünden ölçülen 54 Lab rengini küp renklerine çevirir.
///
/// İki kademe vardır:
///  1. <see cref="GuessLive"/>: Canlı önizlemede tek bir kare için hızlı tahmin (renk tonu açısına göre).
///  2. <see cref="ClassifyAll"/>: Altı yüz de çekildikten sonra kesin sınıflandırma:
///     a) Altı MERKEZ kare, o anki ışıkta her rengin referansı olur (merkezlerin rengi kesin bilinir:
///        her yüzün merkezi farklıdır). Böylece kameranın beyaz dengesi ve ortam ışığı otomatik hesaba katılır.
///     b) Her kare, her merkez rengine olan uzaklığına göre puanlanır.
///     c) Macar algoritmasıyla "her renkten tam 9 kare" kısıtı altında en iyi atama bulunur.
///     d) En yakın iki referansa uzaklığı birbirine yakın olan veya kısıt yüzünden en yakın rengi
///        alamayan kareler BELİRSİZ olarak işaretlenir; kullanıcı bunları kontrol eder.
/// </summary>
public static class ScanColorClassifier
{
    /// <summary>İkinci en yakın renk, en yakının bu katından daha yakınsa kare belirsiz sayılır.</summary>
    public const double AmbiguityRatio = 1.35;

    /// <summary>Parlaklığa oranlanmış doygunluğu bunun altındaki kareler beyaz kabul edilir (canlı tahminde).</summary>
    public const double WhiteChromaLimit = 22;

    /// <summary>
    /// Canlı tahmin: önce doygunluğa bakılır (düşükse beyaz), sonra renk tonu açısına göre karar verilir.
    /// Çok karanlık kareler (L &lt; 15) için None döner.
    /// </summary>
    public static CubeColor GuessLive(LabColor color)
    {
        if (color.L < 15) return CubeColor.None;
        if (color.RelativeChroma < WhiteChromaLimit) return color.L > 35 ? CubeColor.White : CubeColor.None;

        double hue = color.HueDegrees;
        return hue switch
        {
            < 47 => CubeColor.Red,
            < 75 => CubeColor.Orange,
            < 115 => CubeColor.Yellow,
            < 210 => CubeColor.Green,
            < 315 => CubeColor.Blue,
            _ => CubeColor.Red, // 315-360: kırmızının morumsu ucu
        };
    }

    /// <summary>
    /// Kalibre edilmiş canlı tahmin. Çekilmiş yüzlerin MERKEZLERİ, o rengin kullanıcının ışığında ve kamerasında
    /// gerçekte nasıl göründüğünü söyler (merkezin rengi yüzden bellidir). Sabit ton eşikleri ise kameranın beyaz
    /// dengesi kaydığında (ör. sarı ev ışığında kırmızı turuncuya, turuncu sarıya kayar) yanılır.
    ///
    /// Temkinli kural (sabit eşiklerden kötü olmaması için):
    ///  - Sabit tahminin rengi biliniyorsa: bilinen merkezlerden EN YAKINI seçilir (ölçülmüş gerçek renkler arasında
    ///    karar vermek, ton eşiğinden güvenilirdir).
    ///  - Bilinmiyorsa: sabit tahmin kalır; ancak kare bilinen bir merkeze ÇOK yakınsa o renk seçilir.
    /// Hiç merkez bilinmiyorsa <see cref="GuessLive"/> ile aynıdır.
    /// </summary>
    public static CubeColor GuessCalibrated(LabColor color, IReadOnlyDictionary<CubeColor, LabColor> knownCenters)
    {
        CubeColor basic = GuessLive(color);
        if (basic == CubeColor.None || knownCenters.Count == 0) return basic;

        CubeColor nearest = basic;
        double nearestDistance = double.MaxValue;
        foreach (var (name, measured) in knownCenters)
        {
            double distance = color.ChromaticDistanceTo(measured);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = name;
            }
        }
        if (knownCenters.ContainsKey(basic)) return nearest;
        return nearestDistance < CalibratedMatchDistance ? nearest : basic;
    }

    /// <summary>Bilinen bir merkeze bu uzaklıktan yakın kare, o renkte sayılır (aynı çıkartmanın kare-kare farkı ≈ 2-6).</summary>
    public const double CalibratedMatchDistance = 10;

    /// <summary>
    /// 54 ölçümü (URFDLB kare sırası) sınıflandırır. Merkezlerin hangi renk olduğu, merkezlerin canlı
    /// tahminleri ile standart renkler arasında yine Macar algoritmasıyla (birebir) belirlenir.
    /// </summary>
    public static ScanResult ClassifyAll(IReadOnlyList<LabColor> samples)
    {
        if (samples.Count != FaceletGeometry.FaceletCount)
            throw new ArgumentException("54 ölçüm gerekli.", nameof(samples));

        LabColor[] centers = FaceInfo.All.Select(f => samples[(int)f * 9 + 4]).ToArray();
        CubeColor[] centerColors = NameCenters(centers);

        // Kısıtlı k-ortalamalar: önce merkezler referanstır; atamadan sonra her rengin referansı, o renge
        // atanan 9 karenin ortalaması olur ve atama yinelenir. Böylece kameranın yüzden yüze değişen beyaz
        // dengesi tek bir merkez kareye bağlı kalmadan dengelenir. Atama değişmeyince durulur.
        LabColor[] references = centers.ToArray();
        var distances = new double[54, 6];
        int[] assignment = [];
        for (int iteration = 0; iteration < 5; iteration++)
        {
            int[] previous = assignment;
            assignment = AssignWithNineEach(samples, references, distances);
            if (previous.Length > 0 && previous.Select(a => a / 9).SequenceEqual(assignment.Select(a => a / 9))) break;
            for (int k = 0; k < 6; k++)
            {
                var members = Enumerable.Range(0, 54).Where(i => assignment[i] / 9 == k).Select(i => samples[i]).ToList();
                references[k] = new LabColor(members.Average(m => m.L), members.Average(m => m.A), members.Average(m => m.B));
            }
        }

        var cube = new CubeState();
        var uncertain = new bool[54];
        for (int i = 0; i < 54; i++)
        {
            int assigned = assignment[i] / 9;
            cube[i] = centerColors[assigned];

            if (i % 9 == 4) continue; // merkezler kesin
            var ordered = Enumerable.Range(0, 6).OrderBy(k => distances[i, k]).ToArray();
            double nearest = distances[i, ordered[0]], second = distances[i, ordered[1]];
            bool forcedAway = ordered[0] != assigned;
            bool close = second < nearest * AmbiguityRatio + 1e-9 && second - nearest < 30;
            uncertain[i] = forcedAway || close;
        }

        // Her rengin tonu: o renge atanan 9 ölçümün ortalaması (tek bir kareden daha güvenilir).
        var shades = new Dictionary<CubeColor, LabColor>();
        for (int k = 0; k < 6; k++)
        {
            var members = Enumerable.Range(0, 54).Where(i => assignment[i] / 9 == k).Select(i => samples[i]).ToList();
            shades[centerColors[k]] = new LabColor(members.Average(m => m.L), members.Average(m => m.A), members.Average(m => m.B));
        }
        return new ScanResult(cube, uncertain) { Shades = shades };
    }

    /// <summary>
    /// Macar algoritmasıyla atama: her renkten tam 9 kare, merkezler kendi renklerinde.
    /// <paramref name="distances"/> her kare için her referansa uzaklıkla doldurulur.
    /// </summary>
    private static int[] AssignWithNineEach(IReadOnlyList<LabColor> samples, LabColor[] references, double[,] distances)
    {
        // 54 × 54 maliyet: satır = kare, sütun = (renk k'nin 9 yerinden biri), k = sütun / 9.
        var cost = new double[54, 54];
        for (int i = 0; i < 54; i++)
        {
            for (int k = 0; k < 6; k++)
                distances[i, k] = samples[i].ChromaticDistanceTo(references[k]);
            for (int j = 0; j < 54; j++)
                cost[i, j] = distances[i, j / 9];
        }
        for (int k = 0; k < 6; k++)
            for (int j = 0; j < 54; j++)
                cost[k * 9 + 4, j] = j / 9 == k ? 0 : 1e6;
        return HungarianAlgorithm.Solve(cost);
    }

    /// <summary>Altı merkeze altı farklı renk adı verir (en iyi birebir eşleşme).</summary>
    private static CubeColor[] NameCenters(LabColor[] centers)
    {
        CubeColor[] palette = CubeColorInfo.All;
        var cost = new double[6, 6];
        for (int c = 0; c < 6; c++)
        {
            CubeColor guess = GuessLive(centers[c]);
            for (int p = 0; p < 6; p++)
            {
                // Canlı tahminle aynıysa maliyet 0; değilse ton açısı farkı + beyazlık farkı.
                cost[c, p] = guess == palette[p] ? 0 : 1 + ReferenceDistance(centers[c], palette[p]);
            }
        }
        int[] match = HungarianAlgorithm.Solve(cost);
        return match.Select(p => palette[p]).ToArray();
    }

    private static double ReferenceDistance(LabColor sample, CubeColor color) =>
        sample.ChromaticDistanceTo(ReferenceLab(color));

    /// <summary>Tipik çıkartma renklerinin Lab değerleri (yalnızca merkezleri adlandırmak için).</summary>
    public static LabColor ReferenceLab(CubeColor color) => color switch
    {
        CubeColor.White => LabColor.FromRgb(235, 235, 235),
        CubeColor.Yellow => LabColor.FromRgb(255, 213, 0),
        CubeColor.Green => LabColor.FromRgb(0, 158, 96),
        CubeColor.Blue => LabColor.FromRgb(0, 81, 186),
        CubeColor.Red => LabColor.FromRgb(196, 30, 58),
        CubeColor.Orange => LabColor.FromRgb(255, 106, 0),
        _ => new LabColor(0, 0, 0),
    };
}
