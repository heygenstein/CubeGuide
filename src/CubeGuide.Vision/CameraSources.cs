using CubeGuide.Core;
using OpenCvSharp;

namespace CubeGuide.Vision;

/// <summary>Görüntü kaynağı: gerçek kamera veya (test/demo için) yapay küp görüntüsü.</summary>
public interface ICameraSource : IDisposable
{
    /// <summary>
    /// Kaynağı başlatır. Kamera açmak birkaç saniye sürebildiği için arka planda yapılır;
    /// arayüz bu sırada donmaz. Başarısızsa false döner ve <see cref="Error"/> doldurulur.
    /// </summary>
    Task<bool> StartAsync();

    /// <summary>En son kareyi KOPYA olarak verir (çağıran Dispose etmeli); henüz kare yoksa null.</summary>
    Mat? TryGetLatestFrame();

    void Stop();

    string? Error { get; }

    /// <summary>Kameradan şimdiye dek gelen kare sayısı (donma tanısı: sayı artmıyorsa kamera kare vermiyor).</summary>
    long FrameCount => 0;

    /// <summary>
    /// Pozlamayı adım adım değiştirmeyi ister (−1: bir kademe karanlık, +1: bir kademe aydınlık). Desteklemeyen
    /// kaynak bunu yok sayar. Kamera, pozlamayı karanlık odaya göre ayarlayınca ekran ışığındaki küp aşırı parlak
    /// çıkar ve açık renkler beyaza yaklaşır; küpe göre pozlamak renkleri geri getirir.
    /// </summary>
    void RequestExposureStep(int steps) { }

    /// <summary>Pozlama denetimi kullanılamıyorsa (kamera desteklemiyor) kısa açıklama; yoksa null.</summary>
    string? ExposureUnavailableReason => null;
}

/// <summary>
/// Bilgisayarın kamerası (laptopun dahili kamerası dahil). Kareler arka plandaki bir iş parçacığında
/// okunur; arayüz yalnızca en son kareyi alır. Böylece kamera yavaşlasa bile arayüz donmaz.
/// </summary>
public sealed class WebcamSource(int cameraIndex = 0) : ICameraSource
{
    private readonly object frameLock = new();
    private Mat? latestFrame;
    private CancellationTokenSource? cancellation;
    private Task? readLoop;

    public string? Error { get; private set; }

    private long frameCount;
    public long FrameCount => Interlocked.Read(ref frameCount);

    /// <summary>
    /// Media Foundation'ın "donanım dönüşümleri" bazı Windows kameralarında açılışı 5-30 sn geciktirir.
    /// OpenCV bu ayarı ortam değişkeninden, video modülü İLK kullanıldığında okur; bu yüzden herhangi bir
    /// kamera açılmadan önce (uygulama başlarken) çağrılmalıdır. Birden çok çağrı zararsızdır.
    /// </summary>
    public static void ConfigureBackends()
    {
        Environment.SetEnvironmentVariable("OPENCV_VIDEOIO_MSMF_ENABLE_HW_TRANSFORMS", "0");
    }

    /// <summary>Son açılışın süre ve arka uç bilgisi (tanı için kayıt dosyasına da yazılır).</summary>
    public string? LastOpenReport { get; private set; }

    public async Task<bool> StartAsync()
    {
        Stop();
        Error = null;

        VideoCapture? capture = await Task.Run(OpenCamera);
        if (capture is null)
        {
            Error = "Kamera açılamadı. Kameranın bağlı olduğundan, başka bir uygulamanın (Teams, Zoom, tarayıcı) " +
                    "kullanmadığından ve Windows Ayarları › Gizlilik ve güvenlik › Kamera bölümünde " +
                    "“Masaüstü uygulamalarının kameraya erişmesine izin ver” seçeneğinin açık olduğundan emin olun.";
            return false;
        }

        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        readLoop = Task.Run(() => ReadLoop(capture, token), token);
        return true;
    }

