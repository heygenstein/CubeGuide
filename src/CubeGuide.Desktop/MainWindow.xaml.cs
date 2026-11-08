using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using CubeGuide.Core;
using CubeGuide.Desktop.Rendering;
using CubeGuide.Desktop.ViewModels;
using CubeGuide.Vision;
using Microsoft.Win32;

namespace CubeGuide.Desktop;

/// <summary>
/// Pencere kodu bilerek kısa tutuldu: 3D sahneyi kurar, ViewModel'e bağlar ve yalnızca
/// "görünüme ait" işleri yapar (kamera geçişleri, dosya seçme penceresi, mesaj kutuları, tarama penceresi).
/// Kamera hareketleri küpün mantıksal durumunu hiçbir zaman etkilemez.
/// </summary>
public partial class MainWindow : Window
{
    private const string FileFilter = "CubeGuide oturumu (*.cubeguide.json)|*.cubeguide.json|JSON dosyası (*.json)|*.json";
    private static readonly Point3D DefaultCameraPosition = new(5.6, 4.8, 7.8);

    private readonly MainViewModel viewModel = new();
    private readonly CubeRenderer3D renderer = new();

    public MainWindow()
    {
        InitializeComponent();
        WindowStyling.ApplyPaperTitleBar(this);
        DataContext = viewModel;

        Viewport.Children.Add(renderer.Visual);
        foreach (var label in CubeRenderer3D.CreateFaceLabels())
            Viewport.Children.Add(label);
        Viewport.Children.Add(CubeRenderer3D.CreateFloorShadow()); // saydam: en son eklenmeli

        viewModel.Animator = renderer;
        viewModel.AskConfirmation = message =>
            MessageBox.Show(this, message, "CubeGuide", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        viewModel.ShowError = message =>
            MessageBox.Show(this, message, "CubeGuide", MessageBoxButton.OK, MessageBoxImage.Warning);

        Loaded += async (_, _) =>
        {
            renderer.PlayIntro();
            await DiagnosticSnapshot.RunIfRequestedAsync(this, viewModel);
        };
    }

    internal MainViewModel ViewModel => viewModel;

    private void ResetView_Click(object sender, RoutedEventArgs e) => AnimateCamera(DefaultCameraPosition);

    /// <summary>
    /// Kamerayı vurgulanan yüzü görecek konuma yumuşakça taşır. U, F, R varsayılan görünümde zaten görünür.
    /// Yukarı yönü her zaman U kalır; yüz etiketleri ("F · Ön") yönü kaybetmemeyi sağlar.
    /// </summary>
    private void FocusHintFace_Click(object sender, RoutedEventArgs e)
    {
        Point3D position = viewModel.HintFace switch
        {
            Face.L => new Point3D(-7.8, 4.8, 5.6),
            Face.B => new Point3D(-5.6, 4.8, -7.8),
            Face.D => new Point3D(5.6, -6.4, 6.8),
            _ => DefaultCameraPosition,
        };
        AnimateCamera(position);
    }

    /// <summary>
    /// Kamerayı 0,7 sn'de yeni konuma kaydırır. Animasyon bitince değer kalıcı olarak yazılır ve animasyon
    /// kaldırılır; aksi halde animasyon özelliği "kilitler" ve fareyle döndürme çalışmazdı.
    /// </summary>
    private void AnimateCamera(Point3D position)
    {
        if (Viewport.Camera is not PerspectiveCamera camera) return;
        var look = new Point3D(0, 0, 0) - position;
        var duration = TimeSpan.FromMilliseconds(700);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        var move = new Point3DAnimation(camera.Position, position, duration) { EasingFunction = ease };
        var turn = new Vector3DAnimation(camera.LookDirection, look, duration) { EasingFunction = ease };
        move.Completed += (_, _) =>
        {
            camera.BeginAnimation(ProjectionCamera.PositionProperty, null);
            camera.BeginAnimation(ProjectionCamera.LookDirectionProperty, null);
            camera.Position = position;
            camera.LookDirection = look;
            camera.UpDirection = new Vector3D(0, 1, 0);
        };
        camera.BeginAnimation(ProjectionCamera.PositionProperty, move);
        camera.BeginAnimation(ProjectionCamera.LookDirectionProperty, turn);
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => OpenScanWindow(new WebcamSource(0));

    /// <summary>Tarama penceresini açar; tamamlanırsa sonuç düzenleyiciye kontrol için aktarılır.</summary>
    internal ScanWindow OpenScanWindow(ICameraSource source, bool modal = true)
    {
        var window = new ScanWindow(source) { Owner = this };
        window.Closed += (_, _) =>
        {
            if (window.Result is { } result) viewModel.ImportScan(result);
        };
        if (modal) window.ShowDialog();
        else window.Show();
        return window;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = FileFilter, FileName = "kup.cubeguide.json" };
        if (dialog.ShowDialog(this) == true) viewModel.SaveTo(dialog.FileName);
    }

    private void Load_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = FileFilter };
        if (dialog.ShowDialog(this) == true) viewModel.LoadFrom(dialog.FileName);
    }
}
