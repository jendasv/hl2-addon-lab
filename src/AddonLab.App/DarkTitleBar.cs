using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace AddonLab.App;

/// <summary>
/// Dark window caption (title bar) matching the Naive UI dark theme. Follows the Windows app theme
/// (AppsUseLightTheme) like the UI does (useOsTheme) and re-applies when the user switches it.
/// </summary>
internal static class DarkTitleBar
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaColorDefault = unchecked((int)0xFFFFFFFF);

    /// <summary>Naive UI dark header / card colour #18181c as COLORREF (0x00BBGGRR).</summary>
    private const int DarkCaption = 0x001C1818;

    public static void Attach(Window window)
    {
        void Apply() => ApplyTo(window);
        window.SourceInitialized += (_, _) => Apply();
        UserPreferenceChangedEventHandler onChange = (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General)
            {
                window.Dispatcher.Invoke(Apply);
            }
        };
        SystemEvents.UserPreferenceChanged += onChange;
        window.Closed += (_, _) => SystemEvents.UserPreferenceChanged -= onChange;
    }

    public static bool SystemUsesDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private static void ApplyTo(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var dark = SystemUsesDarkTheme();
        var on = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
        // caption/border colour: Windows 11 only, ignored (error code) on Windows 10
        var color = dark ? DarkCaption : DwmwaColorDefault;
        _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref color, sizeof(int));
        _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref color, sizeof(int));
        window.Background = new System.Windows.Media.SolidColorBrush(dark
            ? System.Windows.Media.Color.FromRgb(0x10, 0x10, 0x14)
            : System.Windows.Media.Colors.White);
    }

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
