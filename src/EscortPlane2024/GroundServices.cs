using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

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

    // Older receivers reject an entire scene if even one model is unknown.
    internal static bool SupportsJet16(string? version) =>
        Version.TryParse(version,out var v) && v.Build>=0 && v>=new Version(1,1,19);
    internal static bool Jet16(string name) => name.StartsWith("FSDT_TLD_JET_16_",StringComparison.Ordinal)
        || name=="FSDT_TLD_JET_16";

    internal static bool SafeTitle(string? title) => title is {Length:<=96} &&
        Regex.IsMatch(title, @"\AFSDT_[A-Za-z0-9_+(). -]+\z", RegexOptions.CultureInvariant);

    internal static string? Classify(string title)
    {
        if (!SafeTitle(title) || GroundActor.Kind(title)!=null) return null;
        var name = title.ToUpperInvariant();
        if (name.Contains("TOWBAR")) return "Towbar";
        if (name.Contains("WINGWALKER") || name.Contains("MARSHALLER") || name.Contains("_MAN")
            || name.Contains("WOMAN") || name.Contains("OPERATOR") || name.Contains("DRIVER") ||
            name.Contains("FUELMAN") || name.Contains("ATTENDANT") || name.Contains("PASSENGERS_SEATS")) return null;
        if (name.Contains("WAGON") || name.Contains("BAGGAGECART") || name.Contains("DOLLY")) return "Baggage carts";
        if (name.Contains("STAIR")) return "Stairs";
        if (name.StartsWith("FSDT_PASSENGER_") || name.StartsWith("FSDT_PASSENGERS_")) return null;
        if (name.Contains("BUS") || name.Contains("COACH")) return "Buses";
        if (name.Contains("GPU") || name.Contains("GROUNDPOWER")) return "Power units";
        if (name.Contains("TUG") || name.Contains("TRACTOR") || name.Contains("PUSHBACK") ||
            Jet16(name) ||
            name.StartsWith("FSDT_TPX_") || name.StartsWith("FSDT_TMX_") || name.StartsWith("FSDT_TREPEL_")) return "Tugs";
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
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Airport {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public GroundActor[]? Actors {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Doors {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public long Basis {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Moves {get;init;}
    internal bool Valid => Basis==0 && Moves==null && Sequence > 0 && (int)Services is >= 0 and <= 262143 && Items is { Length: <= 44 }
        && ApronDoors.Valid(Doors) && Items.All(o => o is { Valid:true }) && Items.Select(o=>o.I).Distinct().Count()==Items.Length
        && (Actors==null || Actors.Length<=GroundActor.Limit && Actors.All(a=>a is {Valid:true}) &&
            Actors.Select(a=>a.I).Concat(Items.Select(o=>o.I)).Distinct().Count()==Actors.Length+Items.Length)
        && Jets is {Length: <=4} && Jets.All(j=>j is {Valid:true}) && GroundServices.SafeStand(Stand)
        && (Airport==null || Airport.Length==4 && Airport.All(char.IsAsciiLetterOrDigit));

    // Always use the most recent full frame. A lost datagram must not leave
    // vehicles frozen or move a different model after a membership change.
    internal GroundFrame Compress(GroundFrame basis)
    {
        if (basis.Sequence>=Sequence || basis.Items.Length!=Items.Length || Items.Length==0) return this;
        var changes=new List<int>();
        for(int i=0;i<Items.Length;i++)
        {
            var a=basis.Items[i]; var b=Items[i];
            if (a.I!=b.I || a.M!=b.M) return this;
            if (a!=b) {changes.Add(i);changes.Add(b.X);changes.Add(b.Y);changes.Add(b.H);}
        }
        return this with {Basis=basis.Sequence,Moves=changes.ToArray(),Items=[]};
    }

    internal GroundFrame? Expand(GroundFrame basis)
    {
        if (Basis!=basis.Sequence || Basis<=0 || Sequence<=Basis || Items is not {Length:0} ||
            Moves is {Length:>176} || (Moves?.Length??0)%4!=0) return null;
        var items=(GroundItem[])basis.Items.Clone();
        int previous=-1;
        for(int i=0;i<(Moves?.Length??0);i+=4)
        {
            int n=Moves![i];
            if(n<=previous || n>=items.Length)return null;
            items[n]=items[n] with {X=Moves[i+1],Y=Moves[i+2],H=Moves[i+3]};
            previous=n;
        }
        return this with {Basis=0,Moves=null,Items=items};
    }
}

internal sealed record GroundReading(uint Id, string Title, Position Point, double Heading, double AboveGround,
    double BodyY=0,double Front=0,double Back=0);
internal sealed record GroundScene(string Pilot, Position Origin, DateTimeOffset At, GroundFrame Frame)
{
    internal GroundFrame Full { get; init; } = Frame;
}
internal sealed record GroundTarget(string Pilot, uint Number, string Model, Position Point, double Heading, bool Held=false,
    int MoveInterval=100,GroundActor? Actor=null,DateTimeOffset SampleAt=default);

internal static class GroundServices
{
    internal const double RangeNm = 4, LegacyRangeNm=1.5, SpawnNm=2.5, DespawnNm=2.8;
    internal static bool SafeStand(string? value) => value is {Length:<=32} &&
        value.All(c=>char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '.' or '(' or ')');
    internal static bool Eligible(RelayTelemetry? t, DateTimeOffset at, DateTimeOffset now) =>
        t is { OnGround:true, Paused:false, SimRate:1, GroundSpeedKnots: >= 0 and <= 45 } &&
        (now-at).TotalMilliseconds is >= -250 and <= 1500;

    // Do not infer ownership of other clients' ramp equipment. Only capture local
    // FSDT objects in the service area and exclude our own replicated scenery.
    internal static GroundItem[] Capture(Position own, IEnumerable<GroundReading> readings, Func<uint,bool> replica, bool includeJet16=false)
    {
        var items = new List<GroundItem>();
        foreach (var o in readings)
        {
            if (o.Id==0 || replica(o.Id) || !o.Point.IsValid || !double.IsFinite(o.Heading)
                || !double.IsFinite(o.AboveGround) || o.AboveGround is < -3 or > 25
                || GroundItem.Classify(o.Title)==null || !includeJet16 && GroundItem.Jet16(o.Title)) continue;
            var (north,east) = FormationGeometry.Displacement(own,o.Point);
            if (Math.Sqrt(north*north+east*east)*1852>149) continue;
            items.Add(new(o.Id,o.Title,(int)Math.Round(east*18520),(int)Math.Round(north*18520),
                (int)Math.Round(FormationGeometry.Normalize(o.Heading))%360));
        }
        return items.OrderBy(i=>i.Kind=="Towbar").ThenBy(i=>i.X*i.X+i.Y*i.Y).Take(44).OrderBy(i=>i.I).ToArray();
    }

    internal static IEnumerable<GroundTarget> Targets(GroundScene scene, bool held=false)
    {
        foreach (var a in scene.Frame.Actors??[])
            yield return new(scene.Pilot,a.I,a.M,FormationGeometry.Offset(scene.Origin,a.Y/18520d,a.X/18520d),a.H,held,Actor:a);
        foreach (var o in scene.Frame.Items)
            yield return new(scene.Pilot,o.I,o.M,FormationGeometry.Offset(scene.Origin,o.Y/18520d,o.X/18520d),o.H,held,SampleAt:scene.At);
    }

    internal static IEnumerable<GroundTarget> DistinctVehicles(IEnumerable<GroundTarget> targets,GroundReading[] local)
    {
        var seen=new List<GroundTarget>();
        static bool SameSpot(Position a, Position b) => Math.Abs(a.Latitude-b.Latitude)<.000015 &&
            a.DistanceNm(b)*1852<1.4;
        foreach(var t in targets)
        {
            // Two service areas overlap at neighbouring gates. Do not duplicate
            // an existing local object or the same vehicle reported by two pilots.
            if (local.Any(o=>SameSpot(t.Point,o.Point) && (t.Actor!=null ? o.Title==t.Model :
                    GroundItem.Classify(o.Title)==GroundItem.Classify(t.Model))) ||
                seen.Any(o=>o.Pilot!=t.Pilot && o.Model==t.Model && SameSpot(t.Point,o.Point))) continue;
            seen.Add(t);
            yield return t;
        }
    }

    internal static GroundFlags JetwayState(uint ownId, uint attached, int status) =>
        ownId == 0 || ownId != attached ? GroundFlags.None : status switch
        {
            7=>GroundFlags.Jetway, >=1 and <=6=>GroundFlags.JetwayMoving, _=>GroundFlags.None
        };
}
