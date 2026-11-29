using CubeGuide.Core;
using CubeGuide.Core.Scanning;
using CubeGuide.Vision;
using OpenCvSharp;
using Xunit.Abstractions;

namespace CubeGuide.Tests;

/// <summary>
/// GEÇİCİ tanı: kullanıcının kaydettiği gerçek kamera karelerinde algılayıcıları dener.
/// Ortam değişkeni CUBEGUIDE_FRAMES (klasör) ve CUBEGUIDE_DEBUG_OUT (çıktı klasörü) verilmezse hiçbir şey yapmaz.
/// </summary>
public class RealFrameDiagnostics(ITestOutputHelper output)
{
    /// <summary>Fotoğraflardan gözle okunan gerçek yüz yerleri (1280×720 pikseli): merkez, kenar, açı.</summary>
    private static readonly Dictionary<string, (double X, double Y, double Side, double Angle)> Truth = new()
    {
        ["224429-428"] = (635, 367, 248, 0),
        ["224435-601"] = (636, 372, 215, 2),
        ["224442-569"] = (620, 367, 188, 0),
        ["224445-850"] = (597, 403, 180, 0),
        ["224451-021"] = (618, 386, 205, -2),
        ["224503-276"] = (591, 470, 182, 0),
    };

    /// <summary>
    /// Kullanıcının küpünün 6 yüzü (aynı fiziksel küp). Kaydediliş sırası merkezlere göre: beyaz, pembe(kırmızı),
    /// sarı, şeftali(turuncu), mavi, nane(yeşil) → U, R, D, L, B, F.
    /// </summary>
    private static readonly (string File, Face Face)[] RealCube =
    [
        ("224429-428", Face.U), ("224435-601", Face.R), ("224442-569", Face.D),
        ("224445-850", Face.L), ("224451-021", Face.B), ("224503-276", Face.F),
    ];

