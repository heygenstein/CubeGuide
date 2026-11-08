using CubeGuide.Core;

namespace CubeGuide.Tests;

/// <summary>Elle yazılmış parça tablolarını, hesaplanan geometriyle çapraz kontrol eder.</summary>
public class GeometryTests
{
    [Fact]
    public void EveryFaceletHasUniquePlacement()
    {
        var placements = Enumerable.Range(0, 54)
            .Select(i => (FaceletGeometry.PositionOf(i), FaceletGeometry.NormalOf(i)))
            .ToHashSet();
        Assert.Equal(54, placements.Count);
    }

    [Fact]
    public void CornerTableFacelets_ShareOnePiecePosition_AndMatchFaces()
    {
        for (int c = 0; c < 8; c++)
        {
            int[] facelets = CubieDefinitions.CornerFacelets[c];
            var position = FaceletGeometry.PositionOf(facelets[0]);
            for (int k = 0; k < 3; k++)
            {
                Assert.Equal(position, FaceletGeometry.PositionOf(facelets[k]));
                Assert.Equal(CubieDefinitions.CornerFaces[c][k], FaceletGeometry.FaceOf(facelets[k]));
            }
            Assert.True(Math.Abs(position.X) + Math.Abs(position.Y) + Math.Abs(position.Z) == 3);
        }
    }

    [Fact]
    public void CornerFacelets_AreListedClockwise()
    {
        // Köşeye dışarıdan bakıldığında kareler saat yönünde sıralı olmalı (Kociemba kuralı).
        // Sağ el kuralı: (n0 × n1)·n2 > 0 ise sıra saat yönünün tersi, < 0 ise saat yönüdür.
        for (int c = 0; c < 8; c++)
        {
            int[] f = CubieDefinitions.CornerFacelets[c];
            var n0 = FaceletGeometry.NormalOf(f[0]);
            var n1 = FaceletGeometry.NormalOf(f[1]);
            var n2 = FaceletGeometry.NormalOf(f[2]);
            Assert.True(n0.Cross(n1).Dot(n2) < 0, CubieDefinitions.CornerNames[c]);
        }
    }

    [Fact]
    public void EdgeTableFacelets_ShareOnePiecePosition_AndMatchFaces()
    {
        for (int e = 0; e < 12; e++)
        {
            int[] facelets = CubieDefinitions.EdgeFacelets[e];
            Assert.Equal(FaceletGeometry.PositionOf(facelets[0]), FaceletGeometry.PositionOf(facelets[1]));
            Assert.Equal(CubieDefinitions.EdgeFaces[e][0], FaceletGeometry.FaceOf(facelets[0]));
            Assert.Equal(CubieDefinitions.EdgeFaces[e][1], FaceletGeometry.FaceOf(facelets[1]));
        }
    }

    [Fact]
    public void QuarterTurnMovesExactly20Facelets()
    {
        // Bir yüz dönüşü: yüzün 8 karesi (merkez sabit) + çevredeki 12 kare = 20 kare yer değiştirir.
        foreach (Face face in FaceInfo.All)
        {
            var permutation = FaceletGeometry.GetPermutation(new Move(face, 1));
            Assert.Equal(20, Enumerable.Range(0, 54).Count(i => permutation[i] != i));
        }
    }
}
