using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CubeGuide.Core;
using CubeGuide.Desktop.ViewModels;
using CubeGuide.Vision;

namespace CubeGuide.Desktop;

/// <summary>
/// Geliştirme aracı: uygulamayı komut satırından sürüp penceresinin görüntüsünü PNG olarak kaydeder.
/// Yalnızca uygulamanın kendi penceresi çizilir (ekranın geri kalanı yakalanmaz).
///
///   CubeGuide.Desktop.exe --snapshot cikti.png [--scramble] [--clear] [--moves "R U R'"]
///                         [--solve] [--steps "show,replay,confirm,back,restart"] [--load dosya.json]
///                         [--scan-demo [--scan-faces 3]]
///
/// --scan-demo: Gerçek kamera yerine YAPAY kamera (SyntheticCameraSource) ile tarama penceresini açar,
/// yüzleri sabitlenince otomatik çeker. --scan-faces N verilirse N yüzden sonra tarama penceresinin
/// görüntüsü alınır; verilmezse altı yüz çekilir, sonuç ana pencereye aktarılır ve doğruluk
/// "cikti.png.scan.txt" dosyasına yazılır.
/// </summary>
internal static class DiagnosticSnapshot
{
    public static async Task RunIfRequestedAsync(MainWindow window, MainViewModel viewModel)
    {
        string[] args = Environment.GetCommandLineArgs();
        string? path = ValueOf(args, "--snapshot");
        if (path is null) return;

        viewModel.AskConfirmation = _ => true; // otomatik çalıştırmada soru sorulmaz
        var errors = new List<string>();
        viewModel.ShowError = errors.Add;

        await Task.Delay(1700); // açılış animasyonu bitsin

        if (ValueOf(args, "--load") is { } file) viewModel.LoadFrom(file);
        if (args.Contains("--scramble")) viewModel.StartWithScrambleCommand.Execute(null);
        if (args.Contains("--clear")) viewModel.StartManualEntryCommand.Execute(null);

        if (ValueOf(args, "--moves") is { } moves)
        {
            viewModel.AnimationDurationMs = 150;
            viewModel.MoveInput = moves;
            viewModel.ApplyMoveInputCommand.Execute(null);
            while (viewModel.IsAnimating) await Task.Delay(50);
        }

        if (args.Contains("--scan-demo") && !await RunScanDemoAsync(window, viewModel, args, path))
            return; // tarama penceresinin görüntüsü alındı, uygulama kapandı

        if (args.Contains("--photo-demo"))
        {
            await RunPhotoDemoAsync(window, path);
            return;
        }

        if (args.Contains("--solve"))
            await viewModel.CreateSolutionCommand.ExecuteAsync(null);

        if (ValueOf(args, "--steps") is { } steps)
        {
            viewModel.AnimationDurationMs = 150;
            foreach (string step in steps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var command = step switch
                {
                    "show" => (ICommand)viewModel.ShowMoveCommand,
                    "replay" => viewModel.ReplayMoveCommand,
                    "confirm" => viewModel.ConfirmMoveCommand,
                    "back" => viewModel.StepBackCommand,
                    "restart" => viewModel.RestartCommand,
                    "confirm-scan" => viewModel.ConfirmScanReviewCommand,
                    "solve" => viewModel.CreateSolutionCommand,
                    _ => throw new ArgumentException($"Bilinmeyen adım: {step}"),
                };
                if (!command.CanExecute(null)) errors.Add($"'{step}' şu an yapılamaz (komut pasif).");
                else command.Execute(null);
                await Task.Delay(30);
                while (viewModel.IsAnimating || viewModel.IsSolving) await Task.Delay(50);
            }
        }

        await Task.Delay(500); // son karenin çizilmesini bekle
        SaveWindowImage(window, path);
        if (errors.Count > 0) File.WriteAllLines(path + ".errors.txt", errors);
        window.Close();
    }