    [Fact]
    public void RealCube_EndToEnd_ProducesValidCube()
    {
        string? folder = Environment.GetEnvironmentVariable("CUBEGUIDE_FRAMES");
        if (folder is null || !Directory.Exists(folder)) return;

        var session = new ScanSession();
        foreach (var (file, face) in RealCube)
        {
            using Mat frame = FaceSampler.LoadImage(Path.Combine(folder, $"frame-20261109-{file}.png"))!;
            var reading = FaceSampler.Analyze(frame);
            Assert.True(reading.FromDetection, $"{file}: yüz bulunamadı");
            int step = ScanSession.Steps.ToList().FindIndex(s => s.Face == face);
            session.Capture(step, reading.Colors);
            output.WriteLine($"{face} ({file}): " + string.Join(" | ", reading.Colors.Select(c => $"{c.L:0},{c.A:0},{c.B:0}")));
        }

        var raw = ScanColorClassifier.ClassifyAll(session.BuildFaceletSamples());
        foreach (var face in FaceInfo.All)
            output.WriteLine($"{face}: " + string.Join(" ", Enumerable.Range(0, 9).Select(i => raw.Cube[(int)face * 9 + i].ToString()[..2])));
        output.WriteLine($"Belirsiz kare: {raw.UncertainCount}");

        int valid = 0;
        var turns = new int[6];
        for (int combination = 0; combination < 4096; combination++)
        {
            for (int f = 0; f < 6; f++) turns[f] = (combination >> (2 * f)) & 3;
            if (CubeValidator.Validate(ScanOrientationFixer.Rotate(raw.Cube, turns)).IsValid) valid++;
        }
        output.WriteLine($"Geçerli küp veren yön birleşimi: {valid}");
        if (valid == 0)
            output.WriteLine("Doğrulama: " + string.Join("; ", CubeValidator.Validate(raw.Cube).Errors));
        Assert.True(valid > 0, "Hiçbir yön birleşiminde geçerli küp çıkmadı: en az bir renk yanlış okunmuş.");

        // Canlı önizleme: tarama sırasında (F, R, B, L, U, D) her adımda o ana kadar çekilmiş merkezlerle.
        int basicOk = 0, calibratedOk = 0;
        var known = new Dictionary<CubeColor, LabColor>();
        for (int step = 0; step < 6; step++)
        {
            Face face = ScanSession.Steps[step].Face;
            var colors = session.GetCapture(step)!;
            var line = new List<string>();
            for (int i = 0; i < 9; i++)
            {
                CubeColor truth = raw.Cube[(int)face * 9 + i];
                CubeColor basic = ScanColorClassifier.GuessLive(colors[i]);
                CubeColor calibrated = ScanColorClassifier.GuessCalibrated(colors[i], known);
                if (basic == truth) basicOk++;
                if (calibrated == truth) calibratedOk++;
                line.Add($"{truth.ToString()[..2]}→{calibrated.ToString()[..2]}");
            }
            output.WriteLine($"canlı {face} (bilinen {known.Count}): {string.Join(" ", line)}");
            known[CubeState.StandardCenterColor(face)] = colors[4];
        }
        output.WriteLine($"Canlı önizleme doğruluğu: sabit eşik {basicOk}/54, kalibre {calibratedOk}/54");

        // Sahnenin beyaz noktası: parlak ve az renkli piksellerin ortanca a, b'si (kameranın renk kayması).
        foreach (var (file, face) in RealCube)
        {
            using Mat frame = FaceSampler.LoadImage(Path.Combine(folder, $"frame-20261109-{file}.png"))!;
            using var f32 = new Mat();
            frame.ConvertTo(f32, MatType.CV_32FC3, 1.0 / 255);
            using var lab = new Mat();
            Cv2.CvtColor(f32, lab, ColorConversionCodes.BGR2Lab);
            lab.GetArray(out Vec3f[] px);
            var neutral = px.Where(p => p.Item0 > 55 && p.Item0 < 97 && 100 * Math.Sqrt(p.Item1 * p.Item1 + p.Item2 * p.Item2) / (p.Item0 + 16) < 20).ToList();
            double ma = neutral.Select(p => (double)p.Item1).OrderBy(v => v).ElementAt(neutral.Count / 2);
            double mb = neutral.Select(p => (double)p.Item2).OrderBy(v => v).ElementAt(neutral.Count / 2);
            var white = session.GetCapture(ScanSession.Steps.ToList().FindIndex(s => s.Face == face))!
                .Where((c, i) => raw.Cube[(int)face * 9 + i] == CubeColor.White).Select(c => $"{c.A:0},{c.B:0}");
            output.WriteLine($"beyaz nokta {face}: sahne a {ma:0.0}, b {mb:0.0} ({100.0 * neutral.Count / px.Length:0}% piksel) | bu yüzdeki beyaz parçalar: {string.Join(" ", white)}");
        }
    }

