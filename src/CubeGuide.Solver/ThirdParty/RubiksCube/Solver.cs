using System.Diagnostics;

namespace RubiksCube;

/// <summary>A solution found by <see cref="Solver"/>.</summary>
/// <param name="Moves">The moves that solve the cube, in order.</param>
/// <param name="Phase1Length">How many of the moves belong to phase 1.</param>
/// <param name="Elapsed">Search time, not counting the one-time table build.</param>
public sealed record Solution(IReadOnlyList<Move> Moves, int Phase1Length, TimeSpan Elapsed)
{
    public int Length => Moves.Count;

    public override string ToString() => Move.Format(Moves);
}

/// <summary>
/// Solves a Rubik's Cube with Herbert Kociemba's two-phase algorithm.
/// </summary>
/// <remarks>
/// <para>
/// Phase 1 turns the cube into a state of the subgroup G1 = &lt;U, D, R2, L2, F2, B2&gt;:
/// every corner and edge correctly oriented and the four middle-layer edges in the
/// middle layer. Phase 2 then solves the cube using only moves that stay inside G1.
/// </para>
/// <para>
/// Each phase is an IDA* search guided by precomputed pruning tables. Phase 1
/// solutions are tried from shortest to longest, each followed by the shortest phase 2
/// that fits in the move budget. Once a solution is found, the search keeps going for
/// a short while (<c>optimizeFor</c>) looking for a shorter one, and returns the best.
/// </para>
/// </remarks>
public static class Solver
{
    /// <summary>
    /// Default length limit. Any cube can be solved in 20 moves; asking for 21 or
    /// fewer keeps searches fast while still giving near-optimal solutions.
    /// </summary>
    public const int DefaultMaxLength = 21;

    /// <summary>Default time limit for a single solve.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Default time spent looking for a shorter solution after the first one.</summary>
    public static readonly TimeSpan DefaultOptimizeTime = TimeSpan.FromMilliseconds(100);

    /// <summary>How long it took to build the lookup tables (built once, on first use).</summary>
    public static TimeSpan TableBuildTime => Tables.BuildTime;

    /// <summary>Builds the lookup tables now, so the first solve is not slowed down.</summary>
    public static void Warmup() => Tables.Initialize();

    /// <summary>Solves a cube given as a 54-character facelet string.</summary>
    /// <exception cref="InvalidCubeException">The string does not describe a solvable cube.</exception>
    /// <exception cref="TimeoutException">No solution within the limits was found in time.</exception>
    public static Solution Solve(
        string facelets,
        int maxLength = DefaultMaxLength,
        TimeSpan? timeout = null,
        TimeSpan? optimizeFor = null) =>
        Solve(CubieCube.FromFacelets(facelets), maxLength, timeout, optimizeFor);

    /// <summary>Solves a cube.</summary>
    /// <param name="cube">The cube to solve.</param>
    /// <param name="maxLength">Longest acceptable solution.</param>
    /// <param name="timeout">Total time limit for the search.</param>
    /// <param name="optimizeFor">
    /// How long to keep looking for a shorter solution after finding the first one.
    /// <see cref="TimeSpan.Zero"/> returns the first solution found.
    /// </param>
    /// <exception cref="InvalidCubeException">The cube is not solvable.</exception>
    /// <exception cref="TimeoutException">No solution within the limits was found in time.</exception>
    public static Solution Solve(
        CubieCube cube,
        int maxLength = DefaultMaxLength,
        TimeSpan? timeout = null,
        TimeSpan? optimizeFor = null)
    {
        ArgumentNullException.ThrowIfNull(cube);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxLength, Search.MaxDepth);
        cube.Verify();
        Tables.Initialize();

        var limit = timeout ?? DefaultTimeout;
        var search = new Search(cube, maxLength, limit, optimizeFor ?? DefaultOptimizeTime);
        var solution = search.Run()
            ?? throw new TimeoutException(search.TimedOut
                ? $"No solution of at most {maxLength} moves found within {limit.TotalSeconds:0.#} s."
                : $"The two-phase search found no solution of at most {maxLength} moves.");

        // Defensive check: the answer must really solve the cube.
        var check = cube.Clone();
        check.ApplyMoves(solution.Moves);
        if (!check.IsSolved)
            throw new InvalidOperationException("Internal error: the solution does not solve the cube.");