    /// <summary>
    /// Kamerayı açar; ilk kare gelene kadar bekler.
    ///
    /// Hız için:
    ///  - Önce DirectShow denenir: Windows'ta genellikle en hızlı açılan arka uçtur. Olmazsa Media Foundation.
    ///  - Çözünürlük açılış SIRASINDA istenir. Açtıktan sonra değiştirmek sürücüyü baştan yapılandırır (saniyeler sürer).
    ///  - DirectShow'da MJPG istenir: sıkıştırılmamış (YUY2) 1280×720 birçok kamerada yalnızca 5-10 kare/sn verir
    ///    (takılan görüntü + uzun pozlama yüzünden hareket bulanıklığı). MJPG ile 30 kare/sn alınır.
    /// Her denemenin süresi <see cref="LastOpenReport"/>'a ve tanı kaydına yazılır.
    /// </summary>
    private VideoCapture? OpenCamera()
    {
        var report = new List<string>();
        var total = System.Diagnostics.Stopwatch.StartNew();
        foreach (var api in new[] { VideoCaptureAPIs.DSHOW, VideoCaptureAPIs.MSMF })
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            VideoCapture capture;
            try
            {
                int[] parameters =
                [
                    (int)VideoCaptureProperties.FrameWidth, 1280,
                    (int)VideoCaptureProperties.FrameHeight, 720,
                ];
                capture = new VideoCapture(cameraIndex, api, parameters);
            }
            catch (OpenCVException ex)
            {
                report.Add($"{api}: hata ({ex.Message}) {watch.ElapsedMilliseconds} ms");
                continue;
            }
            if (!capture.IsOpened())
            {
                report.Add($"{api}: açılmadı {watch.ElapsedMilliseconds} ms");
                capture.Dispose();
                continue;
            }
            if (api == VideoCaptureAPIs.DSHOW)
            {
                // Desteklemeyen kamera bunu yok sayar; zararı yok.
                capture.Set(VideoCaptureProperties.FourCC, VideoWriter.FourCC('M', 'J', 'P', 'G'));
            }
            long openMs = watch.ElapsedMilliseconds;
            openedApi = api;

            // Bazı sürücüler açılır ama kare vermez; kısa bir süre dene.
            using var probe = new Mat();
            for (int i = 0; i < 20; i++)
            {
                if (capture.Read(probe) && !probe.Empty())
                {
                    report.Add($"{api}: açıldı {openMs} ms, ilk kare {watch.ElapsedMilliseconds} ms, " +
                               $"{probe.Width}×{probe.Height}, {capture.Fps:0} fps, toplam {total.ElapsedMilliseconds} ms");
                    WriteReport(report);
                    return capture;
                }
                Thread.Sleep(50);
            }
            report.Add($"{api}: açıldı ama kare gelmedi {watch.ElapsedMilliseconds} ms");
            capture.Dispose();
        }
        WriteReport(report);
        return null;
    }

    private void WriteReport(List<string> lines)
    {
        LastOpenReport = string.Join("; ", lines);
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CubeGuide");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "camera.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} kamera {cameraIndex}: {LastOpenReport}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------------ pozlama denetimi

    private VideoCaptureAPIs openedApi;
    private int pendingExposureSteps;
    private double? originalExposure;
    private bool exposureChanged;

    public string? ExposureUnavailableReason { get; private set; }

    /// <summary>İstek kaydedilir; kamera ayarı okuma döngüsünde, iki kare arasında yapılır (aynı anda erişim olmasın).</summary>
    public void RequestExposureStep(int steps) => Interlocked.Add(ref pendingExposureSteps, steps);

    /// <summary>
    /// DirectShow'da pozlama, 2 tabanında logaritmik saniyedir (−6 ≈ 1/64 sn): bir kademe = ışık yarıya iner.
    /// Değer elle verilince kamera otomatik pozlamadan çıkar. Kural: başlangıçtaki değerden ASLA daha parlak
    /// yapılmaz (en fazla kameranın kendi ayarına geri dönülür). Her değişiklik camera.log'a yazılır.
    /// </summary>
    private void ApplyExposure(VideoCapture capture, int steps)
    {
        if (ExposureUnavailableReason is not null) return;
        if (openedApi != VideoCaptureAPIs.DSHOW)
        {
            ExposureUnavailableReason = $"pozlama denetimi yalnızca DirectShow'da (açılan: {openedApi})";
            Log(ExposureUnavailableReason);
            return;
        }
        double current = capture.Get(VideoCaptureProperties.Exposure);
        originalExposure ??= current;
        double target = Math.Clamp(current + steps, -13, originalExposure.Value);
        if (target == current) return;

        var timing = System.Diagnostics.Stopwatch.StartNew();
        bool accepted = capture.Set(VideoCaptureProperties.Exposure, target);
        double after = capture.Get(VideoCaptureProperties.Exposure);
        Log($"pozlama {current:0.#} → {target:0.#} istendi; kabul={accepted}, okunan={after:0.#}, {timing.ElapsedMilliseconds} ms");
        if (!accepted || Math.Abs(after - current) < 0.01)
        {
            ExposureUnavailableReason = "kamera pozlama ayarını kabul etmiyor";
            Log(ExposureUnavailableReason);
            return;
        }
        exposureChanged = true;
    }

    /// <summary>Kapanırken kameranın kendi otomatik pozlaması geri verilir (ayar sürücüde kalıcı olabilir).</summary>
    private void RestoreExposure(VideoCapture capture)
    {
        if (!exposureChanged) return;
        if (originalExposure is { } original) capture.Set(VideoCaptureProperties.Exposure, original);
        bool auto = capture.Set(VideoCaptureProperties.AutoExposure, 1);
        Log($"otomatik pozlama geri verildi: {auto} (ilk değer {originalExposure:0.#})");
        exposureChanged = false;
    }

    private void Log(string text)
    {
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CubeGuide");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "camera.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} kamera {cameraIndex}: {text}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void ReadLoop(VideoCapture capture, CancellationToken token)
    {
        int failures = 0;
        using (capture)
        {
            try
            {
                ReadFrames(capture, token, ref failures);
            }
            finally
            {
                RestoreExposure(capture);
            }
        }
    }

    private void ReadFrames(VideoCapture capture, CancellationToken token, ref int failures)
    {
        {
            while (!token.IsCancellationRequested)
            {
                int steps = Interlocked.Exchange(ref pendingExposureSteps, 0);
                if (steps != 0) ApplyExposure(capture, steps);

                var frame = new Mat();
                if (!capture.Read(frame) || frame.Empty())
                {
                    frame.Dispose();
                    if (++failures > 100)
                    {
                        Error = "Kameradan görüntü alınamıyor (bağlantı kesilmiş olabilir).";
                        return;
                    }
                    Thread.Sleep(20);
                    continue;
                }
                failures = 0;
                lock (frameLock)
                {
                    latestFrame?.Dispose();
                    latestFrame = frame;
                }
                Interlocked.Increment(ref frameCount);
            }
        }
    }

    public Mat? TryGetLatestFrame()
    {
        lock (frameLock) return latestFrame?.Clone();
    }

    public void Stop()
    {
        cancellation?.Cancel();
        try { readLoop?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        cancellation?.Dispose();
        cancellation = null;
        readLoop = null;
        lock (frameLock)
        {
            latestFrame?.Dispose();
            latestFrame = null;
        }
    }

    public void Dispose() => Stop();
}

