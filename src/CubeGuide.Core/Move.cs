namespace CubeGuide.Core;

/// <summary>
/// Tek bir yüz dönüşü.
/// <see cref="QuarterTurns"/>: 1 = saat yönünde 90° (R), 2 = 180° (R2), 3 = saat yönünün tersine 90° (R').
/// "Saat yönü", döndürülen yüze dışarıdan doğrudan bakan bir gözlemciye göre tanımlıdır.
/// </summary>
public readonly record struct Move
{
    public Face Face { get; }
    public int QuarterTurns { get; }

    public Move(Face face, int quarterTurns)
    {
        if (quarterTurns is < 1 or > 3)
            throw new ArgumentOutOfRangeException(nameof(quarterTurns), "Çeyrek dönüş sayısı 1, 2 veya 3 olmalı.");
        Face = face;
        QuarterTurns = quarterTurns;
    }

    public bool IsClockwise => QuarterTurns == 1;
    public bool IsCounterClockwise => QuarterTurns == 3;
    public bool IsHalfTurn => QuarterTurns == 2;

    /// <summary>Bu hamleyi geri alan hamle: R ↔ R', R2 ↔ R2.</summary>
    public Move Inverse() => new(Face, 4 - QuarterTurns);

    public override string ToString() => QuarterTurns switch
    {
        1 => Face.ToString(),
        2 => Face + "2",
        _ => Face + "'",
    };

    public static Move Parse(string text)
    {
        if (TryParse(text, out var move)) return move;
        throw new FormatException($"Geçersiz hamle: \"{text}\". Örnek geçerli hamleler: R, R', R2.");
    }

    public static bool TryParse(string? text, out Move move)
    {
        move = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();

        // Büyük harf zorunlu: küçük harf (r, u ...) standart gösterimde "geniş" hamle anlamına gelir
        // ve bu sürümde desteklenmez; yanlışlıkla farklı bir hamle yapılmasın diye reddediyoruz.
        Face face;
        switch (text[0])
        {
            case 'U': face = Face.U; break;
            case 'R': face = Face.R; break;
            case 'F': face = Face.F; break;
            case 'D': face = Face.D; break;
            case 'L': face = Face.L; break;
            case 'B': face = Face.B; break;
            default: return false;
        }

        string suffix = text[1..];
        int turns;
        switch (suffix)
        {
            case "": case "1": turns = 1; break;
            case "2": case "2'": turns = 2; break;
            case "'": case "’": case "´": case "3": turns = 3; break;
            default: return false;
        }

        move = new Move(face, turns);
        return true;
    }
}
