namespace CubeGuide.Core.Scanning;

/// <summary>Tarama adımı: hangi yüz kameraya bakacak, hangi yüz yukarıda olacak.</summary>
public sealed record ScanStep(Face Face, Face UpFace, string Title, string Instruction);

/// <summary>
/// Altı yüzün kamerayla taranması.
///
/// Yön kuralı: kamera yüze karşıdan bakar, yani kameranın gördüğü görüntü, o yüze doğrudan bakan
/// birinin gördüğüyle aynıdır (ayna değildir). Yukarıda istenen yüz, Kociemba kare düzeniyle uyumludur:
///   L, F, R, B için üst yüz (U) yukarıda; U için arka yüz (B) yukarıda; D için ön yüz (F) yukarıda.
/// Bu sayede görüntüdeki satır/sütun, doğrudan küp modelindeki satır/sütun olur.
/// </summary>
public sealed class ScanSession
{
    public static readonly IReadOnlyList<ScanStep> Steps =
    [
        // Yönergeler bilerek renk adı ve "sola/sağa" içermez: kullanıcı kameraya baktığı için yönler ona ters gelir,
        // açık renkli küplerde de merkez renklerinin adı yoktur (gerçek taramalarda ikisi de hataya yol açtı).
        // Yüzler herhangi bir sırada ve yönde gösterilebilir; yerleri sonunda parça renklerinden bulunur
        // (ScanOrientationFixer). Face/UpFace yalnızca 3D rehberin önerdiği sırayı belirler.
        new(Face.F, Face.U, "1. yüz (ön)",
            "Küpün herhangi bir yüzünü kameraya göster. Bu yüz ön yüz olur: çözerken küpü bu yüz sana dönük tutacaksın."),
        new(Face.R, Face.U, "2. yüz",
            "Küpü yana çevir ve henüz çekmediğin bir yüz göster. Sıra ve yön önemli değil."),
        new(Face.B, Face.U, "3. yüz",
            "Yine çevir ve henüz çekmediğin bir yüz göster. Sıra ve yön önemli değil."),
        new(Face.L, Face.U, "4. yüz",
            "Yine çevir ve henüz çekmediğin bir yüz göster. Sıra ve yön önemli değil."),
        new(Face.U, Face.B, "5. yüz",
            "Küpü devir ve henüz çekmediğin bir yüz göster (üst ya da alt). Sıra ve yön önemli değil."),
        new(Face.D, Face.F, "6. yüz",
            "Son yüz: henüz çekmediğin yüzü göster. Sıra ve yön önemli değil."),
    ];

    private readonly LabColor[]?[] captured = new LabColor[6][];

    public bool IsCaptured(int step) => captured[step] is not null;
    public bool IsComplete => captured.All(c => c is not null);
    public int CapturedCount => captured.Count(c => c is not null);

    /// <summary>Bir sonraki çekilmemiş adım; hepsi çekildiyse -1.</summary>
    public int NextStep => Array.FindIndex(captured, c => c is null);

    /// <summary>Kameranın gördüğü 3×3 ölçümü (satır satır) kaydeder.</summary>
    public void Capture(int step, IReadOnlyList<LabColor> nineSamples)
    {
        if (nineSamples.Count != 9) throw new ArgumentException("9 ölçüm gerekli.", nameof(nineSamples));
        captured[step] = nineSamples.ToArray();
    }

    public void Clear(int step) => captured[step] = null;

    public IReadOnlyList<LabColor>? GetCapture(int step) => captured[step];

    /// <summary>
    /// Çekilmiş yüzü saat yönünde 90° döndürür (kullanıcı küpü yanlış yönde tuttuysa düzeltmek için).
    /// Merkez kare yerinde kalır.
    /// </summary>
    public void RotateClockwise(int step)
    {
        var face = captured[step] ?? throw new InvalidOperationException("Bu yüz henüz çekilmedi.");
        captured[step] = RotateClockwise(face);
    }

