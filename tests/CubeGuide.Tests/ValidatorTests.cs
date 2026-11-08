using CubeGuide.Core;

namespace CubeGuide.Tests;

public class ValidatorTests
{
    [Fact]
    public void SolvedCube_IsValid()
    {
        var result = CubeValidator.Validate(CubeState.CreateSolved());
        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void ScrambledCubes_AreValid()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var result = CubeValidator.Validate(MoveTests.ScrambledCube(seed));
            Assert.True(result.IsValid, $"seed {seed}: {string.Join(" | ", result.Errors)}");
        }
    }

    [Fact]
    public void CubeHeldDifferently_IsValid()
    {
        // Kullanıcı küpü sarı üstte tutarsa: tüm küpü x2 eksen döndürmesiyle eşdeğer bir durum.
        // Renkleri merkezlere göre eşlediğimiz için yine geçerli sayılmalı.
        var cube = MoveTests.ScrambledCube(11);
        var rotated = new CubeState();
        // x2 (R yönünde tüm küpü 180°): her karenin konumunu R ekseni etrafında iki kez döndür.
        var axis = FaceInfo.Normal(Face.R);
        for (int i = 0; i < 54; i++)
        {
            var pos = FaceletGeometry.PositionOf(i).RotateClockwise(axis).RotateClockwise(axis);
            var normal = FaceletGeometry.NormalOf(i).RotateClockwise(axis).RotateClockwise(axis);
            int target = Enumerable.Range(0, 54).Single(j =>
                FaceletGeometry.PositionOf(j) == pos && FaceletGeometry.NormalOf(j) == normal);
            rotated[target] = cube[i];
        }
        Assert.Equal(CubeColor.Yellow, rotated.CenterColor(Face.U));
        Assert.True(CubeValidator.Validate(rotated).IsValid);
    }

    [Fact]
    public void SingleFlippedEdge_IsRejected()
    {
        var cube = MoveTests.ScrambledCube(4);
        Swap(cube, CubieDefinitions.EdgeFacelets[1][0], CubieDefinitions.EdgeFacelets[1][1]); // UF kenarını ters çevir
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("kenar parçası ters"));
    }

    [Fact]
    public void SingleTwistedCorner_IsRejected()
    {
        var cube = MoveTests.ScrambledCube(5);
        int[] f = CubieDefinitions.CornerFacelets[0]; // URF
        (cube[f[0]], cube[f[1]], cube[f[2]]) = (cube[f[2]], cube[f[0]], cube[f[1]]); // döngüsel kaydır = burma
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("burulmuş"));
    }

    [Fact]
    public void TwoSwappedEdges_ParityIsRejected()
    {
        var cube = MoveTests.ScrambledCube(6);
        int[] uf = CubieDefinitions.EdgeFacelets[1], ur = CubieDefinitions.EdgeFacelets[0];
        Swap(cube, uf[0], ur[0]);
        Swap(cube, uf[1], ur[1]);
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("parite"));
    }

    [Fact]
    public void TwoSwappedCorners_ParityIsRejected()
    {
        var cube = CubeState.CreateSolved();
        int[] a = CubieDefinitions.CornerFacelets[0], b = CubieDefinitions.CornerFacelets[1];
        for (int k = 0; k < 3; k++) Swap(cube, a[k], b[k]);
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("parite"));
    }

    [Fact]
    public void MirroredCorner_IsRejectedAsNonexistentPiece()
    {
        // Köşenin iki karesini değiştirmek ayna görüntüsü bir köşe üretir; böyle bir parça yoktur.
        var cube = CubeState.CreateSolved();
        int[] f = CubieDefinitions.CornerFacelets[0];
        Swap(cube, f[1], f[2]);
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("böyle bir köşe parçası yoktur"));
    }

    [Fact]
    public void ImpossibleEdgeColors_AreRejected()
    {
        // UF kenarına iki yeşil koy (DF kenarının yeşiliyle değiştir) → sayılar doğru ama parça yok.
        var cube = CubeState.CreateSolved();
        Swap(cube, CubieDefinitions.EdgeFacelets[1][0], CubieDefinitions.EdgeFacelets[5][0]); // U8 ↔ D2: beyaz↔sarı
        Swap(cube, CubieDefinitions.EdgeFacelets[1][0], CubieDefinitions.EdgeFacelets[5][1]); // şimdi UF'de yeşil/yeşil
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("böyle bir kenar parçası yoktur"));
    }

    [Fact]
    public void WrongColorCount_IsRejected()
    {
        var cube = CubeState.CreateSolved();
        cube[Face.F, 0, 0] = CubeColor.White;
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.StartsWith("Beyaz: 10 kare"));
        Assert.Contains(result.Errors, e => e.StartsWith("Yeşil: 8 kare"));
    }

    [Fact]
    public void EmptyStickers_AreRejected()
    {
        var cube = CubeState.CreateSolved();
        cube.ClearAllButCenters();
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains("48 kare", result.Errors[0]);
    }

    [Fact]
    public void DuplicateCenters_AreRejected()
    {
        var cube = CubeState.CreateSolved();
        // Sayılar korunarak iki merkezi aynı renk yap: F merkezi ↔ U'nun bir köşe karesi değil,
        // U merkezini yeşil, F'nin bir karesini beyaz yap.
        cube[Face.U, 1, 1] = CubeColor.Green;
        cube[Face.F, 0, 0] = CubeColor.White;
        var result = CubeValidator.Validate(cube);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("merkezi aynı renk"));
    }

    private static void Swap(CubeState cube, int a, int b) => (cube[a], cube[b]) = (cube[b], cube[a]);
}
