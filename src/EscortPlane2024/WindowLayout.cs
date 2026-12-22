using System.Text.Json;

namespace EscortPlane2024;

// Coordinates are relative to the monitor's working area. Negative monitor
// origins are normal. Restoring a view never restores a pilot or flight mode.
internal sealed record WindowLayout(string Monitor, int X, int Y, int Dpi, int NormalWidth,
    bool Compact, bool Expanded, bool ListHidden, bool Narrow = false, int NarrowWidth = 564,
    int CompactWidth = 518, int FullGrowth = 0, int NarrowGrowth = 0, int Tab = 0)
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

// Work in client pixels. The caller accounts for the non-client resize frame.
// Windows may use a different display scale on each monitor.
internal readonly record struct WindowFit(double Zoom, Size Minimum, Size Client, Size Maximum)
{
    internal static WindowFit Measure(Size available, int dpi, int minWidth, int width, int height, int extra)
    {
        int maxW = Math.Max(1, available.Width), maxH = Math.Max(1, available.Height);
        double scale = Math.Max(1, dpi) / 96d;
        // Only reduce WebView zoom if even the smallest layout at the user's
        // display scale would not fit. Reserve two pixels for CSS/DPI rounding.
        double factor = Math.Min(scale, Math.Min((double)maxW / (minWidth + 2), (double)maxH / (height + 2)));
        int Px(int units) => Math.Max(1, (int)Math.Ceiling(units * factor));
        var min = new Size(Px(minWidth), Px(height));
        var client = new Size(Math.Clamp(Px(width), min.Width, maxW),
            Math.Clamp(Px(height + extra), min.Height, maxH));
        return new(factor / scale, min, client, new Size(maxW, maxH));
    }
}

internal sealed partial class MainForm
{
    private WindowLayout? savedWindow;
    private bool desktopExpanded, listHidden, receivedLayout;
    private enum WindowMode { Full, Narrow, Compact }
    private WindowMode currentView;
    // Width and the additional space requested by dragging are independent of
    // temporary UI such as an update, read-only advice or an open help dialog.
    private readonly int[] viewWidths = [896, 564, 518];
    private readonly int[] viewGrowth = [0, 0, 0];
    private int contentHeight, popupHeight, settingsTab;
    private Size beforeDrag;
    private bool draggingWindow;
    private double effectiveScale = 1;

    private void StartWindowLayout()
    {
        if (savedWindow is { } saved)
        {
            currentView = saved.Compact ? WindowMode.Compact : saved.Narrow ? WindowMode.Narrow : WindowMode.Full;
            viewWidths[0] = Math.Clamp(saved.NormalWidth, 800, 1440);
            viewWidths[1] = Math.Clamp(saved.NarrowWidth, 548, 720);
            viewWidths[2] = Math.Clamp(saved.CompactWidth, 514, 760);
            viewGrowth[0] = Math.Clamp(saved.FullGrowth, 0, 320);
            viewGrowth[1] = Math.Clamp(saved.NarrowGrowth, 0, 240);
        }
        contentHeight = currentView == WindowMode.Compact ? 158 : 515;
        FitDesktop();
    }

    private void ReceiveWindowLayout(JsonElement value)
    {
        currentView = value.GetProperty("compact").GetBoolean() ? WindowMode.Compact :
            value.GetProperty("narrow").GetBoolean() ? WindowMode.Narrow : WindowMode.Full;
        desktopExpanded = value.GetProperty("expanded").GetBoolean();
        listHidden = value.GetProperty("listHidden").GetBoolean();
        settingsTab = Math.Clamp(value.GetProperty("tab").GetInt32(), 0, 3);
        contentHeight = Math.Clamp(value.GetProperty("height").GetInt32(), 120, 1600);
        popupHeight = Math.Clamp(value.GetProperty("dialogHeight").GetInt32(), 0, 1600);
        FitDesktop();
        receivedLayout = true;
    }

    private void FitDesktop()
    {
        if (!desktopReady || desktop == null || WindowState != FormWindowState.Normal || draggingWindow || closing) return;
        var work = Screen.FromControl(this).WorkingArea;
        var frame = Size - ClientSize;
        var available = work.Size - frame;
        var (minW, maxW, maxGrowth) = currentView switch
        {
            WindowMode.Full => (800, 1440, 320),
            WindowMode.Narrow => (548, 720, 240),
            _ => (514, 760, 0)
        };
        int index = (int)currentView;
        int minimum = Math.Max(contentHeight, popupHeight);
        int extra = Math.Max(0, contentHeight + viewGrowth[index] - minimum);
        var fit = WindowFit.Measure(available, DeviceDpi, minW, viewWidths[index], minimum, extra);
        effectiveScale = DeviceDpi / 96d * fit.Zoom;
        var maximum = new Size(Math.Min(fit.Maximum.Width, (int)Math.Ceiling(maxW * effectiveScale)),
            Math.Min(fit.Maximum.Height, (int)Math.Ceiling(Math.Max(minimum, contentHeight + maxGrowth) * effectiveScale)));
        if (Math.Abs(desktop.ZoomFactor - fit.Zoom) > 0.0001) desktop.ZoomFactor = fit.Zoom;
        if (MaximumSize != maximum + frame || MinimumSize != fit.Minimum + frame)
        {
            // The previous view's maximum can be smaller than the new minimum.
            MaximumSize = Size.Empty;
            MinimumSize = fit.Minimum + frame;
            MaximumSize = maximum + frame;
        }
        if (ClientSize != fit.Client) ClientSize = fit.Client;
        var location = !receivedLayout && savedWindow != null ? savedWindow.Position(work, Size, DeviceDpi)
            : WindowLayout.Fit(work, Size, Location);
        if (Location != location) Location = location;
    }

    protected override void OnResizeBegin(EventArgs e)
    {
        base.OnResizeBegin(e);
        draggingWindow = true;
        beforeDrag = ClientSize;
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        draggingWindow = false;
        if (!desktopReady || WindowState != FormWindowState.Normal) return;
        int index = (int)currentView;
        if (ClientSize.Width != beforeDrag.Width)
            viewWidths[index] = (int)Math.Round(ClientSize.Width / effectiveScale);
        if (ClientSize.Height != beforeDrag.Height && popupHeight == 0 && currentView != WindowMode.Compact)
            viewGrowth[index] = Math.Clamp((int)Math.Round(ClientSize.Height / effectiveScale) - contentHeight, 0,
                currentView == WindowMode.Full ? 320 : 240);
        FitDesktop();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (desktopReady)
        {
            beforeDrag = ClientSize;
            BeginInvoke(FitDesktop);
        }
    }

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
        var layout = new WindowLayout(monitor.DeviceName, position.X - work.X, position.Y - work.Y,
            DeviceDpi, viewWidths[0], currentView == WindowMode.Compact, desktopExpanded, listHidden,
            currentView == WindowMode.Narrow, viewWidths[1], viewWidths[2], viewGrowth[0], viewGrowth[1], settingsTab);
        try { UserPreferences.Put("WindowLayout", JsonSerializer.Serialize(layout)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { log.Write("window_layout_not_saved", new { error = ex.GetType().Name }); }
    }
}
