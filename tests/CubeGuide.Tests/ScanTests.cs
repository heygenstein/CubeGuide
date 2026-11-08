using CubeGuide.Core;
using CubeGuide.Core.Scanning;

namespace CubeGuide.Tests;

public class ScanTests
{
    // Kameranın gördüğü tipik renkler (biraz soluk, beyaz dengesi kaymış) — referanslardan farklı.
    private static readonly Dictionary<CubeColor, (byte R, byte G, byte B)> CameraColors = new()
    {
        [CubeColor.White] = (200, 205, 215),
        [CubeColor.Yellow] = (215, 200, 40),
        [CubeColor.Green] = (30, 150, 90),
        [CubeColor.Blue] = (30, 70, 170),
        [CubeColor.Red] = (175, 35, 45),
        [CubeColor.Orange] = (225, 95, 30),
    };

    /// <summary>Gerçek küpten "kamera ölçümü" üretir: her yüze farklı parlaklık + rastgele gürültü.</summary>
    private static LabColor[] SimulateCamera(CubeState truth, int seed, double noise = 3)
    {
        var rng = new Random(seed);
        var samples = new LabColor[54];
        for (int f = 0; f < 6; f++)
        {
            double brightness = 0.75 + rng.NextDouble() * 0.35; // yüzden yüze ışık farkı
            for (int i = 0; i < 9; i++)
            {
                var (r, g, b) = CameraColors[truth[f * 9 + i]];
                byte Scale(byte v) => (byte)Math.Clamp(v * brightness + (rng.NextDouble() - 0.5) * 2 * noise * 2.55, 0, 255);
                samples[f * 9 + i] = LabColor.FromRgb(Scale(r), Scale(g), Scale(b));
            }
        }
        return samples;
    }

    [Theory]
    [InlineData(CubeColor.White)] [InlineData(CubeColor.Yellow)] [InlineData(CubeColor.Green)]
    [InlineData(CubeColor.Blue)] [InlineData(CubeColor.Red)] [InlineData(CubeColor.Orange)]
    public void GuessLive_RecognizesTypicalCameraColors(CubeColor color)
    {
        var (r, g, b) = CameraColors[color];
        Assert.Equal(color, ScanColorClassifier.GuessLive(LabColor.FromRgb(r, g, b)));
        Assert.Equal(color, ScanColorClassifier.GuessLive(ScanColorClassifier.ReferenceLab(color)));
    }

    [Fact]
    public void ClassifyAll_RecoversScrambledCubes_UnderUnevenLighting()
    {
        for (int seed = 0; seed < 40; seed++)
        {
            var truth = MoveTests.ScrambledCube(seed);
            var result = ScanColorClassifier.ClassifyAll(SimulateCamera(truth, seed));
            Assert.Equal(truth, result.Cube);
        }
    }

    [Fact]
    public void ClassifyAll_EnforcesNineOfEachColor()
    {
        // Bir turuncu kareyi kırmızıya çok yakın ölç: kısıt sayesinde yine turuncu olmalı ve belirsiz işaretlenmeli.
        var truth = MoveTests.ScrambledCube(5);
        var samples = SimulateCamera(truth, 5, noise: 0);
        int orangeIndex = Enumerable.Range(0, 54).First(i => i % 9 != 4 && truth[i] == CubeColor.Orange);
        int redCenterFace = FaceInfo.All.Select(f => (int)f).First(f => truth[f * 9 + 4] == CubeColor.Red);
        var redCenter = samples[redCenterFace * 9 + 4];
        samples[orangeIndex] = redCenter with { B = redCenter.B + 4 };

        var result = ScanColorClassifier.ClassifyAll(samples);

        foreach (CubeColor color in CubeColorInfo.All)
            Assert.Equal(9, result.Cube.Facelets.Count(c => c == color));
        Assert.Contains(true, result.IsUncertain); // en az bir kare kontrol için işaretlenmeli
    }

