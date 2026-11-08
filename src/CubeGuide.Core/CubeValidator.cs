namespace CubeGuide.Core;

public sealed class ValidationResult
{
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Bir renk diziliminin gerçek, çözülebilir bir küpe ait olup olmadığını kontrol eder.
///
/// Kontroller sırayla yapılır; erken bir adım başarısızsa sonrakiler anlamsız olacağı için durulur:
///  1. Tüm kareler renklendirilmiş mi?
///  2. Her renkten tam 9 kare var mı?
///  3. Altı merkez birbirinden farklı mı? (Standart düzene uymuyorsa yalnızca uyarı.)
///  4. Her köşe ve kenar konumundaki renk kombinasyonu gerçekten var olan bir parça mı?
///     Aynı parça iki kez görünüyor mu?
///  5. Köşe yönelimleri toplamı 3'ün katı mı? (Değilse bir köşe burulmuş.)
///  6. Kenar yönelimleri toplamı çift mi? (Değilse bir kenar ters çevrilmiş.)
///  7. Köşe ve kenar permütasyonlarının paritesi eşit mi? (Değilse iki parça yer değiştirmiş.)
///
/// 5-7 numaralı koşullar, yasal hamlelerle ulaşılabilen her durumun sağladığı matematiksel
/// değişmezlerdir; birlikte sağlandıklarında durum çözülebilirdir.
/// </summary>
public static class CubeValidator
{
    public static ValidationResult Validate(CubeState cube)
    {
        var result = new ValidationResult();

        // 1. Boş kareler
        int emptyCount = cube.Facelets.Count(c => c == CubeColor.None);
        if (emptyCount > 0)
        {
            result.Errors.Add($"{emptyCount} kare henüz renklendirilmedi.");
            return result;
        }

        // 2. Renk sayıları
        foreach (CubeColor color in CubeColorInfo.All)
        {
            int count = cube.Facelets.Count(c => c == color);
            if (count != 9)
                result.Errors.Add($"{CubeColorInfo.TurkishName(color)}: {count} kare var, 9 olmalı.");
        }
        if (!result.IsValid) return result;

        // 3. Merkezler
        var faceOfColor = new Dictionary<CubeColor, Face>();
        foreach (Face face in FaceInfo.All)
        {
            CubeColor center = cube.CenterColor(face);
            if (faceOfColor.TryGetValue(center, out Face other))
            {
                result.Errors.Add(
                    $"{FaceInfo.TurkishName(other)} ve {FaceInfo.TurkishName(face)} yüzlerinin merkezi aynı renk " +
                    $"({CubeColorInfo.TurkishName(center)}). Her yüzün merkezi farklı olmalı; merkez kareler sabittir.");
                return result;
            }
            faceOfColor[center] = face;
        }
        AddCenterSchemeWarnings(cube, result);

        // Renkler merkezlere göre yüzlere eşlenir. Böylece küp hangi renk yukarıda tutulursa tutulsun
        // kontrol çalışır.
        Face[] faceOfFacelet = cube.Facelets.Select(c => faceOfColor[c]).ToArray();

        // 4. Köşeler
        var cornerPermutation = new int[8];
        var cornerOrientation = new int[8];
        var cornerSeenAt = new int[8];
        Array.Fill(cornerSeenAt, -1);
        for (int slot = 0; slot < 8; slot++)
        {
            int[] facelets = CubieDefinitions.CornerFacelets[slot];
            Face[] faces = facelets.Select(i => faceOfFacelet[i]).ToArray();
            string place = $"{CubieDefinitions.TurkishPositionName(CubieDefinitions.CornerNames[slot])} köşesi";
            string colors = ColorList(cube, facelets);

            // Yönelim: U/D renginin bu köşenin kaçıncı karesinde olduğu (0, 1 veya 2).
            int orientation = Array.FindIndex(faces, f => f is Face.U or Face.D);
            int piece = -1;
            if (orientation >= 0)
            {
                // Üç yüz de saat yönü sırasıyla eşleşmeli. Yalnızca ikisini karşılaştırmak yetmez:
                // ayna görüntüsü (U,F,R) köşesi aksi halde DFR (D,F,R) parçası sanılırdı.
                Face first = faces[orientation];
                Face second = faces[(orientation + 1) % 3];
                Face third = faces[(orientation + 2) % 3];
                piece = Array.FindIndex(CubieDefinitions.CornerFaces,
                    cf => cf[0] == first && cf[1] == second && cf[2] == third);
            }

            if (piece < 0)
            {
                result.Errors.Add($"{place} ({colors}): böyle bir köşe parçası yoktur. " +
                                  "Bu karelerden biri yanlış girilmiş olabilir.");
                continue;
            }
            if (cornerSeenAt[piece] >= 0)
            {
                result.Errors.Add($"{place} ({colors}): aynı köşe parçası " +
                    $"{CubieDefinitions.TurkishPositionName(CubieDefinitions.CornerNames[cornerSeenAt[piece]])} " +
                    "köşesinde de görünüyor. Bir parça iki kez girilmiş.");
                continue;
            }
            cornerSeenAt[piece] = slot;
            cornerPermutation[slot] = piece;
            cornerOrientation[slot] = orientation;
        }

        // 4. Kenarlar
        var edgePermutation = new int[12];
        var edgeOrientation = new int[12];
        var edgeSeenAt = new int[12];
        Array.Fill(edgeSeenAt, -1);
        for (int slot = 0; slot < 12; slot++)
        {
            int[] facelets = CubieDefinitions.EdgeFacelets[slot];
            Face a = faceOfFacelet[facelets[0]];
            Face b = faceOfFacelet[facelets[1]];
            string place = $"{CubieDefinitions.TurkishPositionName(CubieDefinitions.EdgeNames[slot])} kenarı";
            string colors = ColorList(cube, facelets);

            int piece = -1, orientation = 0;
            for (int e = 0; e < 12; e++)
            {
                Face[] ef = CubieDefinitions.EdgeFaces[e];
                if (ef[0] == a && ef[1] == b) { piece = e; orientation = 0; break; }
                if (ef[0] == b && ef[1] == a) { piece = e; orientation = 1; break; }
            }

            if (piece < 0)
            {
                result.Errors.Add($"{place} ({colors}): böyle bir kenar parçası yoktur " +
                                  "(ör. karşılıklı yüzlerin renkleri aynı kenarda olamaz).");
                continue;
            }
            if (edgeSeenAt[piece] >= 0)
            {
                result.Errors.Add($"{place} ({colors}): aynı kenar parçası " +
                    $"{CubieDefinitions.TurkishPositionName(CubieDefinitions.EdgeNames[edgeSeenAt[piece]])} " +
                    "kenarında da görünüyor. Bir parça iki kez girilmiş.");
                continue;
            }
            edgeSeenAt[piece] = slot;
            edgePermutation[slot] = piece;
            edgeOrientation[slot] = orientation;
        }

        if (!result.IsValid) return result;

        // 5. Köşe burulması
        if (cornerOrientation.Sum() % 3 != 0)
            result.Errors.Add("Bir köşe parçası yerinde burulmuş görünüyor (köşe yönelimlerinin toplamı 3'ün katı değil). " +
                              "Yasal hamlelerle bu duruma ulaşılamaz; bir köşenin renklerini kontrol edin.");

        // 6. Kenar ters dönmesi
        if (edgeOrientation.Sum() % 2 != 0)
            result.Errors.Add("Bir kenar parçası ters çevrilmiş görünüyor (kenar yönelimlerinin toplamı tek). " +
                              "Yasal hamlelerle bu duruma ulaşılamaz; bir kenarın iki rengini kontrol edin.");

        // 7. Permütasyon paritesi
        if (Parity(cornerPermutation) != Parity(edgePermutation))
            result.Errors.Add("Parça yerleşimi tutarsız: iki parça yer değiştirmiş gibi görünüyor " +
                              "(köşe ve kenar permütasyon paritesi farklı). Yasal hamlelerle bu duruma ulaşılamaz.");

        return result;
    }

