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

    private static readonly Face[] SidesReversed = [Face.U, Face.L, Face.F, Face.D, Face.R, Face.B];
    private static readonly Face[] TopBottomSwapped = [Face.D, Face.R, Face.F, Face.U, Face.L, Face.B];

    /// <summary>
    /// Kullanıcı kameraya baktığı için "sola çevir"i ters yönde yapar: 2. adımda sol yüzü, 4. adımda sağ yüzü
    /// gösterir. Tarama R ile L'yi yer değiştirmiş olur.
    /// </summary>
    [Fact]
    public void SidesTurnedTheOtherWay_AreCorrected()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var truth = MoveTests.ScrambledCube(900 + seed);
            var scanned = ScanOrientationFixer.Move(truth, SidesReversed);
            Assert.False(CubeValidator.Validate(scanned).IsValid);

            var fix = ScanOrientationFixer.TryFix(scanned);
            Assert.NotNull(fix);
            Assert.Equal(truth, fix.Cube);
            Assert.True(fix.SidesReversed);
            Assert.Equal(0, fix.RotatedFaceCount);
        }
    }

    [Fact]
    public void TopAndBottomSwapped_AreCorrected()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var truth = MoveTests.ScrambledCube(950 + seed);
            var fix = ScanOrientationFixer.TryFix(ScanOrientationFixer.Move(truth, TopBottomSwapped));
            Assert.NotNull(fix);
            Assert.Equal(truth, fix.Cube);
            Assert.True(fix.TopBottomSwapped);
        }
    }

    /// <summary>
    /// Serbest tarama: ön yüzden sonra kalan beş yüz RASTGELE sırada ve RASTGELE yönde gösterilir.
    /// Sonuç geçerli bir küp olmalı ve gerçek küpün (ön yüz sabit) aynısı olmalı.
    /// </summary>
    [Fact]
    public void FacesShownInAnyOrderAndDirection_AreArranged()
    {
        Face[] others = [Face.U, Face.R, Face.D, Face.L, Face.B];
        for (int seed = 0; seed < 25; seed++)
        {
            var random = new Random(seed);
            var truth = MoveTests.ScrambledCube(1000 + seed);
            Face[] shuffled = others.OrderBy(_ => random.Next()).ToArray();
            var source = new Face[6];
            source[(int)Face.F] = Face.F;
            for (int k = 0; k < others.Length; k++) source[(int)others[k]] = shuffled[k];
            int[] turns = [random.Next(4), random.Next(4), 0, random.Next(4), random.Next(4), random.Next(4)];
            var scanned = ScanOrientationFixer.Rotate(ScanOrientationFixer.Move(truth, source), turns);
            if (CubeValidator.Validate(scanned).IsValid) continue; // (çok nadir) karışık hâli de geçerliyse aranmaz

            var fix = ScanOrientationFixer.TryFix(scanned);
            Assert.NotNull(fix);
            Assert.True(CubeValidator.Validate(fix.Cube).IsValid);
            // Ön yüz yerinde kaldıysa küp gerçek küpün aynısıdır; ön yüz döndüyse aynı küpün ön eksen etrafındaki başka bir duruşudur.
            if (fix.QuarterTurnsPerFace[(int)Face.F] == 0) Assert.Equal(truth, fix.Cube);
        }
    }

    [Fact]
    public void SidesReversedAndFacesHeldSideways_AreCorrected()
    {
        var truth = MoveTests.ScrambledCube(77);
        var scanned = ScanOrientationFixer.Rotate(ScanOrientationFixer.Move(truth, SidesReversed), [1, 0, 0, 1, 0, 0]);
        var fix = ScanOrientationFixer.TryFix(scanned);
        Assert.NotNull(fix);
        Assert.Equal(truth, fix.Cube);
    }

    /// <summary>
    /// Yer değişince renk ADLARI da yeni yerlere göre verilmeli: standart küpte sol yüz turuncu merkezli kalmalı
    /// (yoksa 2. adımda görülen turuncu, "sağ yüz" sanıldığı için "kırmızı" adıyla kalırdı).
    /// </summary>
    [Fact]
    public void ScanSession_SidesReversed_NamesFollowCorrectedPlaces()
    {
        var truth = MoveTests.ScrambledCube(13);
        var session = new ScanSession();
        for (int step = 0; step < 6; step++)
        {
            Face shown = SidesReversed[(int)ScanSession.Steps[step].Face]; // kullanıcı ters yöne çevirdi
            session.Capture(step, Enumerable.Range(0, 9).Select(i => ScanColorClassifier.ReferenceLab(truth[(int)shown * 9 + i])).ToArray());
        }
        var result = session.Classify();
        Assert.Equal(truth, result.Cube);
        Assert.Contains(result.Notes, n => n.Contains("farklı sırada"));
        Assert.Equal(CubeColor.Orange, result.Cube.CenterColor(Face.L));
    }

    /// <summary>
    /// Gerçek tarama (2026-11-11, pastel çıkartmasız küp): 54 karenin hepsi doğru okundu ama yan yüzler ters
    /// sırada, üst ve alt yüz yan tutulmuştu. Ölçülen Lab değerleri (adım sırası F, R, B, L, U, D).
    /// </summary>
    [Fact]
    public void RealScan_SidesReversed_IsCorrected()
    {
        double[][] lab =
        [
            [72.6, -15.0, 1.8, 66.7, -9.1, -12.9, 64.7, -8.2, -13.4, 72.1, 8.1, -1.5, 76.4, -4.0, 22.3, 68.7, 8.1, -1.5, 72.4, -15.2, 2.1, 73.6, 6.7, 10.4, 74.9, -5.1, 22.0],
            [72.4, -14.4, 2.8, 77.0, -2.3, 23.3, 73.1, 9.3, 12.1, 76.6, 2.0, 0.6, 71.7, 11.6, -0.1, 69.7, -13.5, 2.4, 73.3, -14.3, 2.7, 74.8, 9.1, 10.4, 75.7, -3.9, 21.3],
            [72.1, -7.1, -14.6, 77.9, 0.3, -0.3, 78.6, -2.7, 23.7, 81.8, -5.1, 22.1, 79.2, 1.1, -0.4, 73.1, 12.1, -1.4, 80.8, 1.3, 0.1, 75.3, -13.8, 1.6, 73.2, 12.2, -1.7],
            [77.5, -3.2, 22.6, 70.2, 11.4, -0.5, 72.3, -0.1, 1.8, 68.4, -7.0, -13.4, 74.5, 10.9, 11.4, 65.4, -7.1, -13.3, 73.9, 13.5, -1.6, 67.7, -7.0, -13.1, 69.9, 11.5, -1.3],
            [80.4, 0.6, 1.3, 78.3, 9.8, 12.6, 76.1, 9.5, 12.1, 77.7, -1.0, -0.5, 69.0, -8.2, -14.2, 71.6, -14.5, 2.9, 78.9, 10.5, 12.2, 79.3, -4.2, 22.0, 75.7, 9.3, 10.9],
            [72.7, -0.3, 1.5, 71.2, 0.7, 1.9, 64.9, 10.7, -1.3, 72.6, -7.1, 22.1, 64.6, -13.6, 1.8, 62.4, -13.3, 1.4, 63.8, -8.4, -14.9, 69.1, 5.8, 9.2, 59.6, -8.0, -15.0],
        ];
        var session = new ScanSession();
        for (int step = 0; step < 6; step++)
            session.Capture(step, Enumerable.Range(0, 9).Select(i => new LabColor(lab[step][3 * i], lab[step][3 * i + 1], lab[step][3 * i + 2])).ToArray());

        Assert.False(CubeValidator.Validate(ScanColorClassifier.ClassifyAll(session.BuildFaceletSamples()).Cube).IsValid);
        var result = session.Classify();
        Assert.True(CubeValidator.Validate(result.Cube).IsValid);
        Assert.Contains(result.Notes, n => n.Contains("farklı sırada"));
    }

    /// <summary>
    /// Gerçek tarama (2026-11-11 21:51): ön yüz 5. adımda yeniden gösterildi; ışık farklı olduğu için parlaklık
    /// ≈ 16 birim farklı (L 52 → 69), yine de aynı yüz olarak tanınmalı.
    /// </summary>
    [Fact]
    public void RealScan_SameFaceUnderDifferentLight_IsDetected()
    {
        static LabColor[] Face(double[] v) => Enumerable.Range(0, 9).Select(i => new LabColor(v[3 * i], v[3 * i + 1], v[3 * i + 2])).ToArray();
        var front = Face([59.6, 0.6, 1.8, 59.3, 2.6, 2.2, 53.7, 10.2, -1.4, 59.1, -5.4, 21.6, 51.9, -13.0, 2.8, 51.1, -12.6, 2.6, 50.2, -8.4, -13.6, 55.8, 6.3, 8.4, 46.9, -6.9, -14.2]);
        var again = Face([75.9, -0.0, 1.6, 74.4, 1.1, 0.6, 68.8, 10.2, -1.3, 75.9, -5.4, 21.5, 69.1, -13.3, 3.5, 66.5, -12.4, 2.4, 65.5, -7.5, -14.2, 70.3, 6.3, 8.9, 61.4, -6.5, -13.9]);
        var session = new ScanSession();
        session.Capture(0, front);
        session.Capture(4, again);
        Assert.Equal(0, session.FindDuplicateOf(4));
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
