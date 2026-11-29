using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using CubeGuide.Core;
using CubeGuide.Core.Scanning;
using CubeGuide.Desktop.Rendering;
using CubeGuide.Desktop.ViewModels;
using CubeGuide.Vision;

namespace CubeGuide.Desktop;

/// <summary>
/// Kamera tarama penceresi. Mantık ScanViewModel'dedir; burada yalnızca görsel işler yapılır:
/// 3D yön rehberinin kamerasını döndürmek, çekim flaşı ve ızgara dışını karartma.
/// </summary>
public partial class ScanWindow : Window
{
    private readonly CubeRenderer3D guide = new();
    private readonly ICameraSource cameraSource;

    public ScanWindow(ICameraSource cameraSource)
    {
        this.cameraSource = cameraSource;
        InitializeComponent();
        WindowStyling.ApplyPaperTitleBar(this);
        DataContext = ViewModel;

        // Rehber küp = TARANAN küp: boş başlar, tarama ilerledikçe canlı olarak dolar.
        GuideViewport.Children.Add(guide.Visual);
        ViewModel.PreviewCubeChanged += (cube, preview, measured) => guide.ShowState(cube, preview, measured);
        ViewModel.RefreshPreview();

        // Ayna görünümü açıkken 3D küpün GÖRÜNTÜSÜ de aynalanır; böylece kameradaki yüz ile küpteki yüz
        // sağ-sol aynı görünür. Yalnızca çizimi etkiler: kaydedilen renkler ve yerleri değişmez.
        GuideViewport.RenderTransformOrigin = new Point(0.5, 0.5);
        void ApplyMirror() => GuideViewport.RenderTransform =
            new System.Windows.Media.ScaleTransform(ViewModel.IsMirrored && ViewModel.IsCameraMode ? -1 : 1, 1);
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ScanViewModel.IsMirrored) or nameof(ScanViewModel.IsPhotoMode)) ApplyMirror();
        };
        ApplyMirror();

        ViewModel.StepChanged += AnimateGuide;
        ViewModel.Captured += PlayFlash;
        ViewModel.Completed += result =>
        {
            Result = result;
            Close();
        };

        Loaded += async (_, _) =>
        {
            AnimateGuide(ScanSession.Steps[ViewModel.CurrentStep]);
            await ViewModel.StartAsync(cameraSource);
        };
        Closed += (_, _) => ViewModel.Dispose();
    }

    public ScanViewModel ViewModel { get; } = new();

    /// <summary>Tarama tamamlandıysa sonuç; kullanıcı pencereyi kapattıysa null.</summary>
    public ScanResult? Result { get; private set; }

    private void LoadPhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Resim (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp",
            Title = $"{ViewModel.StepTitle} için fotoğraf seçin",
        };
        if (dialog.ShowDialog(this) == true) ViewModel.LoadPhoto(dialog.FileName);
    }

    /// <summary>Fotoğraf modunda köşe seçimi: tıklama konumu görüntü pikseli olarak alınır (Viewbox ölçeği otomatik çözülür).</summary>
    private void FrameSurface_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        Point position = e.GetPosition(FrameSurface);
        ViewModel.OnPhotoClicked(position.X, position.Y);
    }

    /// <summary>
    /// Taranan küpü, hedef yüz izleyiciye ve istenen yüz yukarıya bakacak şekilde yumuşakça döndürür.
    /// </summary>
    private void AnimateGuide(ScanStep step)
    {
        IntVector3 n = FaceInfo.Normal(step.Face), up = FaceInfo.Normal(step.UpFace);
        IntVector3 right = up.Cross(n);
        // Kamera hedef yüzün önünde, biraz yukarıda ve SOLUNDA durur. Tarama sırası (F → R → B → L, küp her
        // seferinde sola çevrilir) nedeniyle solda az önce taranan yüz görünür: küpün dolduğu gözle izlenir.
        // Not: WPF'te FieldOfView YATAY açıdır; geniş ve kısa panelde küp sığsın diye uzaktan bakılır.
        var position = new Point3D(
            n.X * 11 + up.X * 4.2 - right.X * 5.2,
            n.Y * 11 + up.Y * 4.2 - right.Y * 5.2,
            n.Z * 11 + up.Z * 4.2 - right.Z * 5.2);

        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var duration = TimeSpan.FromMilliseconds(750);
        GuideCamera.BeginAnimation(ProjectionCamera.PositionProperty, new Point3DAnimation(position, duration) { EasingFunction = ease });
        GuideCamera.BeginAnimation(ProjectionCamera.LookDirectionProperty,
            new Vector3DAnimation(new Point3D() - position, duration) { EasingFunction = ease });
        GuideCamera.BeginAnimation(ProjectionCamera.UpDirectionProperty,
            new Vector3DAnimation(new Vector3D(up.X, up.Y, up.Z), duration) { EasingFunction = ease });

        guide.HighlightFace(step.Face);
    }

    private void PlayFlash() =>
        Flash.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
}
