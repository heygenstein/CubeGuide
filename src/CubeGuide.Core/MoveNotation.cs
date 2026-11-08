namespace CubeGuide.Core;

/// <summary>Hamle dizilerini metne çevirme / metinden okuma yardımcıları.</summary>
public static class MoveNotation
{
    private static readonly char[] Separators = [' ', ',', '\t', '\r', '\n'];

    /// <summary>"R U R' U'" gibi bir metni hamle listesine çevirir. Hatalı parçada FormatException fırlatır.</summary>
    public static List<Move> ParseSequence(string text)
    {
        var moves = new List<Move>();
        foreach (string token in text.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Move.TryParse(token, out var move))
                throw new FormatException(
                    $"\"{token}\" tanınmadı. Kullanılabilecek hamleler: U D L R F B; ardından ' (ters) veya 2 (180°).");
            moves.Add(move);
        }
        return moves;
    }

    public static string Format(IEnumerable<Move> moves) => string.Join(" ", moves);

    /// <summary>Bir diziyi geri alan dizi: sırayı tersine çevir, her hamleyi tersle.</summary>
    public static List<Move> Invert(IEnumerable<Move> moves) =>
        moves.Reverse().Select(m => m.Inverse()).ToList();
}
