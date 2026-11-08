using System.Diagnostics;

namespace RubiksCube;

/// <summary>
/// Move tables (how each coordinate changes under each move) and pruning tables
/// (a lower bound on the number of moves left) for both phases. They are built once,
/// the first time the solver runs, and take about 7 MB of memory.
/// </summary>
internal static class Tables
{
    public const int NTwist = 2187;       // 3^7 corner orientations
    public const int NFlip = 2048;        // 2^11 edge orientations
    public const int NSlice = 495;        // C(12,4) positions of the middle-layer edges
    public const int NPerm8 = 40320;      // 8! corner / U-D edge permutations
    public const int NSliceSorted = 24;   // 4! middle-layer edge permutations

    /// <summary>All 18 face turns, as indices 0..17.</summary>
    public static readonly int[] AllMoves = Enumerable.Range(0, Move.Count).ToArray();

    /// <summary>
    /// Moves that keep the cube inside the subgroup G1 = &lt;U, D, R2, L2, F2, B2&gt;:
    /// U, U2, U', R2, F2, D, D2, D', L2, B2.
    /// </summary>
    public static readonly int[] Phase2Moves = [0, 1, 2, 4, 7, 9, 10, 11, 13, 16];

    // Phase 1 move tables.
    public static readonly ushort[] TwistMove;
    public static readonly ushort[] FlipMove;
    public static readonly ushort[] SliceMove;

    // Phase 2 move tables (only the entries for phase 2 moves are filled in).
    public static readonly ushort[] CornerPermMove;
    public static readonly ushort[] UdEdgePermMove;
    public static readonly ushort[] SliceSortedMove;

    // Pruning tables: exact distance to the goal in a projection of the cube.
    public static readonly sbyte[] SliceTwistPrune;
    public static readonly sbyte[] SliceFlipPrune;
    public static readonly sbyte[] SliceSortedCornerPrune;
    public static readonly sbyte[] SliceSortedEdgePrune;

    /// <summary>How long it took to build all the tables.</summary>
    public static readonly TimeSpan BuildTime;

    static Tables()
    {
        var stopwatch = Stopwatch.StartNew();

        TwistMove = BuildMoveTable(NTwist, c => c.Twist, AllMoves);
        FlipMove = BuildMoveTable(NFlip, c => c.Flip, AllMoves);
        SliceMove = BuildMoveTable(NSlice, c => c.Slice, AllMoves);

        CornerPermMove = BuildMoveTable(NPerm8, c => c.CornerPermutation, Phase2Moves);
        UdEdgePermMove = BuildMoveTable(NPerm8, c => c.UdEdgePermutation, Phase2Moves);
        SliceSortedMove = BuildMoveTable(NSliceSorted, c => c.SliceSorted, Phase2Moves);

        SliceTwistPrune = BuildPruneTable(NSlice, NTwist, SliceMove, TwistMove, AllMoves);
        SliceFlipPrune = BuildPruneTable(NSlice, NFlip, SliceMove, FlipMove, AllMoves);
        SliceSortedCornerPrune = BuildPruneTable(NSliceSorted, NPerm8, SliceSortedMove, CornerPermMove, Phase2Moves);
        SliceSortedEdgePrune = BuildPruneTable(NSliceSorted, NPerm8, SliceSortedMove, UdEdgePermMove, Phase2Moves);

        BuildTime = stopwatch.Elapsed;
    }

    /// <summary>Forces the tables to be built now instead of on the first solve.</summary>
    public static void Initialize()
    {
        // Touching any member runs the static constructor.
    }

    /// <summary>
    /// Builds a move table by breadth-first search from the solved cube: every
    /// coordinate value gets a representative cube, and each move is applied to it.
    /// This avoids having to write a "coordinate to cube" function for every coordinate.
    /// </summary>
    private static ushort[] BuildMoveTable(int size, Func<CubieCube, int> coordinate, int[] moves)
    {
        var table = new ushort[size * Move.Count];
        Array.Fill(table, ushort.MaxValue);

        var representative = new CubieCube?[size];
        var queue = new Queue<int>();

        var solved = new CubieCube();
        int start = coordinate(solved);
        representative[start] = solved;
        queue.Enqueue(start);
        int discovered = 1;

        while (queue.Count > 0)
        {
            int value = queue.Dequeue();
            var cube = representative[value]!;

            foreach (int move in moves)
            {
                var next = cube.Clone();
                next.ApplyMove(move);
                int nextValue = coordinate(next);
                table[value * Move.Count + move] = (ushort)nextValue;

                if (representative[nextValue] is null)
                {
                    representative[nextValue] = next;
                    queue.Enqueue(nextValue);
                    discovered++;
                }
            }
        }

        if (discovered != size)
            throw new InvalidOperationException($"Move table reached {discovered} of {size} coordinate values.");

        return table;
    }

    /// <summary>
    /// Builds a pruning table over the pair of coordinates (a, b) by breadth-first
    /// search from the goal (0, 0). Entry a * sizeB + b is the minimum number of moves
    /// needed to bring both coordinates back to 0.
    /// </summary>
    private static sbyte[] BuildPruneTable(int sizeA, int sizeB, ushort[] moveA, ushort[] moveB, int[] moves)
    {
        int total = sizeA * sizeB;
        var table = new sbyte[total];
        Array.Fill(table, (sbyte)-1);
        table[0] = 0;

        int filled = 1;
        for (sbyte depth = 0; filled < total; depth++)
        {
            int added = 0;
            for (int index = 0; index < total; index++)
            {
                if (table[index] != depth) continue;

                int a = index / sizeB;
                int b = index % sizeB;
                foreach (int move in moves)
                {
                    int next = moveA[a * Move.Count + move] * sizeB + moveB[b * Move.Count + move];
                    if (table[next] < 0)
                    {
                        table[next] = (sbyte)(depth + 1);
                        added++;
                    }
                }
            }

            if (added == 0)
                throw new InvalidOperationException("Pruning table has unreachable entries.");
            filled += added;
        }

        return table;
    }
}
