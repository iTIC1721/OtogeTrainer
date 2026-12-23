using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace OtogeTrainer.App;

/// <summary>Windows 가 그리는 제목 줄과 테두리를 앱 배경색에 맞춘다. 지원하지 않는 Windows 에서는 그대로 둔다.</summary>
internal static class WindowTheme
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;       // Windows 11
    private const int CaptionColor = 0x000D0B0B;      // 0x00BBGGRR — Bg0

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void UseDark(Window window) => window.SourceInitialized += (_, _) =>
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var (on, color) = (1, CaptionColor);
        _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
        _ = DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref color, sizeof(int));
    };
}
