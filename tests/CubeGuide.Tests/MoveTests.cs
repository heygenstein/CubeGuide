using CubeGuide.Core;

namespace CubeGuide.Tests;

public class MoveTests
{
    public static TheoryData<Face> AllFaces => new(FaceInfo.All);

    [Theory]
    [MemberData(nameof(AllFaces))]
    public void FourQuarterTurns_ReturnToStart(Face face)
    {
        var start = ScrambledCube(seed: 1);
        var cube = start.Clone();
        for (int i = 0; i < 4; i++) cube.ApplyMove(new Move(face, 1));
        Assert.Equal(start, cube);
    }

    [Theory]
    [MemberData(nameof(AllFaces))]
    public void QuarterTurn_ChangesState(Face face)
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(new Move(face, 1));
        Assert.NotEqual(CubeState.CreateSolved(), cube);
    }

    [Theory]
    [InlineData("R")] [InlineData("R'")] [InlineData("R2")]
    [InlineData("U")] [InlineData("U'")] [InlineData("D2")]
    [InlineData("L")] [InlineData("F'")] [InlineData("B")]
    public void MoveFollowedByInverse_CancelsOut(string notation)
    {
        var start = ScrambledCube(seed: 2);
        var cube = start.Clone();
        var move = Move.Parse(notation);
        cube.ApplyMove(move);
        cube.ApplyMove(move.Inverse());
        Assert.Equal(start, cube);
    }

    [Theory]
    [MemberData(nameof(AllFaces))]
    public void HalfTurnAndPrime_EqualRepeatedQuarterTurns(Face face)
    {
        var a = ScrambledCube(3); a.ApplyMove(new Move(face, 2));
        var b = ScrambledCube(3); b.ApplyMove(new Move(face, 1)); b.ApplyMove(new Move(face, 1));
        Assert.Equal(b, a);

        var c = ScrambledCube(3); c.ApplyMove(new Move(face, 3));
        var d = ScrambledCube(3); for (int i = 0; i < 3; i++) d.ApplyMove(new Move(face, 1));
        Assert.Equal(d, c);
    }

    [Fact]
    public void SequenceFollowedByInverseSequence_ReturnsToStart()
    {
        for (int seed = 0; seed < 50; seed++)
        {
            var sequence = Scrambler.Generate(30, new Random(seed));
            var cube = CubeState.CreateSolved();
            cube.ApplyMoves(sequence);
            cube.ApplyMoves(MoveNotation.Invert(sequence));
            Assert.True(cube.IsSolved, $"seed {seed}");
        }
    }

    [Fact]
    public void SexyMove_HasOrderSix()
    {
        // (R U R' U') altı kez uygulanınca küp başlangıca döner — iyi bilinen bir özellik.
        var sexy = MoveNotation.ParseSequence("R U R' U'");
        var cube = CubeState.CreateSolved();
        for (int i = 0; i < 5; i++) cube.ApplyMoves(sexy);
        Assert.False(cube.IsSolved);
        cube.ApplyMoves(sexy);
        Assert.True(cube.IsSolved);
    }

    [Fact]
    public void RU_HasOrder105()
    {
        // (R U) dizisinin mertebesi 105'tir — yön tanımlarındaki bir hata bu sayıyı bozar.
        var ru = MoveNotation.ParseSequence("R U");
        var cube = CubeState.CreateSolved();
        int order = 0;
        do { cube.ApplyMoves(ru); order++; } while (!cube.IsSolved && order < 1000);
        Assert.Equal(105, order);
    }

    // --- Yön tanımı testleri: "saat yönü" yüze doğrudan bakışa göre ---

    [Fact]
    public void R_MovesFrontColumnUp()
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(Move.Parse("R"));
        // Ön yüzün sağ sütunu üst yüze çıkar → üstün sağ sütunu yeşil olur.
        for (int row = 0; row < 3; row++)
        {
            Assert.Equal(CubeColor.Green, cube[Face.U, row, 2]);
            Assert.Equal(CubeColor.Yellow, cube[Face.F, row, 2]); // ön sağ sütuna alttan sarı gelir
            Assert.Equal(CubeColor.White, cube[Face.U, row, 0]);  // üstün sol sütunu değişmez
        }
    }

    [Fact]
    public void U_MovesFrontRowToLeft()
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(Move.Parse("U"));
        // Üstten saat yönü: ön → sol, sağ → ön.
        for (int col = 0; col < 3; col++)
        {
            Assert.Equal(CubeColor.Red, cube[Face.F, 0, col]);
            Assert.Equal(CubeColor.Green, cube[Face.L, 0, col]);
        }
    }

    [Fact]
    public void F_MovesTopRowToRight()
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(Move.Parse("F"));
        // Önden saat yönü: üstün alt sırası sağ yüzün sol sütununa gider.
        for (int row = 0; row < 3; row++)
            Assert.Equal(CubeColor.White, cube[Face.R, row, 0]);
        for (int col = 0; col < 3; col++)
            Assert.Equal(CubeColor.Orange, cube[Face.U, 2, col]);
    }

    [Fact]
    public void D_MovesFrontRowToRight()
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(Move.Parse("D"));
        for (int col = 0; col < 3; col++)
            Assert.Equal(CubeColor.Green, cube[Face.R, 2, col]);
    }

    [Fact]
    public void L_MovesFrontColumnDown()
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(Move.Parse("L"));
        for (int row = 0; row < 3; row++)
            Assert.Equal(CubeColor.Green, cube[Face.D, row, 0]);
    }

    [Fact]
    public void B_MovesTopRowToLeft()
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(Move.Parse("B"));
        // Arkadan bakınca saat yönü: üst → sol. Üstün arka sırası sol yüzün sol sütununa gider.
        for (int row = 0; row < 3; row++)
            Assert.Equal(CubeColor.White, cube[Face.L, row, 0]);
    }

    [Fact]
    public void CentersNeverMove()
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMoves(Scrambler.Generate(100, new Random(5)));
        foreach (Face face in FaceInfo.All)
            Assert.Equal(CubeState.StandardCenterColor(face), cube.CenterColor(face));
    }

    // --- Gösterim ---

    [Theory]
    [InlineData("R", Face.R, 1)]
    [InlineData("U'", Face.U, 3)]
    [InlineData("F2", Face.F, 2)]
    [InlineData("B’", Face.B, 3)]
    public void Parse_ReadsStandardNotation(string text, Face face, int turns)
    {
        var move = Move.Parse(text);
        Assert.Equal(face, move.Face);
        Assert.Equal(turns, move.QuarterTurns);
    }

    [Theory]
    [InlineData("r")] [InlineData("X")] [InlineData("R4")] [InlineData("M")] [InlineData("")]
    public void Parse_RejectsUnsupportedNotation(string text) =>
        Assert.False(Move.TryParse(text, out _));

    [Fact]
    public void ParseAndFormat_RoundTrip()
    {
        const string text = "R U2 F' D L2 B";
        Assert.Equal(text, MoveNotation.Format(MoveNotation.ParseSequence(text)));
    }

    [Fact]
    public void ParseSequence_ReportsBadToken()
    {
        var ex = Assert.Throws<FormatException>(() => MoveNotation.ParseSequence("R U x"));
        Assert.Contains("\"x\"", ex.Message);
    }

    [Fact]
    public void Scrambler_NeverRepeatsFaceOrTriplesAxis()
    {
        var moves = Scrambler.Generate(500, new Random(7));
        for (int i = 1; i < moves.Count; i++)
            Assert.NotEqual(moves[i - 1].Face, moves[i].Face);
        for (int i = 2; i < moves.Count; i++)
            Assert.False(Scrambler.Axis(moves[i].Face) == Scrambler.Axis(moves[i - 1].Face) &&
                         Scrambler.Axis(moves[i].Face) == Scrambler.Axis(moves[i - 2].Face));
    }

    internal static CubeState ScrambledCube(int seed)
    {
        var cube = CubeState.CreateSolved();
        cube.ApplyMoves(Scrambler.Generate(25, new Random(seed)));
        return cube;
    }
}
