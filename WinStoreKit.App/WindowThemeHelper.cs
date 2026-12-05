using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WinStoreKit.App;

internal static class WindowThemeHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;

    public static void SetTitleBarTheme(Window window, bool isDarkTheme)
    {
        if (new WindowInteropHelper(window).Handle == IntPtr.Zero)
        {
            window.SourceInitialized += (_, _) => ApplyTitleBarTheme(window, isDarkTheme);
            return;
        }

        ApplyTitleBarTheme(window, isDarkTheme);
    }

    private static void ApplyTitleBarTheme(Window window, bool isDarkTheme)
    {
        var windowHandle = new WindowInteropHelper(window).Handle;
        var useDarkMode = isDarkTheme ? 1 : 0;
        var attribute = Environment.OSVersion.Version.Build >= 22000
            ? DwmwaUseImmersiveDarkMode
            : DwmwaUseImmersiveDarkModeLegacy;
        var result = DwmSetWindowAttribute(
            windowHandle,
            attribute,
            ref useDarkMode,
            sizeof(int));

        if (result < 0 && attribute == DwmwaUseImmersiveDarkMode)
        {
            result = DwmSetWindowAttribute(
                windowHandle,
                DwmwaUseImmersiveDarkModeLegacy,
                ref useDarkMode,
                sizeof(int));
        }

        Marshal.ThrowExceptionForHR(result);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr windowHandle,
        int attribute,
        ref int attributeValue,
        int attributeSize);
}
