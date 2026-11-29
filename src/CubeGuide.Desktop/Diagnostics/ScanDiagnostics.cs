using System.Diagnostics;
using System.IO;
using System.Text;
using CubeGuide.Core;
using CubeGuide.Core.Scanning;
using CubeGuide.Vision;
using OpenCvSharp;

namespace CubeGuide.Desktop.Diagnostics;

/// <summary>
/// TEST DÖNEMİ tanı kayıtları (yalnızca bu bilgisayarda, %LOCALAPPDATA%\CubeGuide altında kalır):
///  1) Her çekilen yüzün ham kamera karesi + okunan renkler → frames\scan-&lt;zaman&gt;\
///     (tarama yanlış çıkınca hangi yüzün nerede yanlış okunduğu sonradan görülebilsin).
///  2) Donma ölçümü → perf.log: arayüzün takıldığı anlar, kameranın kare vermediği boşluklar,
///     analiz ve 3D güncelleme süreleri, 5 saniyelik özetler.
/// Dosya yazımı arka planda yapılır; arayüzü yavaşlatmaz.
/// </summary>
public sealed class ScanDiagnostics
{
    private static readonly string Root =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CubeGuide");

    private readonly string scanFolder = Path.Combine(Root, "frames", $"scan-{DateTime.Now:yyyyMMdd-HHmmss}");
    private readonly object writeLock = new();

    // ------------------------------------------------------------------ 1) Çekilen yüzler

