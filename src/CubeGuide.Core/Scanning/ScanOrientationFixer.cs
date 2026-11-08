namespace CubeGuide.Core.Scanning;

/// <summary>Yön düzeltme sonucu: hangi yüzün kaç kez (saat yönünde 90°) döndürüldüğü.</summary>
public sealed record OrientationFix(CubeState Cube, int[] QuarterTurnsPerFace)
{
    public int RotatedFaceCount => QuarterTurnsPerFace.Count(t => t != 0);
}

/// <summary>
/// Kamerayla taramada en sık yapılan hata: bir yüzü kameraya YAN tutmak (ör. 90° döndürülmüş).
/// Renkler doğru okunur ama yerleri dönmüştür; küp bu yüzden "geçersiz" çıkar.
///
/// Çözüm: Her yüzün 4 olası yönü denenir (4⁶ = 4096 birleşim) ve küpü geçerli yapan birleşimler aranır.
/// Merkezler dönmediği ve her yüzün kenar/köşe renkleri komşularıyla uyuşmak zorunda olduğu için,
/// pratikte yalnızca gerçek yerleşim geçerli çıkar. Birden fazla eşit derecede iyi seçenek varsa
/// otomatik karar VERİLMEZ (yanlış düzeltme yapmamak için); kullanıcı elle düzeltir.
/// </summary>
public static class ScanOrientationFixer
{
    /// <summary>
    /// Küp zaten geçerliyse null. Geçersizse ve tek bir "en az döndürmeli" geçerli yerleşim varsa onu döndürür.
    /// </summary>
    public static OrientationFix? TryFix(CubeState scanned)
    {
        if (CubeValidator.Validate(scanned).IsValid) return null;
        // Renk sayıları veya merkezler bozuksa yön değiştirmek düzeltemez; boşuna arama.
        if (!HasNineOfEachAndDistinctCenters(scanned)) return null;

        OrientationFix? best = null;
        int bestCost = int.MaxValue;
        bool tie = false;
        var turns = new int[6];
        for (int combination = 1; combination < 4096; combination++)
        {
            int cost = 0;
            for (int f = 0; f < 6; f++)
            {
                turns[f] = (combination >> (2 * f)) & 3;
                if (turns[f] != 0) cost++;
            }
            if (cost > bestCost) continue;

            CubeState candidate = Rotate(scanned, turns);
            if (!CubeValidator.Validate(candidate).IsValid) continue;

            if (cost < bestCost)
            {
                bestCost = cost;
                best = new OrientationFix(candidate, (int[])turns.Clone());
                tie = false;
            }
            else
            {
                tie = true; // aynı sayıda döndürmeyle başka bir geçerli yerleşim de var: belirsiz
            }
        }
        return tie ? null : best;
    }

    /// <summary>Her yüzün 9 karesini, yüz kendi merkezi etrafında saat yönünde turns[f] × 90° dönmüş gibi yeniden dizer.</summary>
    public static CubeState Rotate(CubeState cube, IReadOnlyList<int> turns)
    {
        var result = cube.Clone();
        foreach (Face face in FaceInfo.All)
        {
            var nine = Enumerable.Range(0, 9).Select(i => cube[(int)face * 9 + i]).ToArray();
            for (int t = 0; t < turns[(int)face]; t++)
                nine = ScanSession.RotateClockwise(nine);
            for (int i = 0; i < 9; i++)
                result[(int)face * 9 + i] = nine[i];
        }
        return result;
    }

    /// <summary>Aynı dönüşümü belirsizlik işaretlerine de uygular (işaretler doğru karede kalsın).</summary>
    public static bool[] RotateFlags(bool[] flags, IReadOnlyList<int> turns)
    {
        var result = (bool[])flags.Clone();
        foreach (Face face in FaceInfo.All)
        {
            var nine = Enumerable.Range(0, 9).Select(i => flags[(int)face * 9 + i]).ToArray();
            for (int t = 0; t < turns[(int)face]; t++)
                nine = ScanSession.RotateClockwise(nine);
            for (int i = 0; i < 9; i++)
                result[(int)face * 9 + i] = nine[i];
        }
        return result;
    }

    private static bool HasNineOfEachAndDistinctCenters(CubeState cube) =>
        CubeColorInfo.All.All(c => cube.Facelets.Count(x => x == c) == 9) &&
        FaceInfo.All.Select(cube.CenterColor).Distinct().Count() == 6;
}
