namespace CubeGuide.Core.Scanning;

/// <summary>
/// Yerleşim sonucu.
///  - <see cref="SourceOfFace"/>[f]: f yüzüne hangi tarama yuvasının (o adımda çekilen yüzün) verisi gelir.
///  - <see cref="QuarterTurnsPerFace"/>[f]: o veri yerine konunca kaç kez saat yönünde 90° döndürülür.
/// </summary>
public sealed record OrientationFix(CubeState Cube, Face[] SourceOfFace, int[] QuarterTurnsPerFace)
{
    public int RotatedFaceCount => QuarterTurnsPerFace.Count(t => t != 0);

    /// <summary>Yeri değişen yüz sayısı (beklenen tarama sırasından farklı gösterilen yüzler).</summary>
    public int MovedFaceCount => FaceInfo.All.Count(f => SourceOfFace[(int)f] != f);

    /// <summary>Yan yüzler (R ↔ L) ters sırayla gösterilmiş: küp önerilenin tersi yöne çevrilmiş.</summary>
    public bool SidesReversed => SourceOfFace[(int)Face.R] == Face.L && SourceOfFace[(int)Face.L] == Face.R;

    /// <summary>Üst ve alt yüz birbirinin yerine gösterilmiş.</summary>
    public bool TopBottomSwapped => SourceOfFace[(int)Face.U] == Face.D && SourceOfFace[(int)Face.D] == Face.U;

    /// <summary>Aynı yerleştirmeyi herhangi bir yüz-başına-9 veriye uygular (ölçümler, belirsizlik işaretleri...).</summary>
    public T[] Apply<T>(IReadOnlyList<T> facelets) => ScanOrientationFixer.Arrange(facelets, SourceOfFace, QuarterTurnsPerFace);
}

/// <summary>
/// Yüzlerin küpteki YERİNİ ve YÖNÜNÜ parça renklerinden bulur. Böylece kullanıcı altı yüzü istediği sırada ve
/// istediği yönde gösterebilir; yalnızca altı farklı yüz göstermesi yeter.
///
/// Neden gerekli? Gerçek taramalarda (2026-11-11) renkler 54/54 doğru okundu ama küp geçersiz çıktı: kullanıcı
/// kameraya baktığı için "sola çevir"i ters yönde yaptı (sağ ↔ sol), üst/alt yüzleri yan tuttu. Açık renkli
/// (pastel) küpte "kırmızı merkezli yüzü göster" gibi yönergeler de anlamsızdır: merkezlerin adı yoktur.
///
/// Arama: İlk çekilen yüz ön yüz (F) olarak sabittir (kullanıcı küpü böyle tutar; çözümde de ön yüz odur).
/// Kalan beş yüz beş yuvaya yerleştirilir (5! = 120) ve her yüzün 4 yönü denenir (4⁶ = 4096): ≈ 490 000 aday.
/// Her aday önce HIZLI elenir (kenar ve köşe parçalarının renkleri: aynı renk iki kez olamaz, karşılıklı iki
/// merkezin rengi aynı parçada olamaz, aynı kenar iki kez olamaz); kalan birkaç aday tam doğrulamadan geçer.
///
/// Gerçek bir küpün doğru taranmış altı yüzü için geçerli yerleşimler, küpün ön yüz ekseni etrafındaki 4
/// duruşudur (hepsi fiziksel olarak aynı küp). En az değişiklik isteyen (yeri değişen + döndürülen yüz sayısı)
/// seçilir; böylece önerilen sırayla taranmış küp aynen kalır.
/// </summary>
public static class ScanOrientationFixer
{
    private static readonly Face[] Identity = [Face.U, Face.R, Face.F, Face.D, Face.L, Face.B];
    private static readonly Face[] OtherSlots = [Face.U, Face.R, Face.D, Face.L, Face.B];

    /// <summary>
    /// Küp zaten geçerliyse null. Geçersizse ve yüzler başka bir yerleşimle geçerli bir küp oluşturuyorsa,
    /// en az değişiklikli yerleşimi döndürür; hiçbiri geçerli değilse (ör. bir renk yanlış okunmuşsa) null.
    /// </summary>
    public static OrientationFix? TryFix(CubeState scanned)
    {
        if (CubeValidator.Validate(scanned).IsValid) return null;
        // Renk sayıları veya merkezler bozuksa yerleşim değiştirmek düzeltemez; boşuna arama.
        if (!HasNineOfEachAndDistinctCenters(scanned)) return null;

        // Her yuvanın 4 yönü önceden hesaplanır: rotated[yuva][dönüş][kare].
        var rotated = new CubeColor[6][][];
        foreach (Face slot in FaceInfo.All)
        {
            rotated[(int)slot] = new CubeColor[4][];
            CubeColor[] nine = Enumerable.Range(0, 9).Select(i => scanned[(int)slot * 9 + i]).ToArray();
            for (int t = 0; t < 4; t++)
            {
                rotated[(int)slot][t] = nine;
                nine = ScanSession.RotateClockwise(nine);
            }
        }

        OrientationFix? best = null;
        int bestCost = int.MaxValue;
        var source = new Face[6];
        var turns = new int[6];
        var facelets = new CubeColor[FaceletGeometry.FaceletCount];
        source[(int)Face.F] = Face.F;

        foreach (Face[] order in Permutations(OtherSlots))
        {
            int moved = 0;
            for (int k = 0; k < OtherSlots.Length; k++)
            {
                source[(int)OtherSlots[k]] = order[k];
                if (order[k] != OtherSlots[k]) moved++;
            }
            if (moved > bestCost) continue;

            for (int combination = 0; combination < 4096; combination++)
            {
                int cost = moved;
                for (int f = 0; f < 6; f++)
                {
                    turns[f] = (combination >> (2 * f)) & 3;
                    if (turns[f] != 0) cost++;
                }
                if (cost == 0 || cost >= bestCost) continue; // eşit bedel: ilk bulunan kalır (aynı küpün başka duruşu)

                for (int f = 0; f < 6; f++)
                    Array.Copy(rotated[(int)source[f]][turns[f]], 0, facelets, f * 9, 9);
                if (!PiecesLookPossible(facelets)) continue;

                var candidate = new CubeState();
                for (int i = 0; i < facelets.Length; i++) candidate[i] = facelets[i];
                if (!CubeValidator.Validate(candidate).IsValid) continue;

                bestCost = cost;
                best = new OrientationFix(candidate, (Face[])source.Clone(), (int[])turns.Clone());
            }
        }
        return best;
    }