    /// <summary>
    /// TEK SEFERLİK araç: gerçek karelerden kalıcı test görüntüleri üretir. Gizlilik için kare küpün çevresine
    /// kırpılır ve küp dışındaki her şey güçlü biçimde bulanıklaştırılır (yüz ve oda tanınmaz). CUBEGUIDE_MAKE_FIXTURES = çıktı klasörü.
    /// </summary>
    [Fact]
    public void MakeRealCubeFixtures()
    {
        string? folder = Environment.GetEnvironmentVariable("CUBEGUIDE_FRAMES");
        string? outDir = Environment.GetEnvironmentVariable("CUBEGUIDE_MAKE_FIXTURES");
        if (folder is null || outDir is null || !Directory.Exists(folder)) return;
        Directory.CreateDirectory(outDir);

        var fixtures = RealCube.Select(r => (r.File, Name: r.Face.ToString()))
            .Concat([("233347-214", "Evening-Washed1"), ("233356-453", "Evening-Washed2"), ("233404-189", "Evening-Ok1"), ("233411-093", "Evening-Ok2")]);
        foreach (var (file, face) in fixtures)
        {
            using Mat frame = FaceSampler.LoadImage(Path.Combine(folder, $"frame-20261109-{file}.png"))!;
            var reading = FaceSampler.Analyze(frame);
            Assert.True(reading.FromDetection);

            // Yüzün dış sınırı: hücre merkezlerinin kapsadığı alan + yarım hücre.
            // Parça aralığı, bulunan merkezlerin gerçek uzaklığından (köşe merkezleri arası = 2 aralık).
            var cc = reading.CellCenters;
            float Dist(Point2f a, Point2f b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            float pitch = (Dist(cc[0], cc[2]) + Dist(cc[6], cc[8]) + Dist(cc[0], cc[6]) + Dist(cc[2], cc[8])) / 8;
            float minX = reading.CellCenters.Min(p => p.X) - pitch / 2, maxX = reading.CellCenters.Max(p => p.X) + pitch / 2;
            float minY = reading.CellCenters.Min(p => p.Y) - pitch / 2, maxY = reading.CellCenters.Max(p => p.Y) + pitch / 2;
            float side = Math.Max(maxX - minX, maxY - minY);

            // Kırpma: küp + her yanda kenarın %30'u (algılayıcının boyut aralığına uysun diye).
            float margin = side * 0.30f;
            var crop = new Rect((int)(minX - margin), (int)(minY - margin), (int)(maxX - minX + 2 * margin), (int)(maxY - minY + 2 * margin))
                .Intersect(new Rect(0, 0, frame.Width, frame.Height));
            using var cut = new Mat(frame, crop).Clone();

            // Küp (+ %2 pay) dışını bulanıklaştır (yüz tanınmasın).
            float keep = side * 0.02f;
            var cubeRect = new Rect((int)(minX - keep - crop.X), (int)(minY - keep - crop.Y), (int)(maxX - minX + 2 * keep), (int)(maxY - minY + 2 * keep))
                .Intersect(new Rect(0, 0, cut.Width, cut.Height));
            using var cubeCopy = new Mat(cut, cubeRect).Clone();
            // Güçlü bulanıklık (σ = 22 piksel): yüz tanınmaz. Pikselleştirme KULLANILMAZ: bloklar kusursuz kareler
            // oluşturur ve algılayıcı onları küp sanar (ilk denemede tam olarak bu oldu).
            // Önce küpün yeri çevresinden doldurulur (inpaint), SONRA bulanıklaştırılır: aksi halde bulanıklık küpün
            // parlak renklerini çevreye yayar ("hale"), küpün dış hattı ve kenar parçaların rengi bozulur.
            using (var mask = new Mat(cut.Size(), MatType.CV_8UC1, Scalar.All(0)))
            {
                Cv2.Rectangle(mask, cubeRect, Scalar.All(255), -1);
                using var background = new Mat();
                Cv2.Inpaint(cut, mask, background, 15, InpaintTypes.Telea);
                Cv2.GaussianBlur(background, cut, new Size(0, 0), 22);
            }
            cubeCopy.CopyTo(new Mat(cut, cubeRect));

            string target = Path.Combine(outDir, $"{face}.png");
            File.WriteAllBytes(target, cut.ImEncode(".png"));
            output.WriteLine($"{face}: {cut.Width}×{cut.Height} → {target}");
        }
    }

    /// <summary>Küp karelerinde kameranın 255'e kestiği (bilgisi kaybolmuş) piksellerin oranı, kare kare.</summary>
    [Fact]
    public void MeasureClipping()
    {
        string? folder = Environment.GetEnvironmentVariable("CUBEGUIDE_FRAMES");
        if (folder is null || !Directory.Exists(folder)) return;
        foreach (string file in Directory.GetFiles(folder, "*.png").Order())
        {
            using Mat frame = FaceSampler.LoadImage(file)!;
            using Mat bgr = FaceSampler.EnsureBgr(frame);
            var reading = FaceSampler.Analyze(frame);
            if (!reading.FromDetection) continue;
            int half = (int)(reading.CellSize * 0.25);
            var perCell = new List<string>();
            double total = 0;
            foreach (var c in reading.CellCenters)
            {
                var roi = new Rect((int)c.X - half, (int)c.Y - half, 2 * half, 2 * half).Intersect(new Rect(0, 0, bgr.Width, bgr.Height));
                using var cell = new Mat(bgr, roi);
                cell.GetArray(out Vec3b[] px);
                double clipped = px.Count(p => p.Item0 >= 250 || p.Item1 >= 250 || p.Item2 >= 250) / (double)px.Length;
                total += clipped;
                perCell.Add($"{clipped * 100:0}");
            }
            output.WriteLine($"{Path.GetFileNameWithoutExtension(file).Replace("frame-20261109-", "")}: kesilmiş piksel ort. %{total / 9 * 100:0}  [kare kare %: {string.Join(" ", perCell)}]");
        }
    }

    [Fact]
    public void DiagnoseEveningCrops()
    {
        string? outDir = Environment.GetEnvironmentVariable("CUBEGUIDE_DEBUG_OUT");
        if (outDir is null) return;
        foreach (string name in new[] { "Evening-Washed2", "Evening-Ok2", "Evening-Ok1" })
        {
            using var image = FaceSampler.LoadImage(Path.Combine(AppContext.BaseDirectory, "RealCube", $"{name}.png"))!;
            var reading = FaceSampler.Analyze(image);
            using var vis = image.Clone();
            foreach (var p in reading.CellCenters)
                Cv2.Circle(vis, new Point((int)p.X, (int)p.Y), (int)(reading.CellSize / 2), new Scalar(0, 200, 0), 3);
            Cv2.ImWrite(Path.Combine(outDir, name + "-crop-grid.png"), vis);

            using var bgr = FaceSampler.EnsureBgr(image);
            using var before = bgr.Clone();
            FaceSampler.RemoveHaze(bgr);
            bool hazeApplied = Cv2.Norm(before, bgr) > 0;
            output.WriteLine($"{name}: bulundu={reading.FromDetection}, sis düzeltmesi uygulandı={hazeApplied}, " +
                             $"Lab: {string.Join(" | ", reading.Colors.Select(c => $"{c.L:0},{c.A:0},{c.B:0}"))}");
        }
    }

    [Fact]
    public void DiagnoseCrops()
    {
        if (Environment.GetEnvironmentVariable("CUBEGUIDE_CROPS") is null) return;
        foreach (var face in new[] { Face.U, Face.R, Face.F, Face.D, Face.L, Face.B })
        {
            using var image = FaceSampler.LoadImage(Path.Combine(AppContext.BaseDirectory, "RealCube", $"{face}.png"))!;
            using var bgr = FaceSampler.EnsureBgr(image);
            FaceSampler.RemoveHaze(bgr);
            var (found, score) = GridFitDetector.DetectWithScore(bgr);
            var map = GridFitDetector.EvidenceMap.From(bgr);
            // Beklenen: küp ortada, kenarı kırpmanın 1/1,6'sı.
            var expected = new GridFitDetector.Pose(bgr.Width / 2.0, bgr.Height / 2.0, bgr.Height / 1.6, 0);
            var (best, bestScore) = GridFitDetector.Search(map);
            output.WriteLine($"{face} {bgr.Width}px: bulundu={found is not null} puan {score:0.000} | beklenen yer puanı {GridFitDetector.Score(map, expected):0.000} " +
                             $"{GridFitDetector.Parts(map, expected)} | en iyi: merkez ({best.CenterX:0},{best.CenterY:0}) kenar {best.Side:0}");
        }
    }

    [Fact]
    public void CompareTruePoseWithFound()
    {
        string? folder = Environment.GetEnvironmentVariable("CUBEGUIDE_FRAMES");
        if (folder is null || !Directory.Exists(folder)) return;
        foreach (string file in Directory.GetFiles(folder, "*.png").Order())
        {
            string name = Path.GetFileNameWithoutExtension(file).Replace("frame-20261109-", "");
            using Mat frame = FaceSampler.LoadImage(file)!;
            using Mat bgr = FaceSampler.EnsureBgr(frame);
            FaceSampler.RemoveHaze(bgr);
            using var small = new Mat();
            Cv2.Resize(bgr, small, new Size(640, 360), 0, 0, InterpolationFlags.Area);
            var map = GridFitDetector.EvidenceMap.From(small);

            var (x, y, side, angle) = Truth[name];
            var truePose = new GridFitDetector.Pose(x / 2, y / 2, side / 2, angle);
            var (found, foundScore) = GridFitDetector.Search(map);
            double offset = Math.Sqrt(Math.Pow(found.CenterX - x / 2, 2) + Math.Pow(found.CenterY - y / 2, 2)) / (side / 2 / 3);
            output.WriteLine($"{name}: bulunan {(offset < 0.4 ? "DOĞRU" : $"KAYMIŞ ({offset:0.0} hücre)")}");
            output.WriteLine($"   gerçek : puan {GridFitDetector.Score(map, truePose):0.000}  {GridFitDetector.Parts(map, truePose)}");
            output.WriteLine($"   bulunan: puan {foundScore:0.000}  {GridFitDetector.Parts(map, found)}  (kenar {found.Side * 2:0}, açı {found.AngleDegrees:0})");
        }
    }

    [Fact]
    public void DumpDetectorStages()
    {
        string? folder = Environment.GetEnvironmentVariable("CUBEGUIDE_FRAMES");
        string? outDir = Environment.GetEnvironmentVariable("CUBEGUIDE_DEBUG_OUT");
        if (folder is null || outDir is null || !Directory.Exists(folder)) return;
        Directory.CreateDirectory(outDir);

        foreach (string file in Directory.GetFiles(folder, "*.png").Order())
        {
            string name = Path.GetFileNameWithoutExtension(file).Replace("frame-20261109-", "");
            using Mat frame = FaceSampler.LoadImage(file)!;
            using Mat bgr = FaceSampler.EnsureBgr(frame);
            FaceSampler.RemoveHaze(bgr);

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (face, score) = GridFitDetector.DetectWithScore(bgr);
            long ms = watch.ElapsedMilliseconds;

            using var vis = bgr.Clone();
            if (face is not null)
                for (int i = 0; i < 9; i++)
                    Cv2.Circle(vis, new Point((int)face.Centers[i].X, (int)face.Centers[i].Y), (int)(face.CellSize / 2), new Scalar(0, 200, 0), 3);
            Cv2.ImWrite(Path.Combine(outDir, name + "-grid.png"), vis);

            // Küpsüz kontrol: bulunan yüz bölgesi çevresiyle doldurulur, tekrar aranır.
            double negative = double.NaN;
            if (face is not null)
            {
                using var mask = new Mat(bgr.Size(), MatType.CV_8UC1, Scalar.All(0));
                float half = face.CellSize / 0.86f * 1.8f;
                var c = face.Centers[4];
                Cv2.Rectangle(mask, new Rect((int)(c.X - half), (int)(c.Y - half), (int)(2 * half), (int)(2 * half)), Scalar.All(255), -1);
                using var empty = new Mat();
                Cv2.Inpaint(bgr, mask, empty, 9, InpaintTypes.Telea);
                negative = GridFitDetector.DetectWithScore(empty).Score;
                Cv2.ImWrite(Path.Combine(outDir, name + "-empty.png"), empty);
            }

            var reading = FaceSampler.Analyze(frame);
            output.WriteLine($"{name}: ızgara puanı {score:0.000} ({ms} ms), küpsüz puan {negative:0.000}, " +
                             $"analiz bulundu={reading.FromDetection}, tahmin [{string.Join(",", reading.Guesses)}]");
            output.WriteLine("   Lab: " + string.Join(" | ", reading.Colors.Select(c => $"{c.L:0},{c.A:0},{c.B:0}")));
        }
    }
}
