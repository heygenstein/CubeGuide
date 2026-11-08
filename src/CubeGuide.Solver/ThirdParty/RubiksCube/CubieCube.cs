namespace RubiksCube;

/// <summary>
/// A cube described at the cubie level: where each of the 8 corners and 12 edges
/// is, and how it is twisted or flipped.
/// </summary>
/// <remarks>
/// Facelet strings use Kociemba's notation: 54 characters listing the U, R, F, D, L
/// and B faces in that order, each face read left to right, top to bottom, with every
/// sticker named after the face whose center has that color. A solved cube is
/// <c>UUUUUUUUURRRRRRRRRFFFFFFFFFDDDDDDDDDLLLLLLLLLBBBBBBBBB</c>.
/// </remarks>
public sealed class CubieCube : IEquatable<CubieCube>
{
    /// <summary>The facelet string of a solved cube.</summary>
    public const string SolvedFacelets =
        "UUUUUUUUURRRRRRRRRFFFFFFFFFDDDDDDDDDLLLLLLLLLBBBBBBBBB";

    // Corner positions/cubies: URF, UFL, ULB, UBR, DFR, DLF, DBL, DRB.
    // Edge positions/cubies:   UR, UF, UL, UB, DR, DF, DL, DB, FR, FL, BL, BR.
    private const int CornerCount = 8;
    private const int EdgeCount = 12;

    // Cp[i] = corner cubie sitting at position i, Co[i] = its twist (0..2).
    // Ep[i] = edge cubie sitting at position i,   Eo[i] = its flip (0..1).
    internal readonly int[] Cp = new int[CornerCount];
    internal readonly int[] Co = new int[CornerCount];
    internal readonly int[] Ep = new int[EdgeCount];
    internal readonly int[] Eo = new int[EdgeCount];

    /// <summary>Creates a solved cube.</summary>
    public CubieCube()
    {
        for (int i = 0; i < CornerCount; i++) Cp[i] = i;
        for (int i = 0; i < EdgeCount; i++) Ep[i] = i;
    }

    private CubieCube(int[] cp, int[] co, int[] ep, int[] eo)
    {
        cp.CopyTo(Cp, 0);
        co.CopyTo(Co, 0);
        ep.CopyTo(Ep, 0);
        eo.CopyTo(Eo, 0);
    }

    public CubieCube Clone() => new(Cp, Co, Ep, Eo);

    public bool IsSolved => Equals(new CubieCube());

    #region Facelet mapping

    private static int F(Face face, int n) => (int)face * 9 + n - 1;

    // The three stickers of each corner position, starting with the U/D sticker and
    // going clockwise.
    private static readonly int[][] CornerFacelet =
    [
        [F(Face.U, 9), F(Face.R, 1), F(Face.F, 3)],
        [F(Face.U, 7), F(Face.F, 1), F(Face.L, 3)],
        [F(Face.U, 1), F(Face.L, 1), F(Face.B, 3)],
        [F(Face.U, 3), F(Face.B, 1), F(Face.R, 3)],
        [F(Face.D, 3), F(Face.F, 9), F(Face.R, 7)],
        [F(Face.D, 1), F(Face.L, 9), F(Face.F, 7)],
        [F(Face.D, 7), F(Face.B, 9), F(Face.L, 7)],
        [F(Face.D, 9), F(Face.R, 9), F(Face.B, 7)],
    ];

    private static readonly int[][] EdgeFacelet =
    [
        [F(Face.U, 6), F(Face.R, 2)],
        [F(Face.U, 8), F(Face.F, 2)],
        [F(Face.U, 4), F(Face.L, 2)],
        [F(Face.U, 2), F(Face.B, 2)],
        [F(Face.D, 6), F(Face.R, 8)],
        [F(Face.D, 2), F(Face.F, 8)],
        [F(Face.D, 4), F(Face.L, 8)],
        [F(Face.D, 8), F(Face.B, 8)],
        [F(Face.F, 6), F(Face.R, 4)],
        [F(Face.F, 4), F(Face.L, 6)],
        [F(Face.B, 6), F(Face.L, 4)],
        [F(Face.B, 4), F(Face.R, 6)],
    ];

