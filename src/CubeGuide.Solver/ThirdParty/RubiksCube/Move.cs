namespace RubiksCube;

/// <summary>The six faces of the cube, in the standard URFDLB order.</summary>
public enum Face
{
    U, R, F, D, L, B,
}

/// <summary>
/// A face turn in Singmaster notation: <c>R</c> (clockwise quarter turn),
/// <c>R2</c> (half turn) or <c>R'</c> (counter-clockwise quarter turn).
/// </summary>
/// <param name="Face">The face being turned.</param>
/// <param name="Turns">Number of clockwise quarter turns: 1, 2 or 3.</param>
public readonly record struct Move(Face Face, int Turns)
{
    /// <summary>Total number of distinct face turns (6 faces x 3 amounts).</summary>
    public const int Count = 18;

    /// <summary>Index of this move in the 0..17 range used by the lookup tables.</summary>
    internal int Index => (int)Face * 3 + Turns - 1;

    internal static Move FromIndex(int index) => new((Face)(index / 3), index % 3 + 1);

    /// <summary>The move that undoes this one.</summary>
    public Move Inverse => this with { Turns = 4 - Turns };

    public override string ToString() => Face + Turns switch
    {
        1 => "",
        2 => "2",
        _ => "'",
    };

    /// <summary>Parses a single move such as <c>R</c>, <c>U2</c> or <c>F'</c>.</summary>
    /// <exception cref="FormatException">The token is not a valid move.</exception>
    public static Move Parse(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var t = token.Trim().Replace('’', '\'');
        int faceIndex = t.Length == 0 ? -1 : "URFDLB".IndexOf(t[0]);
        if (faceIndex < 0)
        {
            throw new FormatException($"'{token}' is not a valid move. Use faces U, R, F, D, L, B.");
        }

        var face = (Face)faceIndex;

        int turns = t[1..] switch
        {
            "" => 1,
            "2" or "2'" => 2,
            "'" => 3,
            _ => throw new FormatException($"'{token}' is not a valid move. Use suffixes '', '2' or '''."),
        };
        return new Move(face, turns);
    }

    /// <summary>Parses a whitespace-separated sequence such as <c>"R U R' U'"</c>.</summary>
    public static IReadOnlyList<Move> ParseSequence(string sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        return sequence
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(Parse)
            .ToArray();
    }

    /// <summary>Formats a move sequence as a space-separated string.</summary>
    public static string Format(IEnumerable<Move> moves) => string.Join(' ', moves);
}
