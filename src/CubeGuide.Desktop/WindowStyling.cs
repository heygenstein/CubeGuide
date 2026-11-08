using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CubeGuide.Desktop;

/// <summary>
/// Windows 11 başlık çubuğunu uygulamanın kâğıt zeminine uydurur (DWM API'si): başlık çubuğu
/// pencerenin geri kalanıyla aynı renkte olur, ayrı bir şerit gibi durmaz.
/// Desteklenmeyen Windows sürümlerinde çağrı sessizce etkisiz kalır; uygulama yine çalışır.
/// </summary>
internal static class WindowStyling
{
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void ApplyPaperTitleBar(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            int caption = 0x00E7F0F6; // COLORREF (0x00BBGGRR) → #F6F0E7, kâğıt zemin
            DwmSetWindowAttribute(handle, DwmCaptionColor, ref caption, sizeof(int));
            int text = 0x00171A1F;    // #1F1A17, mürekkep
            DwmSetWindowAttribute(handle, DwmTextColor, ref text, sizeof(int));
        };
    }
}