    /// <returns>false: tarama penceresinin görüntüsü alındı ve uygulama kapandı.</returns>
    private static async Task<bool> RunScanDemoAsync(MainWindow window, MainViewModel viewModel, string[] args, string path)
    {
        var truth = CubeState.CreateSolved();
        truth.ApplyMoves(Scrambler.Generate(25, new Random(42)));

        ScanWindow? scan = null;
        var source = new SyntheticCameraSource(truth, () => scan?.ViewModel.CurrentFace ?? Face.F);
        scan = window.OpenScanWindow(source, modal: false);

        int faces = int.TryParse(ValueOf(args, "--scan-faces"), out int n) ? n : 6;
        for (int i = 0; i < faces; i++)
        {
            var deadline = DateTime.Now.AddSeconds(5);
            while (!scan.ViewModel.IsStable && DateTime.Now < deadline) await Task.Delay(40);
            scan.ViewModel.CaptureCommand.Execute(null);
            await Task.Delay(450);
        }

        if (faces < 6)
        {
            await Task.Delay(900);
            SaveWindowImage(scan, path);
            scan.Close();
            window.Close();
            return false;
        }

        scan.ViewModel.FinishCommand.Execute(null); // pencere kapanır, sonuç ana ekrana aktarılır
        await Task.Delay(300);
        File.WriteAllText(path + ".scan.txt",
            $"Taranan küp gerçek küple aynı: {viewModel.EditorCubeSnapshot.Equals(truth)}\n" +
            $"Belirsiz kare sayısı: {viewModel.UncertainCount}\n" +
            $"Kontrol bekleniyor: {viewModel.IsScanReviewPending}\n" +
            $"Çözüm oluşturulabilir (onaydan önce): {viewModel.CreateSolutionCommand.CanExecute(null)}\n");
        return true;
    }

    /// <summary>
    /// Fotoğraf yedeği: otomatik algılamanın başaramayacağı kadar bulanık bir fotoğraf Türkçe karakterli bir
    /// klasöre kaydedilir, yüklenir, dört köşeye "tıklanır" ve sonuç kaydedilir.
    /// </summary>
    private static async Task RunPhotoDemoAsync(MainWindow window, string path)
    {
        var truth = CubeState.CreateSolved();
        truth.ApplyMoves(Scrambler.Generate(25, new Random(42)));
        var scene = new SyntheticScene { AngleDegrees = 14, Perspective = 0.07, SizeFraction = 0.55, BlurSigma = 7, LightGradient = 0.25 };
        using var photo = SyntheticCubeRenderer.Render(truth, Face.F, scene, out OpenCvSharp.Point2f[] corners);
        string folder = Path.Combine(Path.GetTempPath(), "CubeGuide_Fotoğraflar_Çekim");
        Directory.CreateDirectory(folder);
        string photoPath = Path.Combine(folder, "ön_yüz.png");
        File.WriteAllBytes(photoPath, photo.ImEncode(".png"));

        var scan = window.OpenScanWindow(new SyntheticCameraSource(truth, () => Face.F), modal: false);
        await Task.Delay(600);
        scan.ViewModel.LoadPhoto(photoPath);
        var log = new List<string>
        {
            $"Otomatik bulundu: {scan.ViewModel.IsDetected && !scan.ViewModel.IsSelectingCorners}",
            $"Otomatik okuma ile çekime hazır: {scan.ViewModel.IsStable}",
        };
        // Elle köşe seçme yolunu da sına: "Köşeleri yeniden seç" + dört tıklama.
        scan.ViewModel.StartCornerSelectionCommand.Execute(null);
        log.Add($"Köşe seçimi başladı: {scan.ViewModel.IsSelectingCorners}");
        foreach (var corner in corners)
        {
            scan.ViewModel.OnPhotoClicked(corner.X, corner.Y);
            await Task.Delay(120);
        }
        log.Add($"Çekime hazır: {scan.ViewModel.IsStable}");
        log.Add($"Mesaj: {scan.ViewModel.QualityMessage}");
        await Task.Delay(500);
        SaveWindowImage(scan, path);
        File.WriteAllLines(path + ".photo.txt", log);
        scan.Close();
        window.Close();
    }

    private static string? ValueOf(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static void SaveWindowImage(Window window, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var element = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap(
            (int)(element.ActualWidth * dpi.DpiScaleX), (int)(element.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bounds = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
            dc.DrawRectangle(window.Background, null, bounds);
            dc.DrawRectangle(new VisualBrush(element), null, bounds);
        }
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