    private static void AddCenterSchemeWarnings(CubeState cube, ValidationResult result)
    {
        foreach (var (a, b) in new[] { (Face.U, Face.D), (Face.R, Face.L), (Face.F, Face.B) })
        {
            CubeColor ca = cube.CenterColor(a), cb = cube.CenterColor(b);
            if (CubeColorInfo.StandardOpposite(ca) != cb)
            {
                result.Warnings.Add(
                    $"{FaceInfo.TurkishName(a)} ({CubeColorInfo.TurkishName(ca)}) ve {FaceInfo.TurkishName(b)} " +
                    $"({CubeColorInfo.TurkishName(cb)}) merkezleri standart düzende karşılıklı değildir " +
                    "(beyaz-sarı, yeşil-mavi, kırmızı-turuncu). Küpünüz farklı bir renk düzeninde değilse merkezleri kontrol edin.");
                return;
            }
        }
    }

    private static string ColorList(CubeState cube, int[] facelets) =>
        string.Join("/", facelets.Select(i => CubeColorInfo.TurkishName(cube[i])));

    /// <summary>Permütasyondaki ters sıralı çift sayısının paritesi (0 = çift, 1 = tek).</summary>
    private static int Parity(int[] permutation)
    {
        int inversions = 0;
        for (int i = 0; i < permutation.Length; i++)
            for (int j = i + 1; j < permutation.Length; j++)
                if (permutation[i] > permutation[j]) inversions++;
        return inversions % 2;
    }
}
