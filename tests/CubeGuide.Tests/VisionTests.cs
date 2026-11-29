using CubeGuide.Core;
using CubeGuide.Core.Scanning;
using CubeGuide.Vision;
using OpenCvSharp;
using Xunit.Abstractions;

namespace CubeGuide.Tests;

/// <summary>
/// OpenCV tabanlı algılama ve örnekleme; gerçek kamera yerine gerçekçi yapay sahnelerle sınanır
/// (eğiklik, perspektif, ışık farkı, beyaz dengesi kayması, gürültü, dağınık arka plan).
/// </summary>
public class VisionTests(ITestOutputHelper output)
{
    private static FaceReading AnalyzeScene(CubeState cube, Face face, SyntheticScene scene)
    {
        using var frame = SyntheticCubeRenderer.Render(cube, face, scene, out _);
        return FaceSampler.Analyze(frame);
    }

    [Fact]
    public void Detector_FindsFaceInRealisticScenes()
    {
        var rng = new Random(2024);
        int detected = 0, correctCells = 0, total = 60;
        for (int i = 0; i < total; i++)
        {
            var cube = MoveTests.ScrambledCube(i);
            var face = (Face)(i % 6);
            var scene = SyntheticScene.Random(rng);
            using var frame = SyntheticCubeRenderer.Render(cube, face, scene, out Point2f[] corners);
            var result = StickerDetector.Detect(frame);
            if (result is null) continue;
            detected++;

            // Bulunan merkezler gerçek hücre merkezlerine yakın mı? (köşelerden çift doğrusal enterpolasyon)
            float side = (float)(scene.SizeFraction * 720);
            for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                Point2f truth = Bilinear(corners, (c + 0.5f) / 3, (r + 0.5f) / 3);
                Point2f found = result.Centers[r * 3 + c];
                double error = Math.Sqrt((truth.X - found.X) * (truth.X - found.X) + (truth.Y - found.Y) * (truth.Y - found.Y));
                if (error < side / 3 * 0.3) correctCells++;
            }
        }
        output.WriteLine($"Algılanan: {detected}/{total}, doğru yerdeki hücre: {correctCells}/{total * 9}");
        Assert.True(detected >= total * 0.9, $"yalnızca {detected}/{total} sahnede yüz bulundu");
        Assert.True(correctCells >= detected * 9 * 0.97, $"{correctCells}/{detected * 9} hücre doğru yerde");
    }

    [Fact]
    public void LiveGuesses_AreMostlyCorrect_InRealisticScenes()
    {
        var rng = new Random(77);
        int correct = 0, total = 0;
        for (int i = 0; i < 40; i++)
        {
            var cube = MoveTests.ScrambledCube(100 + i);
            var face = (Face)(i % 6);
            var reading = AnalyzeScene(cube, face, SyntheticScene.Random(rng));
            for (int k = 0; k < 9; k++, total++)
                if (reading.Guesses[k] == cube[(int)face * 9 + k]) correct++;
        }
        output.WriteLine($"Canlı tahmin doğruluğu: {correct}/{total}");
        // Canlı tahmin yalnızca önizleme içindir; kesin sonucu ClassifyAll verir.
        Assert.True(correct >= total * 0.9, $"{correct}/{total}");
    }

    /// <summary>
    /// Tarama akışı gibi: her adımda, ÖNCEKİ adımlarda çekilmiş merkezler kalibrasyon olarak kullanılır.
    /// Sıcak ev ışığı (kırmızı kanal güçlü, mavi zayıf) sabit ton eşiklerini yanıltır; kalibrasyon bunu düzeltmeli
    /// ve normal sahnelerde de sabit eşiklerden kötü olmamalı.
    /// </summary>
    [Theory]
    [InlineData("sıcak ışık", 1.3, 1.0, 0.65)]
    [InlineData("soğuk ışık", 0.85, 1.0, 1.3)]
    [InlineData("nötr", 1.0, 1.0, 1.0)]
    public void CalibratedLiveGuess_BeatsFixedThresholds_UnderColorCast(string label, double r, double g, double b)
    {
        int basicCorrect = 0, calibratedCorrect = 0, total = 0;
        for (int n = 0; n < 8; n++)
        {
            var truth = MoveTests.ScrambledCube(700 + n);
            var rng = new Random(1700 + n);
            var known = new Dictionary<CubeColor, LabColor>();
            foreach (var step in ScanSession.Steps)
            {
                var scene = SyntheticScene.Random(rng) with { WhiteBalance = (r, g, b) };
                var reading = AnalyzeScene(truth, step.Face, scene);
                for (int k = 0; k < 9; k++, total++)
                {
                    CubeColor expected = truth[(int)step.Face * 9 + k];
                    if (ScanColorClassifier.GuessLive(reading.Colors[k]) == expected) basicCorrect++;
                    if (ScanColorClassifier.GuessCalibrated(reading.Colors[k], known) == expected) calibratedCorrect++;
                }
                known[CubeState.StandardCenterColor(step.Face)] = reading.Colors[4];
            }
        }
        output.WriteLine($"{label}: sabit eşik {basicCorrect}/{total}, kalibre {calibratedCorrect}/{total}");
        Assert.True(calibratedCorrect >= basicCorrect, $"{calibratedCorrect} < {basicCorrect}");
    }

    [Fact]
    public void EndToEnd_SixRealisticScenes_RecoverWholeCube()
    {
        int recovered = 0, wrongUnflagged = 0;
        const int cubes = 12;
        for (int n = 0; n < cubes; n++)
        {
            var truth = MoveTests.ScrambledCube(500 + n);
            var rng = new Random(900 + n);
            var session = new ScanSession();
            for (int step = 0; step < 6; step++)
                session.Capture(step, AnalyzeScene(truth, ScanSession.Steps[step].Face, SyntheticScene.Random(rng)).Colors);

            var result = session.Classify();
            if (result.Cube.Equals(truth)) recovered++;
            for (int i = 0; i < 54; i++)
                if (result.Cube[i] != truth[i] && !result.IsUncertain[i]) wrongUnflagged++;
        }
        output.WriteLine($"Tamamen doğru küp: {recovered}/{cubes}, işaretlenmeden yanlış kalan kare: {wrongUnflagged}");
        Assert.True(recovered >= cubes - 1, $"{recovered}/{cubes}");
        Assert.True(wrongUnflagged <= 1, $"{wrongUnflagged} yanlış kare 'belirsiz' işaretlenmedi");
    }

    /// <summary>
    /// Gerçekçi çıkartmasız küp: parçalar arası çizgi yalnızca biraz koyu (siyah değil) ve görüntü sütlü
    /// (arkadan ışık / kirli mercek). Kullanıcının kamerasında yüz hiç bulunamıyordu.
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(0.3)]
    [InlineData(0.45)]
    public void Detector_WorksOnRealisticStickerless_WithHaze(double haze)
    {
        var rng = new Random(61);
        int detected = 0, correct = 0, captured = 0;
        const int total = 30;
        for (int i = 0; i < total; i++)
        {
            var cube = MoveTests.ScrambledCube(900 + i);
            var face = (Face)(i % 6);
            var scene = SyntheticScene.Random(rng) with { Stickerless = true, FaintSeams = true, Haze = haze };
            var reading = AnalyzeScene(cube, face, scene);
            if (!reading.FromDetection) continue;
            detected++;
            if (reading.Guesses.All(g => g != CubeColor.None)) captured++;
            for (int k = 0; k < 9; k++)
                if (reading.Guesses[k] == cube[(int)face * 9 + k]) correct++;
        }
        output.WriteLine($"Çıkartmasız, sis {haze}: algılanan {detected}/{total}, doğru renk {correct}/{detected * 9}");
        Assert.True(detected >= total * 0.8, $"algılanan {detected}/{total}");
        Assert.True(correct >= detected * 9 * 0.9, $"doğru renk {correct}/{detected * 9}");
    }

    /// <summary>
    /// Kesin sınıflandırma ton eşiklerine değil, çekilen merkezlere dayanır; güçlü renk kaymasında da
    /// (canlı tahmin beyazı turuncu sansa bile) küp doğru çıkmalı.
    /// </summary>
    [Theory]
    [InlineData(1.3, 1.0, 0.65)]
    [InlineData(0.85, 1.0, 1.3)]
    public void EndToEnd_StrongColorCast_StillRecoversCube(double r, double g, double b)
    {
        int recovered = 0;
        const int cubes = 8;
        for (int n = 0; n < cubes; n++)
        {
            var truth = MoveTests.ScrambledCube(800 + n);
            var rng = new Random(1800 + n);
            var session = new ScanSession();
            for (int step = 0; step < 6; step++)
                session.Capture(step, AnalyzeScene(truth, ScanSession.Steps[step].Face,
                    SyntheticScene.Random(rng) with { WhiteBalance = (r, g, b) }).Colors);
            if (session.Classify().Cube.Equals(truth)) recovered++;
        }
        output.WriteLine($"Renk kayması ({r}, {g}, {b}): tamamen doğru küp {recovered}/{cubes}");
        Assert.True(recovered >= cubes - 1, $"{recovered}/{cubes}");
    }

    [Fact]
    public void Detector_WorksOnStickerlessCubes()
    {
        // Çıkartmasız küplerde kareler arasında siyah boşluk yok; yalnızca ince bir çizgi ve renk sınırı var.
        var rng = new Random(31);
        int detected = 0, correct = 0;
        const int total = 30;
        for (int i = 0; i < total; i++)
        {
            var cube = MoveTests.ScrambledCube(200 + i);
            var face = (Face)(i % 6);
            var reading = AnalyzeScene(cube, face, SyntheticScene.Random(rng) with { Stickerless = true });
            if (!reading.FromDetection) continue;
            detected++;
            for (int k = 0; k < 9; k++)
                if (reading.Guesses[k] == cube[(int)face * 9 + k]) correct++;
        }
        output.WriteLine($"Çıkartmasız: algılanan {detected}/{total}, doğru renk {correct}/{detected * 9}");
        Assert.True(detected >= total * 0.8, $"{detected}/{total}");
        Assert.True(correct >= detected * 9 * 0.95, $"{correct}/{detected * 9}");
    }

    [Fact]
    public void Detector_HandlesHarshAnglesAndSmallCubes()
    {
        var rng = new Random(404);
        int detected = 0;
        const int total = 40;
        for (int i = 0; i < total; i++)
        {
            var scene = SyntheticScene.Random(rng) with
            {
                AngleDegrees = (rng.NextDouble() - 0.5) * 80,   // ±40°
                Perspective = 0.06 + rng.NextDouble() * 0.06,  // belirgin perspektif
                SizeFraction = 0.22 + rng.NextDouble() * 0.15, // küçük/uzak küp
            };
            var reading = AnalyzeScene(MoveTests.ScrambledCube(300 + i), (Face)(i % 6), scene);
            if (reading.FromDetection) detected++;
        }
        output.WriteLine($"Sert koşullar: algılanan {detected}/{total}");
        Assert.True(detected >= total * 0.9, $"{detected}/{total}");
    }

    [Fact]
    public void FallsBackToGuideGrid_WhenNoCubeInView()
    {
        using var empty = new Mat(720, 1280, MatType.CV_8UC3, new Scalar(60, 55, 50));
        Assert.Null(StickerDetector.Detect(empty));
        var reading = FaceSampler.Analyze(empty);
        Assert.False(reading.FromDetection);
    }

    [Fact]
    public void BrightWhiteSticker_IsNotMistakenForGlare()
    {
        // Güçlü ışıkta beyaz çıkartma 255'e doyar; bu yansıma DEĞİLDİR ve çekimi engellememeli.
        var reading = AnalyzeScene(CubeState.CreateSolved(), Face.U,
            new SyntheticScene { Exposure = 1.6, Clutter = false, NoiseSigma = 1 });
        Assert.False(reading.HasGlare, reading.QualityMessage);
        Assert.All(reading.Guesses, g => Assert.Equal(CubeColor.White, g));
    }

    [Fact]
    public void GlareOnColoredSticker_IsDetected()
    {
        var reading = AnalyzeScene(CubeState.CreateSolved(), Face.F,
            new SyntheticScene { Glare = (0.5, 0.5, 0.09), Clutter = false });
        Assert.True(reading.HasGlare);
        Assert.Contains("parlama", reading.QualityMessage);
    }

    [Fact]
    public void Blur_IsDetected()
    {
        var reading = AnalyzeScene(CubeState.CreateSolved(), Face.F, new SyntheticScene { BlurSigma = 9, Clutter = false });
        Assert.True(reading.IsBlurry, $"netlik {reading.Sharpness:0}");
    }

    [Fact]
    public void SharpRealisticScene_IsNotBlurry()
    {
        var rng = new Random(5);
        for (int i = 0; i < 10; i++)
        {
            var reading = AnalyzeScene(MoveTests.ScrambledCube(i), Face.F, SyntheticScene.Random(rng));
            Assert.False(reading.IsBlurry, $"netlik {reading.Sharpness:0}");
        }
    }

    [Fact]
    public void AnalyzeQuad_CorrectsPerspective_FromFourCorners()
    {
        // Fotoğraf yedeği: kullanıcı dört köşeyi seçer.
        var cube = MoveTests.ScrambledCube(3);
        var scene = new SyntheticScene { AngleDegrees = 20, Perspective = 0.08, SizeFraction = 0.5, LightGradient = 0.2 };
        using var image = SyntheticCubeRenderer.Render(cube, Face.R, scene, out Point2f[] corners);
        var reading = FaceSampler.AnalyzeQuad(image, corners);
        for (int i = 0; i < 9; i++)
            Assert.Equal(cube[(int)Face.R * 9 + i], reading.Guesses[i]);
    }

    [Fact]
    public void LoadImage_WorksWithTurkishCharactersInPath()
    {
        string folder = Path.Combine(Path.GetTempPath(), "CubeGuide_Masaüstü_Çekim_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "küp_yüzü.png");
            using (var image = new Mat(40, 60, MatType.CV_8UC3, new Scalar(10, 200, 30)))
                File.WriteAllBytes(path, image.ImEncode(".png"));
            using var loaded = FaceSampler.LoadImage(path);
            Assert.NotNull(loaded);
            Assert.Equal(60, loaded.Width);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void EnsureBgr_HandlesFourChannelFrames()
    {
        using var bgra = new Mat(10, 10, MatType.CV_8UC4, new Scalar(1, 2, 3, 255));
        using var bgr = FaceSampler.EnsureBgr(bgra);
        Assert.Equal(3, bgr.Channels());
    }

    private static Point2f Bilinear(Point2f[] q, float u, float v)
    {
        // q: sol üst, sağ üst, sağ alt, sol alt
        float x = (1 - u) * (1 - v) * q[0].X + u * (1 - v) * q[1].X + u * v * q[2].X + (1 - u) * v * q[3].X;
        float y = (1 - u) * (1 - v) * q[0].Y + u * (1 - v) * q[1].Y + u * v * q[2].Y + (1 - u) * v * q[3].Y;
        return new Point2f(x, y);
    }
}

public class StabilityTrackerTests
{
    private static LabColor[] Face(double a) => Enumerable.Range(0, 9).Select(i => new LabColor(50, a + i, 20)).ToArray();

    [Fact]
    public void SmallNoise_CountsAsStable_EvenIfColorNamesWouldFlicker()
    {
        var tracker = new StabilityTracker(requiredFrames: 5);
        var rng = new Random(1);
        for (int i = 0; i < 6; i++)
            tracker.Update(Face(30 + rng.NextDouble() * 2), qualityOk: true, complete: true);
        Assert.True(tracker.IsStable);
        Assert.NotNull(tracker.AveragedColors);
    }

    [Fact]
    public void Movement_ResetsStability()
    {
        var tracker = new StabilityTracker(requiredFrames: 3);
        tracker.Update(Face(30), true, true);
        tracker.Update(Face(30), true, true);
        tracker.Update(Face(70), true, true); // küp hareket etti
        Assert.Equal(1, tracker.StableFrames);
    }

    [Fact]
    public void SingleBadFrame_IsSkipped_NotReset()
    {
        // Otomatik odağın bir karelik bulanıklığı veya bir karelik algılama kaçırması ilerlemeyi silmemeli.
        var tracker = new StabilityTracker(requiredFrames: 3, maxBadFrames: 2);
        tracker.Update(Face(30), true, true);
        tracker.Update(Face(30), true, true);
        tracker.Update(Face(30), qualityOk: false, complete: true);
        tracker.Update(Face(30), true, complete: false);
        Assert.Equal(2, tracker.StableFrames);
        tracker.Update(Face(30), true, true);
        Assert.True(tracker.IsStable);
    }

    [Fact]
    public void SustainedBadQualityOrIncomplete_Resets()
    {
        var tracker = new StabilityTracker(requiredFrames: 2, maxBadFrames: 2);
        tracker.Update(Face(30), true, true);
        tracker.Update(Face(30), true, true);
        Assert.True(tracker.IsStable);
        for (int i = 0; i < 3; i++) tracker.Update(Face(30), qualityOk: false, complete: true);
        Assert.False(tracker.IsStable);
        tracker.Update(Face(30), true, true);
        for (int i = 0; i < 3; i++) tracker.Update(Face(30), true, complete: false);
        Assert.Equal(0, tracker.StableFrames);
    }

    [Fact]
    public void AveragedColors_ReduceNoise()
    {
        var tracker = new StabilityTracker(requiredFrames: 4);
        double[] noisy = [28, 32, 29, 31];
        foreach (double a in noisy) tracker.Update(Face(a), true, true);
        Assert.Equal(30, tracker.AveragedColors![0].A, precision: 6);
    }
}
