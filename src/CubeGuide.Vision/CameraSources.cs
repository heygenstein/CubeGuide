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

    /// <summary>Windows'ta önce Media Foundation, olmazsa DirectShow denenir; ilk kare gelene kadar beklenir.</summary>
    private VideoCapture? OpenCamera()
    {
        foreach (var api in new[] { VideoCaptureAPIs.MSMF, VideoCaptureAPIs.DSHOW, VideoCaptureAPIs.ANY })
        {
            var capture = new VideoCapture(cameraIndex, api);
            if (!capture.IsOpened())
            {
                capture.Dispose();
                continue;
            }
            capture.Set(VideoCaptureProperties.FrameWidth, 1280);
            capture.Set(VideoCaptureProperties.FrameHeight, 720);

            // Bazı sürücüler açılır ama kare vermez; birkaç deneme yap.
            using var probe = new Mat();
            for (int i = 0; i < 15; i++)
            {
                if (capture.Read(probe) && !probe.Empty()) return capture;
                Thread.Sleep(60);
            }
            capture.Dispose();
        }
        return null;
    }

    private void ReadLoop(VideoCapture capture, CancellationToken token)
    {
        int failures = 0;
        using (capture)
        {
            while (!token.IsCancellationRequested)
            {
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
