using System.Drawing.Drawing2D;

namespace EscortPlane2024;

internal sealed class FormationPositionControl : Control
{
    private string leadName = "";
    private Position? own, lead;
    private double? ownTrack;
    private bool trackUp;
    private readonly Button orientation = new() { Location = new(4, 1), Size = new(75, 20), FlatStyle = FlatStyle.Flat };
    public event EventHandler? OrientationChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool TrackUp
    {
        get => trackUp;
        set
        {
            trackUp = value;
            orientation.Text = value ? "Track ↑" : "N ↑";
            orientation.AccessibleName = value ? "Flight direction up. Click for north up." : "North up. Click for flight direction up.";
            RefreshPositionText();
        }
    }

    private bool UsingTrack => TrackUp && ownTrack is { } course && double.IsFinite(course);

    public FormationPositionControl()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(21, 40, 55);
        ForeColor = Color.WhiteSmoke;
        AccessibleName = "Position relative to selected aircraft";
        orientation.BackColor = BackColor;
        orientation.ForeColor = Color.LightSkyBlue;
        orientation.UseVisualStyleBackColor = false;
        orientation.FlatAppearance.BorderColor = Color.FromArgb(84, 119, 137);
        orientation.Click += (_, _) => { TrackUp = !TrackUp; OrientationChanged?.Invoke(this, EventArgs.Empty); };
        Controls.Add(orientation);
        TrackUp = false;
    }

    internal static (double Ahead, double Right) RelativePosition(Position origin, Position contact, double track)
    {
        var (north, east) = FormationGeometry.Displacement(origin, contact);
        var course = track * Math.PI / 180;
        return (north * Math.Cos(course) + east * Math.Sin(course), east * Math.Cos(course) - north * Math.Sin(course));
    }

    public void UpdatePosition(string name, Position? ownPosition, Position? leadPosition, double? ownGroundTrack)
    {
        if (name == leadName && own == ownPosition && lead == leadPosition && ownTrack == ownGroundTrack) return;
        leadName = name; own = ownPosition; lead = leadPosition; ownTrack = ownGroundTrack;
        RefreshPositionText();
    }

    private void RefreshPositionText()
    {
        AccessibleDescription = leadName.Length == 0 ? "Select an aircraft to see your relative position."
            : own is { IsValid: true } && lead is { IsValid: true } ? PositionText() : "Waiting for live positions.";
        Invalidate();
    }

    private string PositionText()
    {
        var (ahead, right) = RelativePosition(own!, lead!, UsingTrack ? ownTrack!.Value : 0);
        return $"{own!.DistanceNm(lead!):0.00} NM separation · {lead!.AltitudeFeet - own.AltitudeFeet:+0;-0;0} ft relative altitude\n"
            + $"{Math.Abs(ahead):0.00} NM {(UsingTrack ? ahead >= 0 ? "ahead" : "behind" : ahead >= 0 ? "north" : "south")}  ·  "
            + $"{Math.Abs(right):0.00} NM {(UsingTrack ? right >= 0 ? "right" : "left" : right >= 0 ? "east" : "west")}";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var center = new PointF(80, Height / 2f + 5);
        var radius = Math.Max(12, Math.Min(38, Height / 2 - 20));
        using var grid = new Pen(Color.FromArgb(84, 119, 137));
        using var leadBrush = new SolidBrush(Color.LightSkyBlue);
        using var ownBrush = new SolidBrush(Color.FromArgb(255, 207, 114));
        g.DrawEllipse(grid, center.X - radius, center.Y - radius, 2 * radius, 2 * radius);
        g.DrawLine(grid, center.X - radius - 4, center.Y, center.X + radius + 4, center.Y);
        g.DrawLine(grid, center.X, center.Y - radius - 4, center.X, center.Y + radius + 4);

        var bounds = new Rectangle(155, 8, Math.Max(0, Width - 163), Math.Max(0, Height - 14));
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, leadName.Length == 0 ? "Relative position" : leadName, Font, bounds, ForeColor, flags);
        bounds.Y += Font.Height + 4;
        if (own is not { IsValid: true } || lead is not { IsValid: true })
        {
            TextRenderer.DrawText(g, AccessibleDescription ?? "Select an aircraft to see your relative position.", Font, bounds, Color.LightGray, flags);
            return;
        }

        var (ahead, right) = RelativePosition(own, lead, UsingTrack ? ownTrack!.Value : 0);
        var range = Math.Max(.02, Math.Sqrt(ahead * ahead + right * right));
        var marker = new PointF(center.X + (float)(right / range * radius), center.Y - (float)(ahead / range * radius));
        g.DrawLine(grid, center, marker);
        g.FillPolygon(leadBrush, new PointF[] { new(marker.X, marker.Y - 5), new(marker.X + 5, marker.Y),
            new(marker.X, marker.Y + 5), new(marker.X - 5, marker.Y) });
        g.FillEllipse(ownBrush, center.X - 4, center.Y - 4, 8, 8);
        foreach (var line in PositionText().Split('\n'))
        {
            TextRenderer.DrawText(g, line, Font, bounds, ForeColor, flags);
            bounds.Y += Font.Height + 2;
        }
        TextRenderer.DrawText(g, "● You", Font, new Point(bounds.X, bounds.Y + 1), ownBrush.Color);
        TextRenderer.DrawText(g, "◆ Selected aircraft", Font, new Point(bounds.X + 61, bounds.Y + 1), leadBrush.Color);
    }
}