    /// <summary>3×3 diziyi saat yönünde 90° döndürür: yeni[r, c] = eski[2 - c, r].</summary>
    public static T[] RotateClockwise<T>(IReadOnlyList<T> nine)
    {
        var result = new T[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                result[r * 3 + c] = nine[(2 - c) * 3 + r];
        return result;
    }

    /// <summary>Tüm yüzler çekildikten sonra 54 ölçümü küp kare sırasına (URFDLB) dizer.</summary>
    public LabColor[] BuildFaceletSamples()
    {
        if (!IsComplete) throw new InvalidOperationException("Önce altı yüzün hepsi çekilmeli.");
        var samples = new LabColor[FaceletGeometry.FaceletCount];
        for (int step = 0; step < Steps.Count; step++)
        {
            Face face = Steps[step].Face;
            for (int i = 0; i < 9; i++)
                samples[(int)face * 9 + i] = captured[step]![i];
        }
        return samples;
    }

    /// <summary>
    /// Kesin sınıflandırma + otomatik yön düzeltme. Bir yüz yan tutulduğu için küp geçersizse ve tek bir
    /// düzeltme varsa uygulanır; ne yapıldığı <see cref="ScanResult.Notes"/> içinde kullanıcıya açıklanır.
    /// </summary>
    public ScanResult Classify()
    {
        LabColor[] samples = BuildFaceletSamples();
        ScanResult raw = ScanColorClassifier.ClassifyAll(samples);
        OrientationFix? fix = ScanOrientationFixer.TryFix(raw.Cube);
        if (fix is null) return raw;

        var notes = new List<string>();
        if (fix.MovedFaceCount > 0)
            notes.Add("Yüzler önerilenden farklı sırada gösterilmiş; her yüzün küpteki yeri ve yönü parça renklerinden " +
                      "otomatik bulundu. İlk çektiğin yüz ön yüzdür.");
        else
            notes.AddRange(FaceInfo.All
                .Where(f => fix.QuarterTurnsPerFace[(int)f] != 0)
                .Select(f => $"{FaceInfo.TurkishName(f)} yüz ({f}) yan tutulmuş görünüyordu; " +
                             $"{fix.QuarterTurnsPerFace[(int)f] * 90}° döndürülerek otomatik düzeltildi."));

        // Yerleştirme ÖLÇÜMLERE uygulanıp renkler yeniden sınıflandırılır. Renk adları yüzlerin YERİNE göre verildiği
        // için (ör. sağdaki merkez "kırmızı"), yer değişince adlar da yeni yerlere göre yeniden verilmelidir.
        ScanResult arranged = ScanColorClassifier.ClassifyAll(fix.Apply(samples));
        if (CubeValidator.Validate(arranged.Cube).IsValid)
            return arranged with { Notes = notes };
        // Beklenmez (aynı kümeler, yalnızca adlar değişir); yine de düzeltilmiş küpün kendisi kullanılır.
        return new ScanResult(fix.Cube, fix.Apply(raw.IsUncertain)) { Notes = notes, Shades = raw.Shades };
    }

    /// <summary>
    /// Az önce çekilen yüz, daha önce çekilmiş bir yüzle aynı mı? (Kullanıcı aynı yüzü iki kez göstermiş olabilir.)
    /// Merkez renkleri ve 9 karenin renk düzeni birbirine çok yakınsa o adımın numarası döner; yoksa -1.
    /// </summary>
    public int FindDuplicateOf(int step)
    {
        var current = captured[step];
        if (current is null) return -1;
        for (int other = 0; other < captured.Length; other++)
        {
            if (other == step || captured[other] is not { } previous) continue;
            if (current[4].ChromaticDistanceTo(previous[4]) > 14) continue; // merkezler farklı: farklı yüz
            // Merkez aynı renk; dokuz karenin ortalama farkı da küçükse (döndürülmüş hali dahil) aynı yüzdür.
            IReadOnlyList<LabColor> rotated = previous;
            for (int t = 0; t < 4; t++)
            {
                double mean = Enumerable.Range(0, 9).Average(i => current[i].ChromaticDistanceTo(rotated[i]));
                if (mean < 14) return other;
                rotated = RotateClockwise(rotated);
            }
        }
        return -1;
    }
}
