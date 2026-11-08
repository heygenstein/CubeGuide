namespace CubeGuide.Core;

/// <summary>
/// Yalnızca geçerli hamlelerden rastgele karıştırma üretir; bu yüzden sonuç her zaman çözülebilirdir.
/// Gereksiz hamleleri önlemek için aynı yüz art arda gelmez (R R2 gibi) ve aynı eksende
/// üç hamle üst üste gelmez (R L R gibi; bu R2 L'ye eşittir).
/// </summary>
public static class Scrambler
{
    public static List<Move> Generate(int length, Random random)
    {
        var moves = new List<Move>(length);
        while (moves.Count < length)
        {
            var face = (Face)random.Next(6);
            int count = moves.Count;
            if (count >= 1 && moves[count - 1].Face == face) continue;
            if (count >= 2 && Axis(moves[count - 1].Face) == Axis(face) && Axis(moves[count - 2].Face) == Axis(face))
                continue;
            moves.Add(new Move(face, random.Next(1, 4)));
        }
        return moves;
    }

    /// <summary>U/D → 0, R/L → 1, F/B → 2 (enum sırası URFDLB olduğu için mod 3 yeterli).</summary>
    public static int Axis(Face face) => (int)face % 3;
}