    private static readonly string[] CornerColor =
        ["URF", "UFL", "ULB", "UBR", "DFR", "DLF", "DBL", "DRB"];

    private static readonly string[] EdgeColor =
        ["UR", "UF", "UL", "UB", "DR", "DF", "DL", "DB", "FR", "FL", "BL", "BR"];

    private const string FaceLetters = "URFDLB";

    /// <summary>Converts this cube to a 54-character facelet string.</summary>
    public string ToFacelets()
    {
        var f = new char[54];
        for (int face = 0; face < 6; face++) f[face * 9 + 4] = FaceLetters[face];

        for (int i = 0; i < CornerCount; i++)
            for (int n = 0; n < 3; n++)
                f[CornerFacelet[i][(n + Co[i]) % 3]] = CornerColor[Cp[i]][n];

        for (int i = 0; i < EdgeCount; i++)
            for (int n = 0; n < 2; n++)
                f[EdgeFacelet[i][(n + Eo[i]) % 2]] = EdgeColor[Ep[i]][n];

        return new string(f);
    }

    /// <summary>
    /// Parses a facelet string and checks that it describes a real cube that can be
    /// solved (no missing or duplicated pieces, no twisted corner, no flipped edge and
    /// no single swapped pair).
    /// </summary>
    /// <exception cref="InvalidCubeException">The string does not describe a solvable cube.</exception>
    public static CubieCube FromFacelets(string facelets)
    {
        if (facelets is null) throw new InvalidCubeException("The cube string is empty.");
        var f = facelets.Trim().ToUpperInvariant();

        if (f.Length != 54)
            throw new InvalidCubeException($"A cube needs exactly 54 stickers, got {f.Length}.");

        foreach (char c in f)
        {
            if (!FaceLetters.Contains(c))
                throw new InvalidCubeException($"Invalid sticker '{c}'. Use only U, R, F, D, L and B.");
        }

        for (int face = 0; face < 6; face++)
        {
            char expected = FaceLetters[face];
            if (f[face * 9 + 4] != expected)
                throw new InvalidCubeException(
                    $"The center of face {expected} must be '{expected}', got '{f[face * 9 + 4]}'.");

            int count = f.Count(c => c == expected);
            if (count != 9)
                throw new InvalidCubeException($"Color {expected} appears {count} times instead of 9.");
        }

        var cube = new CubieCube();

        for (int i = 0; i < CornerCount; i++)
        {
            int ori = 0;
            while (ori < 3 && f[CornerFacelet[i][ori]] is not ('U' or 'D')) ori++;
            if (ori == 3)
                throw new InvalidCubeException($"The corner at position {CornerColor[i]} has no U or D sticker.");

            string colors = new([
                f[CornerFacelet[i][ori]],
                f[CornerFacelet[i][(ori + 1) % 3]],
                f[CornerFacelet[i][(ori + 2) % 3]],
            ]);

            int piece = Array.IndexOf(CornerColor, colors);
            if (piece < 0)
                throw new InvalidCubeException($"The corner at position {CornerColor[i]} ({colors}) does not exist.");

            cube.Cp[i] = piece;
            cube.Co[i] = ori;
        }

        for (int i = 0; i < EdgeCount; i++)
        {
            string colors = new([f[EdgeFacelet[i][0]], f[EdgeFacelet[i][1]]]);
            string flipped = new([colors[1], colors[0]]);

            int piece = Array.IndexOf(EdgeColor, colors);
            if (piece >= 0)
            {
                cube.Ep[i] = piece;
                cube.Eo[i] = 0;
                continue;
            }

            piece = Array.IndexOf(EdgeColor, flipped);
            if (piece < 0)
                throw new InvalidCubeException($"The edge at position {EdgeColor[i]} ({colors}) does not exist.");

            cube.Ep[i] = piece;
            cube.Eo[i] = 1;
        }

        cube.Verify();
        return cube;
    }

