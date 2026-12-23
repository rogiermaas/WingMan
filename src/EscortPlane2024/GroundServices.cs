using System.Text.RegularExpressions;

namespace EscortPlane2024;

[Flags]
internal enum GroundFlags
{
    None=0, Power=1, Jetway=2, JetwayMoving=4, Stairs=8, Boarding=16, Deboarding=32, Fuel=64, Pushback=128,
    Loading=256, Unloading=512, Catering=1024, DeIce=2048, Cleaning=4096, Water=8192, Lavatory=16384,
    Parked=32768, Gate=65536, GpuService=131072
}

// Wire units: temporary object number, installed model title, east/north dm, true degrees.
// Local simulator IDs are never taken from these records for a simulator command.
internal sealed record GroundItem(uint I, string M, int X, int Y, int H)
{
    internal string? Kind => Classify(M);
    internal bool Valid => I != 0 && H is >= 0 and < 360 && X is >= -1500 and <= 1500 &&
        Y is >= -1500 and <= 1500 && X*X+Y*Y <= 1500*1500 && Kind != null;

    internal static string? Classify(string title)
    {
        if (title == null || title.Length > 96 ||
            !Regex.IsMatch(title, @"\AFSDT_[A-Za-z0-9_+(). -]+\z", RegexOptions.CultureInvariant)) return null;
        var name = title.ToUpperInvariant();
        if (name.Contains("TOWBAR")) return "Towbar";
        if (name.Contains("WINGWALKER") || name.Contains("MARSHALLER") || name.Contains("_MAN") && !name.Contains("TRUCK")
            || name.Contains("WOMAN") || name.Contains("OPERATOR") || name.Contains("DRIVER")) return null;
        if (name.Contains("WAGON") || name.Contains("BAGGAGECART") || name.Contains("DOLLY")) return "Baggage carts";
        if (name.Contains("STAIR")) return "Stairs";
        if (name.Contains("BUS") || name.Contains("COACH")) return "Buses";
        if (name.Contains("GPU") || name.Contains("GROUNDPOWER")) return "Power units";
        if (name.Contains("TUG") || name.Contains("TRACTOR") || name.Contains("PUSHBACK")) return "Tugs";
        if (name.Contains("LOADER") || name.Contains("BELT")) return "Loaders";
        if (name.Contains("FUEL")) return "Fuel trucks";
        if (name.Contains("CATER")) return "Catering trucks";
        if (name.Contains("LAVATORY") || name.Contains("WATER") || name.Contains("DEIC") || name.Contains("VAN")
            || name.Contains("FOLLOWME") || name.Contains("TRUCK")) return "Service vehicles";
        return null;
    }
}

internal sealed record GroundJet(int X,int Y,int Door,int Stage,int Parking)
{
    internal bool Valid => X is >= -1500 and <= 1500 && Y is >= -1500 and <= 1500 && Door is >= -1 and <= 255
        && Stage is >= 1 and <= 7 && Parking is >= 0 and <= 65535;
}

internal sealed record GroundFrame(long Sequence, GroundItem[] Items, GroundFlags Services, GroundJet[] Jets, string Stand="")
{
    internal bool Valid => Sequence > 0 && (int)Services is >= 0 and <= 262143 && Items is { Length: <= 44 }
        && Items.All(o => o is { Valid:true }) && Items.Select(o=>o.I).Distinct().Count()==Items.Length
        && Jets is {Length: <=4} && Jets.All(j=>j is {Valid:true}) && GroundServices.SafeStand(Stand);
}

internal sealed record GroundReading(uint Id, string Title, Position Point, double Heading, double AboveGround);
internal sealed record GroundScene(string Pilot, Position Origin, DateTimeOffset At, GroundFrame Frame);
internal sealed record GroundTarget(string Pilot, uint Number, string Model, Position Point, double Heading, bool Held=false);

internal static class GroundServices
{
    internal const double RangeNm = 1.5;
    internal static bool SafeStand(string? value) => value is {Length:<=32} &&
        value.All(c=>char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '.' or '(' or ')');
    internal static bool Eligible(RelayTelemetry? t, DateTimeOffset at, DateTimeOffset now) =>
        t is { OnGround:true, Paused:false, SimRate:1, GroundSpeedKnots: >= 0 and <= 45 } &&
        (now-at).TotalMilliseconds is >= -250 and <= 1500;

    // Do not infer ownership of other clients' ramp equipment. Only capture local
    // FSDT objects in the service area and exclude our own replicated scenery.
    internal static GroundItem[] Capture(Position own, IEnumerable<GroundReading> readings, Func<uint,bool> replica)
    {
        var items = new List<GroundItem>();
        foreach (var o in readings)
        {
            if (o.Id==0 || replica(o.Id) || !o.Point.IsValid || !double.IsFinite(o.Heading)
                || !double.IsFinite(o.AboveGround) || o.AboveGround is < -3 or > 25
                || GroundItem.Classify(o.Title)==null) continue;
            var (north,east) = FormationGeometry.Displacement(own,o.Point);
            if (Math.Sqrt(north*north+east*east)*1852>149) continue;
            items.Add(new(o.Id,o.Title,(int)Math.Round(east*18520),(int)Math.Round(north*18520),
                (int)Math.Round(FormationGeometry.Normalize(o.Heading))%360));
        }
        return items.OrderBy(i=>i.X*i.X+i.Y*i.Y).Take(44).OrderBy(i=>i.I).ToArray();
    }

    internal static IEnumerable<GroundTarget> Targets(GroundScene scene, bool held=false)
    {
        foreach (var o in scene.Frame.Items)
            yield return new(scene.Pilot,o.I,o.M,FormationGeometry.Offset(scene.Origin,o.Y/18520d,o.X/18520d),o.H,held);
    }

    internal static GroundFlags JetwayState(uint ownId, uint attached, int status) =>
        ownId == 0 || ownId != attached ? GroundFlags.None : status switch
        {
            7=>GroundFlags.Jetway, >=1 and <=6=>GroundFlags.JetwayMoving, _=>GroundFlags.None
        };
}
