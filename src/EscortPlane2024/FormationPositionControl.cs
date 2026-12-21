using System.Drawing.Drawing2D;

namespace EscortPlane2024;

internal sealed class FormationPositionControl : Control
{
    private string leadName = "";
    private Position? own, lead;
    private double? track;

    public FormationPositionControl()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(21, 40, 55);
        ForeColor = Color.WhiteSmoke;
        AccessibleName = "Position relative to selected aircraft";
    }

    internal static (double Ahead, double Right) RelativeToLead(Position lead, Position own, double track)
    {
        var (north, east) = FormationGeometry.Displacement(lead, own);
        var course = track * Math.PI / 180;
        return (north * Math.Cos(course) + east * Math.Sin(course), east * Math.Cos(course) - north * Math.Sin(course));
    }

    public void UpdatePosition(string name, Position? ownPosition, Position? leadPosition, double? leadTrack)
    {
        if (name == leadName && own == ownPosition && lead == leadPosition && track == leadTrack) return;
        leadName = name; own = ownPosition; lead = leadPosition; track = leadTrack;
        AccessibleDescription = leadName.Length == 0 ? "Select an aircraft to see your relative position."
            : own is { IsValid: true } && lead is { IsValid: true } ? PositionText() : "Waiting for live positions.";
        Invalidate();
    }

    private string PositionText()
    {
        var (ahead, right) = RelativeToLead(lead!, own!, track ?? 0);
        return $"{own!.DistanceNm(lead!):0.00} NM separation · {own.AltitudeFeet - lead!.AltitudeFeet:+0;-0;0} ft relative altitude\n"
            + $"{Math.Abs(ahead):0.00} NM {(track == null ? ahead >= 0 ? "north" : "south" : ahead >= 0 ? "ahead" : "behind")}  ·  "
            + $"{Math.Abs(right):0.00} NM {(track == null ? right >= 0 ? "east" : "west" : right >= 0 ? "right" : "left")}";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var center = new PointF(80, Height / 2f);
        var radius = Math.Max(12, Math.Min(38, Height / 2 - 14));
        using var grid = new Pen(Color.FromArgb(84, 119, 137));
        using var leadBrush = new SolidBrush(Color.LightSkyBlue);
        using var ownBrush = new SolidBrush(Color.FromArgb(255, 207, 114));
        g.DrawEllipse(grid, center.X - radius, center.Y - radius, 2 * radius, 2 * radius);
        g.DrawLine(grid, center.X - radius - 4, center.Y, center.X + radius + 4, center.Y);
        g.DrawLine(grid, center.X, center.Y - radius - 4, center.X, center.Y + radius + 4);
        TextRenderer.DrawText(g, track == null ? "N ↑" : "Lead track ↑", Font, new Point(5, 1), Color.LightSkyBlue);

        var bounds = new Rectangle(155, 8, Math.Max(0, Width - 163), Math.Max(0, Height - 14));
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, leadName.Length == 0 ? "Relative position" : leadName, Font, bounds, ForeColor, flags);
        bounds.Y += Font.Height + 4;
        if (own is not { IsValid: true } || lead is not { IsValid: true })
        {
            TextRenderer.DrawText(g, AccessibleDescription ?? "Select an aircraft to see your relative position.", Font, bounds, Color.LightGray, flags);
            return;
        }

        var (ahead, right) = RelativeToLead(lead, own, track ?? 0);
        var range = Math.Max(.15, Math.Sqrt(ahead * ahead + right * right) * 1.15);
        var marker = new PointF(center.X + (float)(right / range * radius), center.Y - (float)(ahead / range * radius));
        g.DrawLine(grid, center, marker);
        g.FillPolygon(leadBrush, new PointF[] { new(center.X, center.Y - 6), new(center.X + 6, center.Y),
            new(center.X, center.Y + 6), new(center.X - 6, center.Y) });
        g.DrawEllipse(grid, marker.X - 5, marker.Y - 5, 10, 10);
        g.FillEllipse(ownBrush, marker.X - 3, marker.Y - 3, 6, 6);
        foreach (var line in PositionText().Split('\n'))
        {
            TextRenderer.DrawText(g, line, Font, bounds, ForeColor, flags);
            bounds.Y += Font.Height + 2;
        }
        TextRenderer.DrawText(g, "● You", Font, new Point(bounds.X, bounds.Y + 1), ownBrush.Color);
        TextRenderer.DrawText(g, "◆ Selected aircraft", Font, new Point(bounds.X + 61, bounds.Y + 1), leadBrush.Color);
    }
}
