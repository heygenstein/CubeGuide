using CubeGuide.Core;
using CubeGuide.Core.Scanning;

namespace CubeGuide.Tests;

public class ScanRobustnessTests
{
    [Fact]
    public void FaceHeldSideways_IsAutomaticallyCorrected()
    {
        for (int seed = 0; seed < 30; seed++)
        {
            var truth = MoveTests.ScrambledCube(700 + seed);
            var turns = new int[6];
            turns[seed % 6] = 1 + seed % 3; // bir yüz 90°, 180° veya 270° yan tutulmuş
            var scanned = ScanOrientationFixer.Rotate(truth, turns);
            Assert.False(CubeValidator.Validate(scanned).IsValid);

            var fix = ScanOrientationFixer.TryFix(scanned);
            Assert.NotNull(fix);
            Assert.Equal(truth, fix.Cube);
            Assert.Equal(1, fix.RotatedFaceCount);
        }
    }

    [Fact]
    public void TwoFacesHeldSideways_AreCorrected()
    {
        var truth = MoveTests.ScrambledCube(42);
        var scanned = ScanOrientationFixer.Rotate(truth, [0, 1, 0, 0, 3, 0]);
        var fix = ScanOrientationFixer.TryFix(scanned);
        Assert.NotNull(fix);
        Assert.Equal(truth, fix.Cube);
    }

    [Fact]
    public void ValidCube_IsLeftUntouched() =>
        Assert.Null(ScanOrientationFixer.TryFix(MoveTests.ScrambledCube(1)));

    [Fact]
    public void WrongColorCounts_AreNotGuessed()
    {
        var cube = MoveTests.ScrambledCube(2);
        cube[Face.F, 0, 0] = cube[Face.F, 0, 0] == CubeColor.Red ? CubeColor.Blue : CubeColor.Red;
        Assert.Null(ScanOrientationFixer.TryFix(cube)); // yön değiştirmek renk hatasını düzeltemez
    }

    [Fact]
    public void ScanSession_ReportsAutomaticFixInNotes()
    {
        var truth = MoveTests.ScrambledCube(11);
        var session = new ScanSession();
        for (int step = 0; step < 6; step++)
        {
            Face face = ScanSession.Steps[step].Face;
            var nine = Enumerable.Range(0, 9).Select(i => ScanColorClassifier.ReferenceLab(truth[(int)face * 9 + i])).ToArray();
            if (face == Face.L) nine = ScanSession.RotateClockwise(nine); // sol yüz yan tutuldu
            session.Capture(step, nine);
        }
        var result = session.Classify();
        Assert.Equal(truth, result.Cube);
        Assert.Single(result.Notes);
        Assert.Contains("Sol yüz", result.Notes[0]);
    }

    [Fact]
    public void SameFaceCapturedTwice_IsDetected()
    {
        var truth = MoveTests.ScrambledCube(5);
        LabColor[] FaceSamples(Face f) =>
            Enumerable.Range(0, 9).Select(i => ScanColorClassifier.ReferenceLab(truth[(int)f * 9 + i])).ToArray();

        var session = new ScanSession();
        session.Capture(0, FaceSamples(Face.F));
        session.Capture(1, FaceSamples(Face.R));
        Assert.Equal(-1, session.FindDuplicateOf(1));

        session.Capture(2, ScanSession.RotateClockwise(FaceSamples(Face.F))); // ön yüz yine (döndürülmüş) gösterildi
        Assert.Equal(0, session.FindDuplicateOf(2));
    }
}
