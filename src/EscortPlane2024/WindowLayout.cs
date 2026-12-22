using System.Text.Json;

namespace EscortPlane2024;

// Coordinates are relative to the monitor's working area. Negative monitor
// origins are normal. Restoring a view never restores a pilot or flight mode.
internal sealed record WindowLayout(string Monitor, int X, int Y, int Dpi, int NormalWidth,
    bool Compact, bool Expanded, bool ListHidden)
{
    internal static Point Fit(Rectangle area, Size window, Point position) => new(
        Math.Clamp(position.X, area.Left, Math.Max(area.Left, area.Right - window.Width)),
        Math.Clamp(position.Y, area.Top, Math.Max(area.Top, area.Bottom - window.Height)));

    internal Point Position(Rectangle area, Size window, int dpi)
    {
        double ratio = Dpi is >= 48 and <= 768 ? (double)dpi / Dpi : 1;
        return Fit(area, window, new Point(
            area.X + (int)Math.Round(Math.Clamp(X, 0, 1000000) * ratio),
            area.Y + (int)Math.Round(Math.Clamp(Y, 0, 1000000) * ratio)));
    }
}

internal sealed partial class MainForm
{
    private WindowLayout? savedWindow;
    private bool desktopExpanded, listHidden, receivedLayout;
    private void RestoreWindow()
    {
        try
        {
            savedWindow = SavedValue<WindowLayout>("WindowLayout");
            if (savedWindow == null || string.IsNullOrEmpty(savedWindow.Monitor)) { savedWindow = null; return; }
            var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == savedWindow.Monitor)
                ?? Screen.PrimaryScreen ?? Screen.FromControl(this);
            if (Program.DemoMode && Environment.GetEnvironmentVariable("WINGMAN_TEST_MONITOR") is { } number)
                screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName.EndsWith(@"\DISPLAY" + number)) ?? screen;
            StartPosition = FormStartPosition.Manual;
            Location = savedWindow.Position(screen.WorkingArea, Size, savedWindow.Dpi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { savedWindow = null; }
    }

    private void SaveWindow()
    {
        if (!desktopReady || !receivedLayout) return;
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        if (bounds.Width < 1 || bounds.Height < 1) return;
        var monitor = Screen.FromRectangle(bounds);
        var work = monitor.WorkingArea;
        var position = WindowLayout.Fit(work, bounds.Size, bounds.Location);
        var width = desktopCompact && normalSize.Width > 0 ? normalSize.Width :
            WindowState == FormWindowState.Normal ? ClientSize.Width : bounds.Width - (Width - ClientSize.Width);
        var layout = new WindowLayout(monitor.DeviceName, position.X - work.X, position.Y - work.Y,
            DeviceDpi, (int)Math.Round(width * 96d / DeviceDpi), desktopCompact, desktopExpanded, listHidden);
        try { UserPreferences.Put("WindowLayout", JsonSerializer.Serialize(layout)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { log.Write("window_layout_not_saved", new { error = ex.GetType().Name }); }
    }
}
