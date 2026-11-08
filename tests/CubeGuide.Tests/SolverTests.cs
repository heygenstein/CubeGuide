using CubeGuide.Core;
using CubeGuide.Core.Solving;
using CubeGuide.Solver;

namespace CubeGuide.Tests;

public class KociembaConverterTests
{
    [Fact]
    public void SolvedCube_GivesSolvedFaceletString() =>
        Assert.Equal("UUUUUUUUURRRRRRRRRFFFFFFFFFDDDDDDDDDLLLLLLLLLBBBBBBBBB",
                     KociembaFaceletConverter.ToFaceletString(CubeState.CreateSolved()));

    [Fact]
    public void FMove_MatchesKociembaDocumentedExample()
    {
        // Kociemba'nın Java paketinin belgelerindeki (C# portlarının README'lerinde de aynen geçen)
        // örnek: çözülmüş küpe F uygulanınca beklenen dizi. Bizim yön tanımımızın çözücüyle aynı
        // olduğunun bağımsız kanıtı.
        var cube = CubeState.CreateSolved();
        cube.ApplyMove(Move.Parse("F"));
        Assert.Equal("UUUUUULLLURRURRURRFFFFFFFFFRRRDDDDDDLLDLLDLLDBBBBBBBBB",
                     KociembaFaceletConverter.ToFaceletString(cube));
    }

    [Fact]
    public void OurMoves_MatchThirdPartyCubieModel_ForEveryMove()
    {
        // Her 18 hamle için: bizim motorumuz ile üçüncü taraf kütüphanenin parça modeli aynı diziyi vermeli.
        foreach (Face face in FaceInfo.All)
        for (int turns = 1; turns <= 3; turns++)
        {
            var ours = CubeState.CreateSolved();
            ours.ApplyMove(new Move(face, turns));

            var theirs = RubiksCube.CubieCube.FromMoves(new Move(face, turns).ToString());
            Assert.Equal(theirs.ToFacelets(), KociembaFaceletConverter.ToFaceletString(ours));
        }
    }

    [Fact]
    public void ColorsAreMappedByCenters_NotByFixedScheme()
    {
        // Küp sarı üstte tutulsa bile her renk, merkezinin yüz harfine eşlenir.
        var cube = CubeState.CreateSolved();
        foreach (Face f in FaceInfo.All)
            for (int i = 0; i < 9; i++)
                cube[(int)f * 9 + i] = cube[(int)f * 9 + i] switch
                {
                    CubeColor.White => CubeColor.Yellow,
                    CubeColor.Yellow => CubeColor.White,
                    CubeColor.Green => CubeColor.Blue,
                    CubeColor.Blue => CubeColor.Green,
                    var c => c,
                };
        Assert.Equal("UUUUUUUUURRRRRRRRRFFFFFFFFFDDDDDDDDDLLLLLLLLLBBBBBBBBB",
                     KociembaFaceletConverter.ToFaceletString(cube));
    }

    [Fact]
    public void RoundTrip_ThroughFaceletString()
    {
        var cube = MoveTests.ScrambledCube(21);
        string text = KociembaFaceletConverter.ToFaceletString(cube);
        var back = KociembaFaceletConverter.FromFaceletString(text, cube.CenterColor);
        Assert.Equal(cube, back);
    }

    [Theory]
    [InlineData("1")] [InlineData("X")] [InlineData("u")]
    public void FromFaceletString_RejectsBadCharacters(string bad)
    {
        string text = bad + new string('U', 53);
        Assert.Throws<FormatException>(() => KociembaFaceletConverter.FromFaceletString(text, CubeState.StandardCenterColor));
    }

    [Fact]
    public void ThirdPartyMoves_AreMappedByLetter()
    {
        foreach (string notation in new[] { "U", "R'", "F2", "D", "L'", "B2" })
        {
            var theirs = RubiksCube.Move.Parse(notation);
            Assert.Equal(notation, KociembaSolver.ToCubeGuideMove(theirs).ToString());
        }
    }
}

public class SolverTests
{
    private static readonly SolutionFinder Finder = new(new KociembaSolver());