    /// <summary>
    /// Hızlı ön eleme (tam doğrulamadan ≈ yüzlerce kat ucuz): her kenar ve köşe parçasında renkler farklı olmalı,
    /// karşılıklı iki merkezin rengi aynı parçada bulunmamalı ve aynı kenar parçası iki kez görünmemeli.
    /// </summary>
    private static bool PiecesLookPossible(CubeColor[] facelets)
    {
        Span<CubeColor> opposite = stackalloc CubeColor[8];
        foreach (Face face in FaceInfo.All)
            opposite[(int)facelets[(int)face * 9 + 4]] = facelets[(int)OppositeOf(face) * 9 + 4];

        int seenEdges = 0; // 6×6 renk çifti → bit
        foreach (int[] edge in CubieDefinitions.EdgeFacelets)
        {
            CubeColor a = facelets[edge[0]], b = facelets[edge[1]];
            if (a == b || opposite[(int)a] == b) return false;
            int lo = Math.Min((int)a, (int)b), hi = Math.Max((int)a, (int)b);
            int bit = 1 << (lo * 6 + hi - 7);
            if ((seenEdges & bit) != 0) return false;
            seenEdges |= bit;
        }
        foreach (int[] corner in CubieDefinitions.CornerFacelets)
        {
            CubeColor a = facelets[corner[0]], b = facelets[corner[1]], c = facelets[corner[2]];
            if (a == b || b == c || a == c) return false;
            if (opposite[(int)a] == b || opposite[(int)b] == c || opposite[(int)a] == c) return false;
        }
        return true;
    }

    private static Face OppositeOf(Face face) => face switch
    {
        Face.U => Face.D,
        Face.D => Face.U,
        Face.R => Face.L,
        Face.L => Face.R,
        Face.F => Face.B,
        _ => Face.F,
    };

    private static IEnumerable<Face[]> Permutations(Face[] items)
    {
        var current = (Face[])items.Clone();
        return Permute(current, 0);

        static IEnumerable<Face[]> Permute(Face[] a, int k)
        {
            if (k == a.Length)
            {
                yield return a;
                yield break;
            }
            for (int i = k; i < a.Length; i++)
            {
                (a[k], a[i]) = (a[i], a[k]);
                foreach (var p in Permute(a, k + 1)) yield return p;
                (a[k], a[i]) = (a[i], a[k]);
            }
        }
    }

    /// <summary>
    /// 54 kareyi yeniden dizer: f yüzüne source[f] yuvasının 9 karesi, saat yönünde turns[f] × 90° döndürülerek gelir.
    /// </summary>
    public static T[] Arrange<T>(IReadOnlyList<T> facelets, IReadOnlyList<Face> source, IReadOnlyList<int> turns)
    {
        var result = new T[FaceletGeometry.FaceletCount];
        foreach (Face face in FaceInfo.All)
        {
            int from = (int)source[(int)face] * 9;
            T[] nine = Enumerable.Range(0, 9).Select(i => facelets[from + i]).ToArray();
            for (int t = 0; t < turns[(int)face]; t++)
                nine = ScanSession.RotateClockwise(nine);
            for (int i = 0; i < 9; i++)
                result[(int)face * 9 + i] = nine[i];
        }
        return result;
    }

    /// <summary>Her yüzün 9 karesini, yüz kendi merkezi etrafında saat yönünde turns[f] × 90° dönmüş gibi yeniden dizer.</summary>
    public static CubeState Rotate(CubeState cube, IReadOnlyList<int> turns) => ToState(Arrange(cube.Facelets, Identity, turns));

    /// <summary>Yüzlerin yerini değiştirir (döndürmeden): f yüzüne source[f] yüzünün kareleri gelir. Testler için.</summary>
    public static CubeState Move(CubeState cube, IReadOnlyList<Face> source) => ToState(Arrange(cube.Facelets, source, new int[6]));

    private static CubeState ToState(CubeColor[] facelets)
    {
        var result = new CubeState();
        for (int i = 0; i < facelets.Length; i++) result[i] = facelets[i];
        return result;
    }

    private static bool HasNineOfEachAndDistinctCenters(CubeState cube) =>
        CubeColorInfo.All.All(c => cube.Facelets.Count(x => x == c) == 9) &&
        FaceInfo.All.Select(cube.CenterColor).Distinct().Count() == 6;
}
