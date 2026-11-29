using System.Configuration;
using System.Data;
using System.Windows;

namespace CubeGuide.Desktop;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Kamera ayarı, OpenCV'nin video modülü ilk kez kullanılmadan önce yapılmalı (açılışı hızlandırır).
        CubeGuide.Vision.WebcamSource.ConfigureBackends();
        // Analiz zaten ayrı bir iş parçacığında. OpenCV'nin kendi iç paralelliği gerçek karelerde ölçüldü:
        // 8 iş parçacığı ort. 49 / en kötü 700 ms, tek iş parçacığı ort. 36 / en kötü 317 ms. Tek iş parçacığı hem
        // daha hızlı hem de kamera okuma ve çizim iş parçacıklarıyla işlemci için yarışmıyor.
        OpenCvSharp.Cv2.SetNumThreads(1);
        base.OnStartup(e);
    }
}

