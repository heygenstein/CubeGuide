using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CubeGuide.Core;
using CubeGuide.Core.Scanning;
using CubeGuide.Desktop.Rendering;
using CubeGuide.Vision;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace CubeGuide.Desktop.ViewModels;

/// <summary>Canlı görüntünün üzerindeki bir çıkartma işareti (ekran koordinatında: ayna görünümü uygulanmış).</summary>
public partial class LiveCellViewModel : ObservableObject
{
    [ObservableProperty] public partial double Left { get; set; }
    [ObservableProperty] public partial double Top { get; set; }
    [ObservableProperty] public partial double Size { get; set; }
    [ObservableProperty] public partial double Angle { get; set; }
    [ObservableProperty] public partial Brush Fill { get; set; } = Brushes.Transparent;
    [ObservableProperty] public partial bool HasGlare { get; set; }
}

/// <summary>Fotoğrafta kullanıcının tıkladığı köşe işareti.</summary>
public sealed record CornerMarker(double X, double Y, string Label);

/// <summary>Tarama adımları listesindeki bir satır.</summary>
public partial class ScanStepViewModel(int index, ScanStep step) : ObservableObject
{
    public int Index { get; } = index;
    public string Title { get; } = step.Title;
    public ObservableCollection<Brush> Thumbnail { get; } = new(Enumerable.Repeat(EmptyBrush, 9));

    public static readonly Brush EmptyBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));

    [ObservableProperty] public partial bool IsCurrent { get; set; }
    [ObservableProperty] public partial bool IsDone { get; set; }
}

/// <summary>
/// Kamera tarama ekranının mantığı. Her ~33 ms'de bir kamera karesi alınır; çıkartmalar otomatik bulunur
/// (bulunamazsa sabit ızgara), renkler okunur, kalite ve sabitlik değerlendirilir. Kullanıcı "Bu yüzü al"
/// deyince son sabit karelerin ORTALAMA rengi kaydedilir. Altı yüz bitince ScanSession kesin sınıflandırmayı yapar.
///
/// Fotoğraf yedeği: kamera yerine bir fotoğraf yüklenebilir. Yüz otomatik bulunamazsa kullanıcı dört köşeye
/// tıklar; perspektif düzeltilip ızgaradan okunur.
/// </summary>
public partial class ScanViewModel : ObservableObject, IDisposable
{
    private readonly ScanSession session = new();
    private readonly StabilityTracker tracker = new(requiredFrames: 10);
    private readonly DispatcherTimer timer;
    private ICameraSource? source;
    private FaceReading? lastReading;
    private WriteableBitmap? preview;
    private Mat? photo;
    private readonly List<Point2f> photoCorners = [];

