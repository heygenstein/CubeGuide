namespace CubeGuide.Core.Scanning;

/// <summary>
/// Canlı görüntüde bir yüzün "sabit" olup olmadığını izler ve sabit karelerin ortalama rengini tutar.
///
/// Neden renk ADI yerine ölçülen renk DEĞERİ? Kırmızı ile turuncu gibi yakın renklerde tahmin edilen
/// ad kareden kareye değişebilir ("kırmızı, turuncu, kırmızı..."); bu durumda ad karşılaştıran bir kontrol
/// hiçbir zaman "sabit" demezdi. Ölçülen değerler ise küp hareket etmedikçe birbirine çok yakındır.
/// Küp hareket ederse veya görüntü bulanıklaşırsa değerler sıçrar ve sayaç sıfırlanır.
///
/// Çekimde tek bir kare yerine son sabit karelerin ortalaması kullanılır: kamera gürültüsü azalır.
///
/// Tek tük kötü kare (otomatik odağın kısa "avlanması", bir karelik algılama kaçırması) ilerlemeyi SIFIRLAMAZ:
/// o kare yalnızca atlanır. Sorun art arda <c>maxBadFrames</c>'i aşarsa (gerçek bulanıklık, kalıcı parlama,
/// küp kadrajdan çıktı) sayaç sıfırlanır.
/// </summary>
public sealed class StabilityTracker(
    int requiredFrames = 10, double maxChromaticChange = 8, double maxLightnessChange = 12, int maxBadFrames = 3)
{
    private readonly List<LabColor[]> window = [];
    private LabColor[]? last;
    private int badStreak;

    /// <summary>Art arda sabit kalan kare sayısı.</summary>
    public int StableFrames { get; private set; }

    /// <summary>0..1 arası ilerleme (arayüzde çubuk olarak gösterilir).</summary>
    public double Progress => Math.Min(1.0, (double)StableFrames / requiredFrames);

    public bool IsStable => StableFrames >= requiredFrames;

    /// <summary>
    /// Yeni kareyi işler. <paramref name="qualityOk"/> false (bulanık, parlama, karanlık) veya
    /// <paramref name="complete"/> false (bazı hücreler çıkartma değil) ise kare atlanır; bu art arda
    /// <c>maxBadFrames</c>'i aşarsa sayaç sıfırlanır.
    /// </summary>
    public void Update(IReadOnlyList<LabColor> colors, bool qualityOk, bool complete)
    {
        if (!qualityOk || !complete)
        {
            if (++badStreak > maxBadFrames) Reset();
            return;
        }
        badStreak = 0;

        bool steady = last is not null && Enumerable.Range(0, colors.Count).All(i =>
            colors[i].ChromaticDistanceTo(last[i]) <= maxChromaticChange &&
            Math.Abs(colors[i].L - last[i].L) <= maxLightnessChange);

        if (steady) StableFrames++;
        else
        {
            StableFrames = 1;
            window.Clear();
        }

        window.Add(colors.ToArray());
        if (window.Count > requiredFrames) window.RemoveAt(0);
        last = colors.ToArray();
    }

    /// <summary>Sabit penceredeki karelerin hücre hücre ortalaması; pencere boşsa null.</summary>
    public LabColor[]? AveragedColors
    {
        get
        {
            if (window.Count == 0) return null;
            int cells = window[0].Length;
            var result = new LabColor[cells];
            for (int i = 0; i < cells; i++)
                result[i] = new LabColor(
                    window.Average(f => f[i].L),
                    window.Average(f => f[i].A),
                    window.Average(f => f[i].B));
            return result;
        }
    }

    public void Reset()
    {
        StableFrames = 0;
        window.Clear();
        last = null;
        badStreak = 0;
    }
}