    /// <summary>Checks that this cube can be reached from the solved state by turning faces.</summary>
    /// <exception cref="InvalidCubeException">The cube is not solvable.</exception>
    public void Verify()
    {
        for (int piece = 0; piece < CornerCount; piece++)
        {
            int count = Cp.Count(p => p == piece);
            if (count != 1)
                throw new InvalidCubeException($"Corner {CornerColor[piece]} appears {count} times.");
        }

        for (int piece = 0; piece < EdgeCount; piece++)
        {
            int count = Ep.Count(p => p == piece);
            if (count != 1)
                throw new InvalidCubeException($"Edge {EdgeColor[piece]} appears {count} times.");
        }

        if (Co.Sum() % 3 != 0)
            throw new InvalidCubeException("A corner is twisted in place, so this cube cannot be solved.");

        if (Eo.Sum() % 2 != 0)
            throw new InvalidCubeException("An edge is flipped in place, so this cube cannot be solved.");

        if (Parity(Cp) != Parity(Ep))
            throw new InvalidCubeException("Two pieces are swapped, so this cube cannot be solved.");
    }

    private static int Parity(int[] perm)
    {
        int inversions = 0;
        for (int i = 0; i < perm.Length; i++)
            for (int j = i + 1; j < perm.Length; j++)
                if (perm[j] < perm[i]) inversions++;
        return inversions % 2;
    }

    #endregion

    #region Moves

