namespace CubeGuide.Core;

/// <summary>
/// Hamleleri, kullanıcının elindeki küpte uygulayabileceği açık Türkçe talimatlara çevirir.
/// Tüm talimatlar sabit bir tutuşa göre yazılır: ön yüz (F) kullanıcıya dönük, üst yüz (U) yukarıda.
/// </summary>
public static class MoveDescriber
{
    public const string HoldingInstruction = "Ön yüzü (F) kendine dönük, üst yüzü (U) yukarıda tut.";

    public static string Describe(Move move)
    {
        string face = $"{FaceInfo.TurkishName(move.Face).ToLowerInvariant()} yüzü ({move.Face})";
        string turn = move.QuarterTurns switch
        {
            1 => "saat yönünde 90°",
            2 => "180°",
            _ => "saat yönünün tersine 90°",
        };

        string viewpoint = move.Face is Face.F || move.IsHalfTurn
            ? ""
            : $" (yön, {FaceInfo.TurkishName(move.Face).ToLowerInvariant()} yüze doğrudan bakılarak tanımlanır)";

        string text = $"{HoldingInstruction} {Capitalize(face)} {turn} çevir{viewpoint}.";
        string hint = FrontViewHint(move);
        return hint.Length > 0 ? $"{text} {hint}" : text;
    }

    /// <summary>Ön yüzden bakan kullanıcı için hareketin nasıl görüneceği.</summary>
    private static string FrontViewHint(Move move)
    {
        if (move.IsHalfTurn) return "Yarım tur olduğu için hangi yöne çevirdiğin fark etmez.";

        // Saat yönündeki hareketin önden görünüşü; ters hamlede yön tersine döner.
        bool clockwise = move.IsClockwise;
        return move.Face switch
        {
            Face.R => clockwise ? "Önden bakınca sağ sütun yukarı doğru gider." : "Önden bakınca sağ sütun aşağı doğru gider.",
            Face.L => clockwise ? "Önden bakınca sol sütun aşağı doğru gider." : "Önden bakınca sol sütun yukarı doğru gider.",
            Face.U => clockwise ? "Önden bakınca üst sıra sola doğru gider." : "Önden bakınca üst sıra sağa doğru gider.",
            Face.D => clockwise ? "Önden bakınca alt sıra sağa doğru gider." : "Önden bakınca alt sıra sola doğru gider.",
            Face.F => clockwise ? "Ön yüz, sana göre saat yönünde döner." : "Ön yüz, sana göre saat yönünün tersine döner.",
            Face.B => clockwise
                ? "Önden bakınca bu, saat yönünün tersidir: arka katmanın üst sırası sola doğru gider."
                : "Önden bakınca bu, saat yönüdür: arka katmanın üst sırası sağa doğru gider.",
            _ => "",
        };
    }

    private static string Capitalize(string s) => char.ToUpper(s[0], new System.Globalization.CultureInfo("tr-TR")) + s[1..];
}