    /// <summary>Çekilen yüzün karesini ve okumasını arka planda kaydeder. <paramref name="frame"/> sahipliği buraya geçer.</summary>
    public void SaveCapture(int step, Face face, Mat? frame, FaceReading? reading, IReadOnlyList<LabColor> captured, bool forced)
    {
        var text = new StringBuilder();
        text.AppendLine($"[{DateTime.Now:HH:mm:ss.fff}] adım {step + 1} yüz {face}{(forced ? " (Yine de al)" : "")}");
        if (reading is not null)
        {
            text.AppendLine($"  küp bulundu={reading.FromDetection} tutulan={reading.IsHeldDetection} hücre={reading.CellSize:0.0}px " +
                            $"açı={reading.AngleDegrees:0.0}° bulanık={reading.IsBlurry} parlama={reading.HasGlare} " +
                            $"karanlık={reading.IsTooDark} soluk={reading.IsWashedOut}");
            text.AppendLine("  hücre merkezleri: " + string.Join(" ", reading.CellCenters.Select(p => $"({p.X:0},{p.Y:0})")));
        }
        for (int i = 0; i < captured.Count; i++)
        {
            LabColor c = captured[i];
            text.AppendLine($"  {i}: L={c.L:0.0} a={c.A:0.0} b={c.B:0.0}  canlı tahmin={ScanColorClassifier.GuessLive(c)}");
        }

        string pngPath = Path.Combine(scanFolder, $"{step + 1}-{face}.png");
        Task.Run(() =>
        {
            try
            {
                lock (writeLock)
                {
                    Directory.CreateDirectory(scanFolder);
                    if (frame is not null && !frame.Empty())
                    {
                        using Mat bgr = FaceSampler.EnsureBgr(frame);
                        File.WriteAllBytes(pngPath, bgr.ImEncode(".png"));
                    }
                    File.AppendAllText(Path.Combine(scanFolder, "okumalar.txt"), text.ToString());
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally
            {
                frame?.Dispose();
            }
        });
    }

    /// <summary>Okumalar dosyasına serbest bir not ekler (ör. reddedilen çekim).</summary>
    public void Note(string text) =>
        Append(Path.Combine(scanFolder, "okumalar.txt"), $"[{DateTime.Now:HH:mm:ss.fff}] NOT: {text}{Environment.NewLine}", createFolder: true);

    /// <summary>Tarama bitince sınıflandırılan küp yazılır (kayıtlı karelerle karşılaştırmak için).</summary>
    public void SaveResult(ScanResult result)
    {
        var text = new StringBuilder($"[{DateTime.Now:HH:mm:ss.fff}] SONUÇ\n");
        foreach (Face face in FaceInfo.All)
            text.AppendLine($"  {face}: " + string.Join("", Enumerable.Range(0, 9).Select(i => Letter(result.Cube[(int)face * 9 + i]))));
        text.AppendLine($"  emin olunamayan kare: {result.UncertainCount}");
        foreach (string note in result.Notes) text.AppendLine("  not: " + note);
        var validation = CubeValidator.Validate(result.Cube);
        text.AppendLine($"  geçerli={validation.IsValid}");
        foreach (string error in validation.Errors) text.AppendLine("  HATA: " + error);
        Append(Path.Combine(scanFolder, "okumalar.txt"), text.ToString(), createFolder: true);
    }

    private static char Letter(CubeColor c) => c == CubeColor.None ? '.' : c.ToString()[0];

    // ------------------------------------------------------------------ 2) Donma ölçümü

    private const double TickGapLimitMs = 150;   // DispatcherTimer 33 ms'de bir; 150 ms'den uzun boşluk = arayüz takıldı
    private const double FrameGapLimitMs = 400;  // bu kadar süre yeni kamera karesi gelmediyse kamera takıldı
    private const double SlowWorkLimitMs = 60;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastTickAt = -1;
    private long lastFrameCount = -1;
    private double lastFrameChangeAt;
    private bool frameStallReported;

    private double summaryStart;
    private int ticks, analyses, previews;
    private double maxTickGap, maxUiWork, maxAnalysis, sumAnalysis, maxPreview;
    private long framesAtSummaryStart = -1;
    private int gen0AtStart = GC.CollectionCount(0), gen2AtStart = GC.CollectionCount(2);

    public double Now => clock.Elapsed.TotalMilliseconds;

    /// <summary>Her zamanlayıcı adımının başında çağrılır.</summary>
    public void OnTick(long frameCount)
    {
        double now = Now;
        if (lastTickAt >= 0)
        {
            double gap = now - lastTickAt;
            maxTickGap = Math.Max(maxTickGap, gap);
            if (gap > TickGapLimitMs) Perf($"ARAYÜZ TAKILDI: {gap:0} ms adım gelmedi");
        }
        lastTickAt = now;
        ticks++;

        if (frameCount != lastFrameCount)
        {
            if (frameStallReported) Perf($"kamera yeniden kare veriyor ({now - lastFrameChangeAt:0} ms boşluk)");
            frameStallReported = false;
            lastFrameCount = frameCount;
            lastFrameChangeAt = now;
        }
        else if (!frameStallReported && now - lastFrameChangeAt > FrameGapLimitMs)
        {
            frameStallReported = true;
            Perf($"KAMERA TAKILDI: {now - lastFrameChangeAt:0} ms'dir yeni kare yok");
        }

        if (framesAtSummaryStart < 0) framesAtSummaryStart = frameCount;
        if (now - summaryStart >= 5000) WriteSummary(now, frameCount);
    }

    public void OnUiWork(double ms, string what)
    {
        maxUiWork = Math.Max(maxUiWork, ms);
        if (ms > SlowWorkLimitMs) Perf($"yavaş arayüz işi: {what} {ms:0} ms");
    }

    public void OnAnalysis(double ms)
    {
        analyses++;
        sumAnalysis += ms;
        maxAnalysis = Math.Max(maxAnalysis, ms);
        if (ms > 400) Perf($"yavaş analiz: {ms:0} ms");
    }

    public void OnPreview(double ms)
    {
        previews++;
        maxPreview = Math.Max(maxPreview, ms);
        if (ms > SlowWorkLimitMs) Perf($"yavaş 3D güncelleme: {ms:0} ms");
    }

    private void WriteSummary(double now, long frameCount)
    {
        double seconds = (now - summaryStart) / 1000;
        int gen0 = GC.CollectionCount(0) - gen0AtStart, gen2 = GC.CollectionCount(2) - gen2AtStart;
        Perf($"özet {seconds:0.0} sn: kamera {(frameCount - framesAtSummaryStart) / seconds:0.0} fps, adım {ticks / seconds:0.0}/sn " +
             $"(en uzun boşluk {maxTickGap:0} ms, en uzun iş {maxUiWork:0} ms), analiz {analyses / seconds:0.0}/sn " +
             $"(ort {(analyses > 0 ? sumAnalysis / analyses : 0):0} ms, en uzun {maxAnalysis:0} ms), 3D {previews} kez " +
             $"(en uzun {maxPreview:0} ms), GC0={gen0} GC2={gen2}, bellek {GC.GetTotalMemory(false) / 1048576} MB");
        summaryStart = now;
        ticks = analyses = previews = 0;
        maxTickGap = maxUiWork = maxAnalysis = sumAnalysis = maxPreview = 0;
        framesAtSummaryStart = frameCount;
        gen0AtStart = GC.CollectionCount(0);
        gen2AtStart = GC.CollectionCount(2);
    }

    private void Perf(string text) =>
        Append(Path.Combine(Root, "perf.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}{Environment.NewLine}", createFolder: false);

    private void Append(string path, string text, bool createFolder) => Task.Run(() =>
    {
        try
        {
            lock (writeLock)
            {
                Directory.CreateDirectory(createFolder ? scanFolder : Root);
                File.AppendAllText(path, text);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    });
}