    // The six clockwise quarter turns at cubie level.
    private static readonly CubieCube[] BasicMoves =
    [
        // U
        new([3, 0, 1, 2, 4, 5, 6, 7], [0, 0, 0, 0, 0, 0, 0, 0],
            [3, 0, 1, 2, 4, 5, 6, 7, 8, 9, 10, 11], [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        // R
        new([4, 1, 2, 0, 7, 5, 6, 3], [2, 0, 0, 1, 1, 0, 0, 2],
            [8, 1, 2, 3, 11, 5, 6, 7, 4, 9, 10, 0], [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        // F
        new([1, 5, 2, 3, 0, 4, 6, 7], [1, 2, 0, 0, 2, 1, 0, 0],
            [0, 9, 2, 3, 4, 8, 6, 7, 1, 5, 10, 11], [0, 1, 0, 0, 0, 1, 0, 0, 1, 1, 0, 0]),
        // D
        new([0, 1, 2, 3, 5, 6, 7, 4], [0, 0, 0, 0, 0, 0, 0, 0],
            [0, 1, 2, 3, 5, 6, 7, 4, 8, 9, 10, 11], [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        // L
        new([0, 2, 6, 3, 4, 1, 5, 7], [0, 1, 2, 0, 0, 2, 1, 0],
            [0, 1, 10, 3, 4, 5, 9, 7, 8, 2, 6, 11], [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        // B
        new([0, 1, 3, 7, 4, 5, 2, 6], [0, 0, 1, 2, 0, 0, 2, 1],
            [0, 1, 2, 11, 4, 5, 6, 10, 8, 9, 3, 7], [0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 1, 1]),
    ];

    /// <summary>Replaces this cube with this * <paramref name="b"/> (apply <paramref name="b"/> after this).</summary>
    private void Multiply(CubieCube b)
    {
        Span<int> cp = stackalloc int[CornerCount];
        Span<int> co = stackalloc int[CornerCount];
        for (int i = 0; i < CornerCount; i++)
        {
            cp[i] = Cp[b.Cp[i]];
            co[i] = (Co[b.Cp[i]] + b.Co[i]) % 3;
        }
        cp.CopyTo(Cp);
        co.CopyTo(Co);

        Span<int> ep = stackalloc int[EdgeCount];
        Span<int> eo = stackalloc int[EdgeCount];
        for (int i = 0; i < EdgeCount; i++)
        {
            ep[i] = Ep[b.Ep[i]];
            eo[i] = (Eo[b.Ep[i]] + b.Eo[i]) % 2;
        }
        ep.CopyTo(Ep);
        eo.CopyTo(Eo);
    }

    internal void ApplyMove(int moveIndex)
    {
        var basic = BasicMoves[moveIndex / 3];
        for (int t = 0; t <= moveIndex % 3; t++) Multiply(basic);
    }

    public void ApplyMove(Move move) => ApplyMove(move.Index);

    public void ApplyMoves(IEnumerable<Move> moves)
    {
        foreach (var move in moves) ApplyMove(move);
    }

    /// <summary>Creates a cube by applying a scramble such as <c>"R U R' U'"</c> to a solved cube.</summary>
    public static CubieCube FromMoves(string scramble)
    {
        var cube = new CubieCube();
        cube.ApplyMoves(Move.ParseSequence(scramble));
        return cube;
    }

    /// <summary>Creates a uniformly random solvable cube.</summary>
    public static CubieCube Random(Random rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        var cube = new CubieCube();
        rng.Shuffle(cube.Cp);
        rng.Shuffle(cube.Ep);

        // Corner and edge permutations must have the same parity.
        if (Parity(cube.Cp) != Parity(cube.Ep))
            (cube.Ep[0], cube.Ep[1]) = (cube.Ep[1], cube.Ep[0]);

        for (int i = 0; i < CornerCount - 1; i++) cube.Co[i] = rng.Next(3);
        cube.Co[CornerCount - 1] = (3 - cube.Co.Take(CornerCount - 1).Sum() % 3) % 3;

        for (int i = 0; i < EdgeCount - 1; i++) cube.Eo[i] = rng.Next(2);
        cube.Eo[EdgeCount - 1] = cube.Eo.Take(EdgeCount - 1).Sum() % 2;

        return cube;
    }

    #endregion

    #region Coordinates used by the two-phase algorithm

    /// <summary>Orientation of the corners: 0..2186 (3^7).</summary>
    internal int Twist
    {
        get
        {
            int twist = 0;
            for (int i = 0; i < CornerCount - 1; i++) twist = 3 * twist + Co[i];
            return twist;
        }
    }

    /// <summary>Orientation of the edges: 0..2047 (2^11).</summary>
    internal int Flip
    {
        get
        {
            int flip = 0;
            for (int i = 0; i < EdgeCount - 1; i++) flip = 2 * flip + Eo[i];
            return flip;
        }
    }

    /// <summary>
    /// Which 4 positions hold the middle-layer edges (FR, FL, BL, BR), ignoring their
    /// order: 0..494 (C(12,4)). 0 when they are all in the middle layer.
    /// </summary>
    internal int Slice
    {
        get
        {
            int slice = 0, found = 0;
            for (int j = EdgeCount - 1; j >= 0; j--)
            {
                if (Ep[j] >= 8)
                {
                    slice += Binomial(EdgeCount - 1 - j, found + 1);
                    found++;
                }
            }
            return slice;
        }
    }

    /// <summary>Permutation of the 8 corners: 0..40319.</summary>
    internal int CornerPermutation => Rank(Cp, 0, 8);

    /// <summary>Permutation of the 8 U/D-layer edges (only meaningful in phase 2): 0..40319.</summary>
    internal int UdEdgePermutation => Rank(Ep, 0, 8);

    /// <summary>Permutation of the 4 middle-layer edges (only meaningful in phase 2): 0..23.</summary>
    internal int SliceSorted => Rank(Ep, 8, 4);

    /// <summary>Lehmer rank of the permutation a[start..start+n]; only the relative order matters.</summary>
    private static int Rank(int[] a, int start, int n)
    {
        int rank = 0;
        for (int i = 0; i < n; i++)
        {
            int smaller = 0;
            for (int j = i + 1; j < n; j++)
                if (a[start + j] < a[start + i]) smaller++;
            rank = rank * (n - i) + smaller;
        }
        return rank;
    }

    private static int Binomial(int n, int k)
    {
        if (k < 0 || k > n) return 0;
        int result = 1;
        for (int i = 1; i <= k; i++) result = result * (n - k + i) / i;
        return result;
    }

    #endregion

    public bool Equals(CubieCube? other) =>
        other is not null
        && Cp.AsSpan().SequenceEqual(other.Cp)
        && Co.AsSpan().SequenceEqual(other.Co)
        && Ep.AsSpan().SequenceEqual(other.Ep)
        && Eo.AsSpan().SequenceEqual(other.Eo);

    public override bool Equals(object? obj) => Equals(obj as CubieCube);

    public override int GetHashCode() => ToFacelets().GetHashCode();

    public override string ToString() => ToFacelets();
}