    [Fact]
    public void SolvesRandomScrambles_AndEverySolutionIsVerifiedByOurEngine()
    {
        for (int seed = 0; seed < 150; seed++)
        {
            var cube = CubeState.CreateSolved();
            cube.ApplyMoves(Scrambler.Generate(40, new Random(1000 + seed)));
            var start = cube.Clone();

            var solution = Finder.Solve(cube);

            Assert.Equal(start, cube); // çözücü giriş durumunu değiştirmemeli
            var check = cube.Clone();
            check.ApplyMoves(solution);
            Assert.True(check.IsSolved, $"seed {seed}");
            Assert.True(solution.Count <= 26, $"seed {seed}: {solution.Count} hamle");
        }
    }

    [Fact]
    public void SolvesUniformlyRandomStates()
    {
        // Karıştırmayla değil, doğrudan rastgele parça yerleşimiyle üretilmiş durumlar (her yasal durum eşit olasılıkla).
        var rng = new Random(77);
        for (int i = 0; i < 100; i++)
        {
            string facelets = RubiksCube.CubieCube.Random(rng).ToFacelets();
            var cube = KociembaFaceletConverter.FromFaceletString(facelets, CubeState.StandardCenterColor);
            Assert.True(CubeValidator.Validate(cube).IsValid);

            var check = cube.Clone();
            check.ApplyMoves(Finder.Solve(cube));
            Assert.True(check.IsSolved);
        }
    }

    [Fact]
    public void SolvesSuperflip()
    {
        // Tüm kenarların ters çevrildiği, en zor bilinen durumlardan biri (en kısa çözümü 20 hamle).
        var cube = CubeState.CreateSolved();
        cube.ApplyMoves(MoveNotation.ParseSequence("U R2 F B R B2 R U2 L B2 R U' D' R2 F R' L B2 U2 F2"));
        var check = cube.Clone();
        check.ApplyMoves(Finder.Solve(cube));
        Assert.True(check.IsSolved);
    }

    [Fact]
    public void SolvesCubeHeldWithDifferentColorsInFront()
    {
        var cube = MoveTests.ScrambledCube(31);
        // Tüm renkleri değiştir (yeşil↔mavi, kırmızı↔turuncu): küp farklı tutuluyormuş gibi; ayna değil, y2 dönüşüne denk.
        // Bunun yerine geçerli bir yeniden renklendirme kullan: tüm yüzlere tutarlı bir permütasyon.
        var recolored = new CubeState();
        for (int i = 0; i < 54; i++)
            recolored[i] = cube[i] switch
            {
                CubeColor.Green => CubeColor.Blue, CubeColor.Blue => CubeColor.Green,
                CubeColor.Red => CubeColor.Orange, CubeColor.Orange => CubeColor.Red,
                var c => c,
            };
        Assert.True(CubeValidator.Validate(recolored).IsValid);
        var check = recolored.Clone();
        check.ApplyMoves(Finder.Solve(recolored));
        Assert.True(check.IsSolved);
    }

    [Fact]
    public void AlreadySolvedCube_GivesEmptySolution() =>
        Assert.Empty(Finder.Solve(CubeState.CreateSolved()));

    [Fact]
    public void InvalidCube_IsRejectedBeforeReachingSolver()
    {
        var spy = new SpySolver([]);
        var cube = CubeState.CreateSolved();
        (cube[CubieDefinitions.EdgeFacelets[1][0]], cube[CubieDefinitions.EdgeFacelets[1][1]]) =
            (cube[CubieDefinitions.EdgeFacelets[1][1]], cube[CubieDefinitions.EdgeFacelets[1][0]]);

        var ex = Assert.Throws<SolveFailedException>(() => new SolutionFinder(spy).Solve(cube));
        Assert.Contains("geçersiz", ex.Message);
        Assert.False(spy.WasCalled);
    }

    [Fact]
    public void WrongSolutionFromSolver_IsDetectedAndRejected()
    {
        // Yalnızca karıştırmayı tersine çeviren ya da hatalı bir çözücü sahte sonuç verirse yakalanmalı.
        var cube = MoveTests.ScrambledCube(8);
        var liar = new SpySolver(MoveNotation.ParseSequence("R U R' U'"));
        var ex = Assert.Throws<SolveFailedException>(() => new SolutionFinder(liar).Solve(cube));
        Assert.Contains("reddedildi", ex.Message);
    }

    private sealed class SpySolver(IReadOnlyList<Move> answer) : ICubeSolver
    {
        public bool WasCalled { get; private set; }
        public string Name => "Test";
        public IReadOnlyList<Move> FindSolution(CubeState cube) { WasCalled = true; return answer; }
    }
}
