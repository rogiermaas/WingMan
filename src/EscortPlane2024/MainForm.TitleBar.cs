using System.Runtime.InteropServices;

namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private const int DwmDarkMode = 20, DwmCaptionColor = 35, DwmTextColor = 36;
    private const int DwmDefaultColor = -1;
    private bool systemDark;

    // Drop the Windows caption only once the web controls are usable. Retain
    // the sizing frame and minimize style for dragging edges and the taskbar.
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            if (desktopReady) parameters.Style &= ~0x00C00000; // WS_CAPTION
            return parameters;
        }
    }

    protected override void WndProc(ref Message message)
    {
        const int WmSysCommand = 0x112, ScMaximize = 0xF030, WmNcLButtonDoubleClick = 0xA3, HtCaption = 2;
        if ((message.Msg == WmSysCommand && (message.WParam.ToInt64() & 0xFFF0) == ScMaximize) ||
            (message.Msg == WmNcLButtonDoubleClick && message.WParam == HtCaption))
        {
            message.Result = 0;
            return;
        }
        base.WndProc(ref message);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    // Match the frame and the fallback Windows caption to the selected theme.
    // These are the panel and text colours in design/wingman/style.css.
    internal static (int background, int text) CaptionColors(string theme, bool darkSystem, bool highContrast)
    {
        if (highContrast) return (DwmDefaultColor, DwmDefaultColor);
        bool dark = theme == "dark" || theme != "light" && darkSystem;
        return dark
            ? (ColorTranslator.ToWin32(Color.FromArgb(23, 36, 53)), ColorTranslator.ToWin32(Color.FromArgb(224, 236, 247)))
            : (ColorTranslator.ToWin32(Color.White), ColorTranslator.ToWin32(Color.FromArgb(23, 42, 64)));
    }

    private void ApplyTitleBarTheme()
    {
        if (!IsHandleCreated || IsDisposed || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return;
        var (background, text) = CaptionColors(appearance, systemDark, SystemInformation.HighContrast);
        int dark = background != DwmDefaultColor && background != ColorTranslator.ToWin32(Color.White) ? 1 : 0;
        DwmSetWindowAttribute(Handle, DwmDarkMode, ref dark, sizeof(int));
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        DwmSetWindowAttribute(Handle, DwmCaptionColor, ref background, sizeof(int));
        DwmSetWindowAttribute(Handle, DwmTextColor, ref text, sizeof(int));
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        ApplyTitleBarTheme();
    }
}