    [Fact]
    public void ClassifyAll_CleanInput_HasNoUncertainSquares()
    {
        var truth = MoveTests.ScrambledCube(9);
        var result = ScanColorClassifier.ClassifyAll(SimulateCamera(truth, 9, noise: 0));
        Assert.Equal(truth, result.Cube);
        Assert.Equal(0, result.UncertainCount);
    }

    [Fact]
    public void Hungarian_FindsMinimumCostAssignment()
    {
        var cost = new double[,] { { 4, 1, 3 }, { 2, 0, 5 }, { 3, 2, 2 } };
        int[] assignment = HungarianAlgorithm.Solve(cost);
        double total = Enumerable.Range(0, 3).Sum(i => cost[i, assignment[i]]);
        Assert.Equal(5, total); // 1 + 2 + 2
        Assert.Equal(3, assignment.Distinct().Count());
    }

    [Fact]
    public void RotateClockwise_MovesCornersCorrectly_AndFourTimesIsIdentity()
    {
        int[] face = [0, 1, 2, 3, 4, 5, 6, 7, 8];
        // Saat yönünde 90°: sol üst köşeye sol alt (6) gelir, sağ üste sol üst (0) gelir.
        Assert.Equal([6, 3, 0, 7, 4, 1, 8, 5, 2], ScanSession.RotateClockwise(face));
        IReadOnlyList<int> x = face;
        for (int i = 0; i < 4; i++) x = ScanSession.RotateClockwise(x);
        Assert.Equal(face, x);
    }

    [Fact]
    public void ScanSession_MapsCapturesToFaceletOrder()
    {
        var truth = MoveTests.ScrambledCube(12);
        var samples = SimulateCamera(truth, 12, noise: 0);
        var session = new ScanSession();
        // Kullanıcı yüzleri planlanan sırayla gösterir.
        for (int step = 0; step < 6; step++)
        {
            Face face = ScanSession.Steps[step].Face;
            session.Capture(step, samples.Skip((int)face * 9).Take(9).ToArray());
        }
        Assert.True(session.IsComplete);
        Assert.Equal(truth, session.Classify().Cube);
    }

    [Fact]
    public void ScanSession_RotateFixesFaceHeldSideways()
    {
        var truth = MoveTests.ScrambledCube(13);
        var samples = SimulateCamera(truth, 13, noise: 0);
        var session = new ScanSession();
        for (int step = 0; step < 6; step++)
        {
            Face face = ScanSession.Steps[step].Face;
            var nine = samples.Skip((int)face * 9).Take(9).ToArray();
            if (step == 2) nine = ScanSession.RotateClockwise(ScanSession.RotateClockwise(ScanSession.RotateClockwise(nine))); // yanlış tutulmuş (90° ters)
            session.Capture(step, nine);
        }
        // Otomatik yön düzeltmesi bunu yakalar ve kullanıcıya not düşer.
        var automatic = session.Classify();
        Assert.Equal(truth, automatic.Cube);
        Assert.NotEmpty(automatic.Notes);

        session.RotateClockwise(2); // kullanıcı elle de düzeltebilir; o zaman düzeltme notu çıkmaz
        var manual = session.Classify();
        Assert.Equal(truth, manual.Cube);
        Assert.Empty(manual.Notes);
    }

    [Fact]
    public void ScanPlan_UpFacesMatchFaceletLayout()
    {
        // Kenar yüzlerde U yukarıda; U için B, D için F yukarıda olmalı (Kociemba düzeni).
        foreach (var step in ScanSession.Steps)
        {
            Face expectedUp = step.Face switch { Face.U => Face.B, Face.D => Face.F, _ => Face.U };
            Assert.Equal(expectedUp, step.UpFace);
            // Geometri: yüzün üst satırındaki orta kare, "yukarı" yüzüne komşu olmalı.
            int topMiddle = FaceletGeometry.IndexOf(step.Face, 0, 1);
            var pos = FaceletGeometry.PositionOf(topMiddle);
            Assert.Equal(1, pos.Dot(FaceInfo.Normal(step.UpFace)));
        }
        Assert.Equal(6, ScanSession.Steps.Select(s => s.Face).Distinct().Count());
    }
}