        return solution;
    }

    private sealed class Search(CubieCube cube, int maxLength, TimeSpan timeout, TimeSpan optimizeFor)
    {
        public const int MaxDepth = 30;

        /// <summary>
        /// Longest phase 2 that is worth trying. Long phase 2 searches are expensive and
        /// rarely pay off: it is cheaper to move on to a longer phase 1 instead.
        /// </summary>
        private const int MaxPhase2Length = 12;

        private readonly int[] _path = new int[MaxDepth + 1];
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private long _nodes;

        private int[]? _bestPath;
        private int _bestPhase1Length;
        private TimeSpan _deadline = timeout;

        public bool TimedOut { get; private set; }

        /// <summary>Length of the best solution so far, or int.MaxValue if none.</summary>
        private int BestLength => _bestPath?.Length ?? int.MaxValue;

        /// <summary>Longest solution still worth looking for.</summary>
        private int Budget => Math.Min(maxLength, BestLength - 1);

        public Solution? Run()
        {
            int twist = cube.Twist;
            int flip = cube.Flip;
            int slice = cube.Slice;

            try
            {
                for (int depth = Phase1Bound(twist, flip, slice); depth <= Budget; depth++)
                {
                    Phase1(twist, flip, slice, 0, depth);
                }
            }
            catch (OperationCanceledException)
            {
                TimedOut = _bestPath is null;
            }

            if (_bestPath is null) return null;

            var moves = _bestPath.Select(Move.FromIndex).ToArray();
            return new Solution(moves, _bestPhase1Length, _stopwatch.Elapsed);
        }

        private void CheckTime()
        {
            if ((++_nodes & 0xFFF) == 0 && _stopwatch.Elapsed > _deadline)
                throw new OperationCanceledException();
        }

        private static int Phase1Bound(int twist, int flip, int slice) => Math.Max(
            Tables.SliceTwistPrune[slice * Tables.NTwist + twist],
            Tables.SliceFlipPrune[slice * Tables.NFlip + flip]);

        private static int Phase2Bound(int cornerPerm, int edgePerm, int sliceSorted) => Math.Max(
            Tables.SliceSortedCornerPrune[sliceSorted * Tables.NPerm8 + cornerPerm],
            Tables.SliceSortedEdgePrune[sliceSorted * Tables.NPerm8 + edgePerm]);

        /// <summary>
        /// Skips move sequences that are obviously redundant: turning the same face twice
        /// in a row, or turning opposite faces in both orders (U D is the same as D U).
        /// </summary>
        private static bool IsAllowed(int previousMove, int move)
        {
            if (previousMove < 0) return true;
            int face = move / 3, previousFace = previousMove / 3;
            return face != previousFace && face != previousFace - 3;
        }

        /// <summary>Searches phase 1 sequences of exactly <paramref name="movesLeft"/> more moves.</summary>
        private void Phase1(int twist, int flip, int slice, int depth, int movesLeft)
        {
            if (movesLeft == 0)
            {
                if (twist != 0 || flip != 0 || slice != 0) return;

                // If the last move is itself a phase 2 move, a shorter phase 1 already
                // reached G1 and has been tried, so skip this duplicate.
                if (depth > 0 && Array.IndexOf(Tables.Phase2Moves, _path[depth - 1]) >= 0) return;

                Phase2Start(depth);
                return;
            }

            CheckTime();

            int previous = depth > 0 ? _path[depth - 1] : -1;
            for (int move = 0; move < Move.Count; move++)
            {
                if (!IsAllowed(previous, move)) continue;

                int nextTwist = Tables.TwistMove[twist * Move.Count + move];
                int nextFlip = Tables.FlipMove[flip * Move.Count + move];
                int nextSlice = Tables.SliceMove[slice * Move.Count + move];

                if (Phase1Bound(nextTwist, nextFlip, nextSlice) >= movesLeft) continue;

                _path[depth] = move;
                Phase1(nextTwist, nextFlip, nextSlice, depth + 1, movesLeft - 1);

                // A better solution may have made this phase 1 length too long to be useful.
                if (depth + movesLeft > Budget) return;
            }
        }

        private void Phase2Start(int phase1Length)
        {
            var g1Cube = cube.Clone();
            for (int i = 0; i < phase1Length; i++) g1Cube.ApplyMove(_path[i]);

            int cornerPerm = g1Cube.CornerPermutation;
            int edgePerm = g1Cube.UdEdgePermutation;
            int sliceSorted = g1Cube.SliceSorted;

            int budget = Math.Min(Budget - phase1Length, MaxPhase2Length);
            for (int depth = Phase2Bound(cornerPerm, edgePerm, sliceSorted); depth <= budget; depth++)
            {
                if (Phase2(cornerPerm, edgePerm, sliceSorted, phase1Length, depth))
                {
                    bool first = _bestPath is null;
                    _bestPath = _path[..(phase1Length + depth)];
                    _bestPhase1Length = phase1Length;

                    // Found one: from now on only look for shorter solutions, for a little while.
                    if (first)
                    {
                        var optimizeDeadline = _stopwatch.Elapsed + optimizeFor;
                        if (optimizeDeadline < _deadline) _deadline = optimizeDeadline;
                    }

                    if (_stopwatch.Elapsed > _deadline) throw new OperationCanceledException();
                    return;
                }
            }
        }

        private bool Phase2(int cornerPerm, int edgePerm, int sliceSorted, int depth, int movesLeft)
        {
            if (movesLeft == 0) return cornerPerm == 0 && edgePerm == 0 && sliceSorted == 0;

            CheckTime();

            int previous = depth > 0 ? _path[depth - 1] : -1;
            foreach (int move in Tables.Phase2Moves)
            {
                if (!IsAllowed(previous, move)) continue;

                int nextCorner = Tables.CornerPermMove[cornerPerm * Move.Count + move];
                int nextEdge = Tables.UdEdgePermMove[edgePerm * Move.Count + move];
                int nextSlice = Tables.SliceSortedMove[sliceSorted * Move.Count + move];

                if (Phase2Bound(nextCorner, nextEdge, nextSlice) >= movesLeft) continue;

                _path[depth] = move;
                if (Phase2(nextCorner, nextEdge, nextSlice, depth + 1, movesLeft - 1)) return true;
            }

            return false;
        }
    }
}