/// <summary>
/// Yapay kamera: verilen küpün istenen yüzünü gerçekçi bir sahnede çizer (eğiklik, perspektif, ışık farkı,
/// gürültü, dağınık arka plan). Gerçek kamera olmadan tarama akışını uçtan uca denemek ve testler için kullanılır.
/// Her yüz için sahne bir kez üretilir; her karede yalnızca hafif gürültü eklenir (elde tutulan küp gibi).
/// </summary>
public sealed class SyntheticCameraSource(CubeState cube, Func<Face> currentFace, int seed = 7) : ICameraSource
{
    private readonly Dictionary<Face, Mat> cache = new();

    public string? Error => null;
    public Task<bool> StartAsync() => Task.FromResult(true);
    public void Stop() { }

    public Mat? TryGetLatestFrame()
    {
        Face face = currentFace();
        if (!cache.TryGetValue(face, out Mat? frame))
        {
            var scene = SyntheticScene.Random(new Random(seed * 31 + (int)face));
            frame = SyntheticCubeRenderer.Render(cube, face, scene, out _);
            cache[face] = frame;
        }
        var copy = frame.Clone();
        using var noise = new Mat(copy.Size(), MatType.CV_8UC3);
        Cv2.Randu(noise, Scalar.All(0), Scalar.All(4));
        Cv2.Add(copy, noise, copy);
        return copy;
    }

    public void Dispose()
    {
        foreach (var frame in cache.Values) frame.Dispose();
        cache.Clear();
    }
}
