namespace EscortPlane2024;

// Distances are accumulated along accepted observations, never across a dropout.
// Points are not serialized or sent to the relay.
internal sealed class RouteTrail
{
    private readonly record struct Fix(double Mile, Position Position);
    private readonly List<Fix> points = [];
    private DateTimeOffset last;
    public void Clear() { points.Clear(); last = default; }
    public double Length => points.Count < 2 ? 0 : points[^1].Mile - points[0].Mile;
    public void Add(CoherentAircraft sample,bool verifiedRejoin=false)
    {
        if (sample.SourceTime <= last) return;
        var p = new Position(sample.Latitude, sample.Longitude, sample.RawAltitude / .3048);
        var elapsed = (sample.SourceTime - last).TotalSeconds;
        if (elapsed > (verifiedRejoin?5:2) || points.Count > 0 && points[^1].Position.DistanceNm(p) * 3600 > 1500 * elapsed)
            Clear();
        last = sample.SourceTime;
        if (points.Count == 0) { points.Add(new(0, p)); return; }
        var delta = points[^1].Position.DistanceNm(p);
        if (delta < .00001) return;
        var next = new Fix(points[^1].Mile + delta, p);
        if (points.Count > 1 && points[^1].Mile - points[^2].Mile < .01) points[^1] = next;
        else points.Add(next);
        if (points.Count > 12000 || Length > 110)
        {
            var trim = 1;
            while (trim < points.Count - 2 && points[trim].Mile < next.Mile - 101) trim++;
            points.RemoveRange(0, trim);
        }
    }

    public (Position Position, double Track)? Behind(double miles)
    {
        if (points.Count < 2 || miles < 0 || miles > Length || !double.IsFinite(miles)) return null;
        var aim = points[^1].Mile - miles;
        int a = 0, b = points.Count - 1;
        while (b - a > 1)
        {
            var mid = (a + b) / 2;
            if (points[mid].Mile > aim) b = mid; else a = mid;
        }
        var start = points[a]; var end = points[b];
        var fraction = (aim - start.Mile) / (end.Mile - start.Mile);
        var (n, e) = FormationGeometry.Displacement(start.Position, end.Position);
        var pos = FormationGeometry.Offset(start.Position, n * fraction, e * fraction,
            (end.Position.AltitudeFeet - start.Position.AltitudeFeet) * fraction);
        return (pos, FormationGeometry.Normalize(Math.Atan2(e, n) * 180 / Math.PI));
    }
}

internal sealed class AdaptiveWindow
{
    private int band = -1;
    private static readonly double[] Edges = [.5, 2, 10];
    private static readonly int[] Limits = [3, 5, 8, 12];
    public void Reset() => band = -1;
    public int Samples(double range)
    {
        if (band < 0) band = Edges.Count(edge => range > edge);
        while (band < 3 && range > Edges[band] * 1.1) band++;
        while (band > 0 && range < Edges[band - 1] * .9) band--;
        return Limits[band];
    }
}