    public ScanViewModel()
    {
        for (int i = 0; i < ScanSession.Steps.Count; i++)
            Steps.Add(new ScanStepViewModel(i, ScanSession.Steps[i]));
        for (int i = 0; i < 9; i++)
            LiveCells.Add(new LiveCellViewModel());
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => OnTick(), Dispatcher.CurrentDispatcher);
        GoToStep(0);
    }

    /// <summary>Pencere, tarama tamamlanınca sonucu buradan alır.</summary>
    public event Action<ScanResult>? Completed;

    /// <summary>Bir yüz çekildiğinde (flaş animasyonu için).</summary>
    public event Action? Captured;

    /// <summary>Mevcut adımda kameraya bakması gereken yüz değişince (3D rehber için).</summary>
    public event Action<ScanStep>? StepChanged;

    public ObservableCollection<ScanStepViewModel> Steps { get; } = [];
    public ObservableCollection<LiveCellViewModel> LiveCells { get; } = [];
    public ObservableCollection<CornerMarker> CornerMarkers { get; } = [];

    [ObservableProperty] public partial ImageSource? Preview { get; set; }
    [ObservableProperty] public partial double FrameWidth { get; set; } = 1280;
    [ObservableProperty] public partial double FrameHeight { get; set; } = 720;
    [ObservableProperty] public partial double GridX { get; set; }
    [ObservableProperty] public partial double GridY { get; set; }
    [ObservableProperty] public partial double GridSize { get; set; }

    [ObservableProperty] public partial int CurrentStep { get; set; }
    [ObservableProperty] public partial string StepTitle { get; set; } = "";
    [ObservableProperty] public partial string StepInstruction { get; set; } = "";
    [ObservableProperty] public partial string StepCounter { get; set; } = "";
    [ObservableProperty] public partial double StabilityProgress { get; set; }
    [ObservableProperty] public partial string QualityMessage { get; set; } = "Kamera açılıyor…";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCenterWarning))]
    public partial string CenterWarning { get; set; } = "";

    public bool HasCenterWarning => CenterWarning.Length > 0;
    [ObservableProperty] public partial string CameraError { get; set; } = "";
    [ObservableProperty] public partial bool HasCameraError { get; set; }
    [ObservableProperty] public partial int CameraIndex { get; set; }
    [ObservableProperty] public partial bool IsStarting { get; set; }

    /// <summary>Algılama başarılı mı (arayüzde sabit ızgara silikleşir).</summary>
    [ObservableProperty] public partial bool IsDetected { get; set; }

    /// <summary>
    /// Ayna görünümü: önizleme yatayda çevrilir, küpü sağa götürünce ekranda da sağa gider (doğal hissettirir).
    /// Yalnızca GÖRÜNTÜYÜ etkiler; renkler her zaman çevrilmemiş görüntüden okunur, kaydedilen yüz doğru yöndedir.
    /// </summary>
    [ObservableProperty] public partial bool IsMirrored { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCameraMode))]
    public partial bool IsPhotoMode { get; set; }

    public bool IsCameraMode => !IsPhotoMode;

    /// <summary>Fotoğrafta yüz bulunamadı; kullanıcı köşeleri tıklıyor.</summary>
    [ObservableProperty] public partial bool IsSelectingCorners { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CaptureCommand))]
    public partial bool IsStable { get; set; }

    /// <summary>Okuma tam (9 çıkartma) ama kalite/sabitlik sağlanamıyor: "Yine de al" sunulur.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForceCaptureCommand))]
    public partial bool CanForceCapture { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FinishCommand))]
    public partial bool IsComplete { get; set; }

    public Face CurrentFace => ScanSession.Steps[CurrentStep].Face;

    public IReadOnlyList<int> CameraChoices { get; } = [0, 1, 2];

    private DateTime unstableSince = DateTime.Now;

    // ------------------------------------------------------------------ Kamera

    public async Task StartAsync(ICameraSource cameraSource)
    {
        source?.Dispose();
        source = cameraSource;
        CameraError = "";
        HasCameraError = false;
        IsStarting = true;
        QualityMessage = "Kamera açılıyor…";
        bool started = await source.StartAsync(); // kamera arka planda açılır; pencere donmaz
        IsStarting = false;
        if (!started)
        {
            CameraError = source.Error ?? "Kamera açılamadı.";
            HasCameraError = true;
            QualityMessage = "";
            return;
        }
        timer.Start();
    }

    [RelayCommand]
    private async Task RestartCamera()
    {
        LeavePhotoMode();
        await StartAsync(new WebcamSource(CameraIndex));
    }

    /// <summary>Birden çok kamera varsa (ör. laptop + harici) diğerini dener.</summary>
    [RelayCommand]
    private async Task UseCamera(int index)
    {
        CameraIndex = index;
        await RestartCamera();
    }

    // ------------------------------------------------------------------ Canlı dolan 3D küp

    /// <summary>
    /// Tarama sırasında 3D küpün güncel görünümü: (küp, önizleme kareleri). Önizleme kareleri yarı saydam çizilir.
    /// </summary>
    public event Action<CubeState, IReadOnlySet<int>>? PreviewCubeChanged;

    private CubeColor[]? lastPublishedLive;

    /// <summary>Pencere olaya abone olduktan sonra ilk görünümü ister.</summary>
    public void RefreshPreview() => PublishPreview(lastPublishedLive);

    /// <summary>
    /// 3D küpü yeniden oluşturur:
    ///  - kaydedilmiş yüzler: tam renkli (kaydedilen ölçümlerin renk tahmini),
    ///  - kameraya dönük yüz: kamerada şu an okunan renkler (yarı saydam önizleme),
    ///  - henüz taranmamış yüzler: boş cam; yalnızca beklenen merkez rengi soluk gösterilir (yön ipucu).
    /// Kesin renkleri tarama bitince ScanColorClassifier belirler; bu yalnızca canlı bir önizlemedir.
    /// </summary>
    private void PublishPreview(CubeColor[]? liveGuesses)
    {
        var cube = new CubeState();
        var preview = new HashSet<int>();
        for (int step = 0; step < ScanSession.Steps.Count; step++)
        {
            Face face = ScanSession.Steps[step].Face;
            int first = (int)face * 9;
            if (session.GetCapture(step) is { } captured)
            {
                for (int i = 0; i < 9; i++)
                    cube[first + i] = ScanColorClassifier.GuessLive(captured[i]);
            }
            else if (step == CurrentStep && liveGuesses is not null)
            {
                for (int i = 0; i < 9; i++)
                {
                    cube[first + i] = liveGuesses[i];
                    preview.Add(first + i);
                }
            }
            else
            {
                cube[first + 4] = CubeState.StandardCenterColor(face);
                preview.Add(first + 4);
            }
        }
        lastPublishedLive = liveGuesses;
        PreviewCubeChanged?.Invoke(cube, preview);
    }

    private bool isAnalyzing;

    /// <summary>
    /// Her ~33 ms: önizleme hemen güncellenir (akıcı görüntü), görüntü analizi ise ARKA PLANDA yapılır.
    /// Önceki analiz bitmeden yenisi başlatılmaz; böylece yavaş bir bilgisayarda bile arayüz donmaz,
    /// yalnızca analiz daha seyrek yapılır.
    /// </summary>
    private async void OnTick()
    {
        if (IsPhotoMode || source is null) return;
        if (source.Error is { } error)
        {
            CameraError = error;
            HasCameraError = true;
        }

        using Mat? frame = source.TryGetLatestFrame();
        if (frame is null || frame.Empty()) return;
        Mat bgr = FaceSampler.EnsureBgr(frame);
        bool mirrored = IsMirrored;
        UpdatePreview(bgr, mirrored);

        if (isAnalyzing)
        {
            bgr.Dispose();
            return;
        }
        isAnalyzing = true;
        try
        {
            FaceReading reading = await Task.Run(() => FaceSampler.Analyze(bgr));
            if (!IsPhotoMode) ProcessReading(reading, mirrored, isStill: false);
        }
        finally
        {
            bgr.Dispose();
            isAnalyzing = false;
        }
    }

    /// <summary>Okumayı değerlendirir: işaretleri günceller, sabitliği izler, mesajı seçer.</summary>
    private void ProcessReading(FaceReading reading, bool mirrored, bool isStill)
    {
        lastReading = reading;
        IsDetected = reading.FromDetection;
        UpdateMarkers(reading, mirrored);

        bool complete = reading.Guesses.All(g => g != CubeColor.None);

        // Canlı 3D önizleme: yalnızca gerçekten bir yüz görülüyorsa (algılandı veya 9 kare okundu) ve
        // okunan renkler değiştiyse güncellenir (boş arka plandaki rastgele renkler küpe yansımasın).
        CubeColor[]? live = reading.FromDetection || complete ? reading.Guesses : null;
        bool changed = live is null ? lastPublishedLive is not null
                     : lastPublishedLive is null || !live.SequenceEqual(lastPublishedLive);
        if (changed) PublishPreview(live);
        if (isStill)
        {
            // Fotoğraf hareket etmez: tek okuma yeterli, sabitlik beklenmez.
            tracker.Reset();
            for (int i = 0; i < 10; i++) tracker.Update(reading.Colors, qualityOk: !reading.HasGlare && !reading.IsTooDark, complete);
        }
        else
        {
            tracker.Update(reading.Colors, reading.QualityOk, complete);
        }

        StabilityProgress = tracker.Progress;
        IsStable = tracker.IsStable;
        if (IsStable || !complete) unstableSince = DateTime.Now;
        // Okuma tam ama 2,5 sn'dir kalite/sabitlik sağlanamıyorsa kullanıcı takılı kalmasın.
        CanForceCapture = complete && !IsStable && (DateTime.Now - unstableSince).TotalSeconds > 2.5;

        QualityMessage =
            reading.QualityMessage.Length > 0 ? reading.QualityMessage
            : !complete ? (reading.FromDetection
                ? "Bazı kareler okunamadı; küpü biraz daha yaklaştırın veya ışığa çevirin."
                : "Küpü kameraya gösterin: yüz kesikli çerçevenin içinde ve ekranı doldurmaya yakın olsun.")
            : IsStable ? "Görüntü sabit ✓  “Bu yüzü al”a basın (Boşluk tuşu)."
            : "Sabit tutun…";
    }

    private void UpdatePreview(Mat bgr, bool mirrored)
    {
        using var shown = new Mat();
        if (mirrored) Cv2.Flip(bgr, shown, FlipMode.Y);
        else bgr.CopyTo(shown);

        if (preview is null || preview.PixelWidth != shown.Width || preview.PixelHeight != shown.Height)
        {
            preview = shown.ToWriteableBitmap();
            Preview = preview;
            FrameWidth = shown.Width;
            FrameHeight = shown.Height;
            Rect grid = FaceSampler.GridRect(shown.Width, shown.Height);
            GridX = grid.X;
            GridY = grid.Y;
            GridSize = grid.Width;
        }
        else
        {
            WriteableBitmapConverter.ToWriteableBitmap(shown, preview); // aynı bitmap yeniden kullanılır (her karede yeni nesne yok)
        }
    }

    private void UpdateMarkers(FaceReading reading, bool mirrored)
    {
        for (int i = 0; i < 9; i++)
        {
            Point2f center = reading.CellCenters[i];
            double x = mirrored ? FrameWidth - center.X : center.X;
            var cell = LiveCells[i];
            cell.Size = reading.CellSize;
            cell.Left = x - reading.CellSize / 2;
            cell.Top = center.Y - reading.CellSize / 2;
            cell.Angle = mirrored ? -reading.AngleDegrees : reading.AngleDegrees;
            cell.Fill = reading.Guesses[i] == CubeColor.None ? Brushes.Transparent : CubeColorPalette.GetBrush(reading.Guesses[i]);
            cell.HasGlare = reading.Cells[i].HasGlare;
        }
    }

    // ------------------------------------------------------------------ Fotoğraf yedeği

    /// <summary>Fotoğraf yükler: yüz otomatik bulunursa doğrudan okunur, bulunamazsa köşe seçimi başlar.</summary>
    public void LoadPhoto(string path)
    {
        Mat? image;
        try
        {
            image = FaceSampler.LoadImage(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            QualityMessage = $"Fotoğraf okunamadı: {ex.Message}";
            return;
        }
        if (image is null)
        {
            QualityMessage = "Bu dosya bir resim olarak okunamadı (JPG veya PNG deneyin).";
            return;
        }

        photo?.Dispose();
        using (image) photo = FaceSampler.EnsureBgr(image);
        IsPhotoMode = true;
        photoCorners.Clear();
        CornerMarkers.Clear();
        UpdatePreview(photo, mirrored: false);

        var reading = FaceSampler.Analyze(photo);
        if (reading.FromDetection)
        {
            IsSelectingCorners = false;
            ProcessReading(reading, mirrored: false, isStill: true);
            if (IsStable) QualityMessage = "Fotoğrafta yüz bulundu ✓  Renkleri kontrol edip “Bu yüzü al”a basın.";
        }
        else
        {
            StartCornerSelection();
        }
    }

    [RelayCommand]
    private void StartCornerSelection()
    {
        if (photo is null) return;
        IsSelectingCorners = true;
        photoCorners.Clear();
        CornerMarkers.Clear();
        IsStable = false;
        CanForceCapture = false;
        StabilityProgress = 0;
        QualityMessage = "Yüzün köşelerine sırayla tıklayın: 1) sol üst  2) sağ üst  3) sağ alt  4) sol alt";
    }

    /// <summary>Fotoğrafa tıklanınca (görüntü pikseli koordinatında) çağrılır.</summary>
    public void OnPhotoClicked(double x, double y)
    {
        if (!IsPhotoMode || !IsSelectingCorners || photo is null) return;
        string[] labels = ["1", "2", "3", "4"];
        photoCorners.Add(new Point2f((float)x, (float)y));
        CornerMarkers.Add(new CornerMarker(x, y, labels[photoCorners.Count - 1]));
        if (photoCorners.Count < 4)
        {
            string[] next = ["sağ üst", "sağ alt", "sol alt"];
            QualityMessage = $"{photoCorners.Count}/4 köşe seçildi. Şimdi {next[photoCorners.Count - 1]} köşeye tıklayın.";
            return;
        }

        IsSelectingCorners = false;
        var reading = FaceSampler.AnalyzeQuad(photo, photoCorners.ToArray());
        // Köşelerden okunan hücre merkezlerini fotoğraf üzerine geri yansıt (işaretler doğru yerde görünsün).
        var mapped = MapGridToQuad(photoCorners.ToArray());
        double cellSize = Math.Sqrt(Math.Abs(Area(photoCorners))) / 3 * 0.86;
        double angle = Math.Atan2(photoCorners[1].Y - photoCorners[0].Y, photoCorners[1].X - photoCorners[0].X) * 180 / Math.PI;
        ProcessReading(reading with { CellCenters = mapped, CellSize = cellSize, AngleDegrees = angle, FromDetection = true },
                       mirrored: false, isStill: true);
        if (IsStable) QualityMessage = "Köşeler seçildi ✓  Renkleri kontrol edip “Bu yüzü al”a basın.";
    }

    [RelayCommand]
    private void LeavePhotoMode()
    {
        if (!IsPhotoMode) return;
        IsPhotoMode = false;
        IsSelectingCorners = false;
        CornerMarkers.Clear();
        photo?.Dispose();
        photo = null;
        preview = null; // kamera boyutuna göre yeniden oluşturulsun
        tracker.Reset();
        QualityMessage = "Kameraya dönüldü.";
    }

    /// <summary>
    /// Düz 3×3 ızgaranın hücre merkezlerini, seçilen dört köşeli yüze perspektif dönüşümüyle yansıtır
    /// (okumada kullanılan dönüşümün tersi; işaretler fotoğrafta tam doğru yere düşer).
    /// </summary>
    private static Point2f[] MapGridToQuad(Point2f[] quad)
    {
        Point2f[] square = [new(0, 0), new(3, 0), new(3, 3), new(0, 3)];
        using Mat homography = Cv2.GetPerspectiveTransform(square, quad);
        var gridCenters = new Point2f[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                gridCenters[r * 3 + c] = new Point2f(c + 0.5f, r + 0.5f);
        return Cv2.PerspectiveTransform(gridCenters, homography);
    }

    private static double Area(List<Point2f> p) =>
        0.5 * Enumerable.Range(0, p.Count).Sum(i => p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y);

    // ------------------------------------------------------------------ Adımlar

    [RelayCommand(CanExecute = nameof(IsStable))]
    private void Capture() => CaptureCurrent(tracker.AveragedColors ?? lastReading?.Colors);

    /// <summary>Kalite uyarısı sürerken kullanıcının yine de çekmesi (renkler sonra kontrol ekranında düzeltilebilir).</summary>
    [RelayCommand(CanExecute = nameof(CanForceCapture))]
    private void ForceCapture() => CaptureCurrent(lastReading?.Colors);

    private void CaptureCurrent(LabColor[]? colors)
    {
        if (colors is null) return;
        int step = CurrentStep;
        session.Capture(step, colors);
        UpdateThumbnail(step);
        CheckCenter(step);
        int duplicate = session.FindDuplicateOf(step);
        if (duplicate >= 0)
            CenterWarning = $"Bu yüz, {ScanSession.Steps[duplicate].Title} ile aynı görünüyor. Aynı yüzü iki kez göstermiş " +
                            $"olabilirsiniz; {ScanSession.Steps[step].Title} için “Tekrar çek”e basın.";
        Captured?.Invoke();
        tracker.Reset();
        if (IsPhotoMode) LeavePhotoMode();

        IsComplete = session.IsComplete;
        int next = session.NextStep;
        if (next >= 0) GoToStep(next);
        else
        {
            QualityMessage = "Altı yüz de çekildi. Kontrol edip “Bitir ve kontrole geç”e basın.";
            foreach (var s in Steps) s.IsCurrent = false;
            PublishPreview(null);
        }
    }

    [RelayCommand]
    private void SelectStep(ScanStepViewModel step) => GoToStep(step.Index);

    [RelayCommand]
    private void Retake(ScanStepViewModel step)
    {
        session.Clear(step.Index);
        step.IsDone = false;
        for (int i = 0; i < 9; i++) step.Thumbnail[i] = ScanStepViewModel.EmptyBrush;
        IsComplete = false;
        GoToStep(step.Index);
    }

    /// <summary>Çekilmiş yüzü 90° döndürür (küp yanlış yönde tutulduysa).</summary>
    [RelayCommand]
    private void Rotate(ScanStepViewModel step)
    {
        if (!session.IsCaptured(step.Index)) return;
        session.RotateClockwise(step.Index);
        UpdateThumbnail(step.Index);
        PublishPreview(lastPublishedLive); // döndürülen yüz 3D küpte de dönsün
    }

    [RelayCommand(CanExecute = nameof(IsComplete))]
    private void Finish()
    {
        timer.Stop();
        Completed?.Invoke(session.Classify());
    }

    private void GoToStep(int index)
    {
        CurrentStep = index;
        var step = ScanSession.Steps[index];
        StepTitle = step.Title;
        StepInstruction = step.Instruction;
        StepCounter = $"Adım {index + 1} / {ScanSession.Steps.Count}";
        foreach (var s in Steps) s.IsCurrent = s.Index == index;
        tracker.Reset();
        unstableSince = DateTime.Now;
        StepChanged?.Invoke(step);
        PublishPreview(null); // yeni yüzün canlı renkleri ilk okumada gelir
    }

    private void UpdateThumbnail(int step)
    {
        var capture = session.GetCapture(step)!;
        for (int i = 0; i < 9; i++)
            Steps[step].Thumbnail[i] = CubeColorPalette.GetBrush(ScanColorClassifier.GuessLive(capture[i]));
        Steps[step].IsDone = true;
    }

    /// <summary>Çekilen yüzün merkezi beklenen renkte değilse uyarır (farklı renk düzenli küpler olabilir; engellemez).</summary>
    private void CheckCenter(int step)
    {
        Face face = ScanSession.Steps[step].Face;
        CubeColor expected = CubeState.StandardCenterColor(face);
        CubeColor seen = ScanColorClassifier.GuessLive(session.GetCapture(step)![4]);
        CenterWarning = seen == expected ? "" :
            $"{ScanSession.Steps[step].Title}: merkezin {CubeColorInfo.TurkishName(expected).ToLowerInvariant()} olması beklenirdi, " +
            $"{CubeColorInfo.TurkishName(seen).ToLowerInvariant()} görüldü. Doğru yüzü gösterdiyseniz (farklı renk düzenli küp) devam edebilirsiniz; " +
            "değilse “Tekrar çek”e basın.";
    }

    public void Dispose()
    {
        timer.Stop();
        source?.Dispose();
        source = null;
        photo?.Dispose();
        photo = null;
    }
}
