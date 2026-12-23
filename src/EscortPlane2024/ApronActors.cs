namespace EscortPlane2024;

// Only positions and animation samples from the sending simulator. Each pilot
// has a separate timeline. Never start, stop or speed up a local GSX service.
internal enum ApronChannel { None, BodyY, Front, Back }
internal sealed record GroundActor(uint I,string M,int X,int Y,int H,int Z,int A)
{
    internal const int Limit=12;
    internal bool Valid => I!=0 && X is >=-1500 and <=1500 && Y is >=-1500 and <=1500 &&
        X*X+Y*Y<=2250000 && H is >=0 and <360 && Z is >=-20 and <=1000 && A is >=0 and <=16384 &&
        GroundItem.SafeTitle(M) && Kind(M)!=null && (Channel(M)!=ApronChannel.None || A==0);

    internal static string? Kind(string name)
    {
        if (name==null || name.Length>72) return null;
        string m=name.ToUpperInvariant();
        if (m.Contains("SEATED") || m.Contains("_SEATS") || m.Contains("ATTACHED") ||
            m.Contains("_HALF") || m.Contains("_CORRIDOR")) return null;
        if (m.StartsWith("FSDT_PASSENGER_") && !m.StartsWith("FSDT_PASSENGER_GUIDANCE_")) return "Passengers";
        if (m.StartsWith("FSDT_PALLET_") || m.StartsWith("FSDT_GSX_LUGGAGE_") ||
            m.StartsWith("FSDT_PAX_BARRIER_") || m.StartsWith("FSDT_AIRLINE_TROLLEY")) return "Baggage and equipment";
        return m.StartsWith("FSDT_BAGGAGE_LOADER_MAN_") || m.StartsWith("FSDT_CLEANING_CREW_") ||
            m.StartsWith("FSDT_CATERING_MAN_") || m.StartsWith("FSDT_CATERING_WOMAN_") ||
            m.StartsWith("FSDT_WINGWALKER_") || m.StartsWith("FSDT_MARSHALLER_") ||
            m.StartsWith("FSDT_MAN_FUEL_HYDRANT") || m.StartsWith("FSDT_FUELMAN_") ||
            m.StartsWith("FSDT_FUELER_MAN1_") || m.StartsWith("FSDT_OPERATOR_STAIRCASE_") ||
            m.StartsWith("FSDT_MAN1_STAIRCASE_") || m.StartsWith("FSDT_WOMAN1_STAIRCASE_") ||
            m.StartsWith("FSDT_ATTENDANT_") ? "Ground crew" : null;
    }
    internal static ApronChannel Channel(string title)
    {
        var m=title.ToUpperInvariant();
        if (Kind(m)=="Passengers" || m.StartsWith("FSDT_ATTENDANT_")) return ApronChannel.BodyY;
        if (Kind(m)!="Ground crew") return ApronChannel.None;
        if (m.StartsWith("FSDT_CLEANING_CREW_") || m.Contains("STAIRCASE") ||
            m=="FSDT_MAN_FUEL_HYDRANT") return ApronChannel.Front;
        if (m.Contains("LOADER_MAN") || m.Contains("CATERING_") || m.Contains("FUEL")) return ApronChannel.Back;
        return ApronChannel.None;
    }
    internal static GroundActor[] Capture(Position origin,IEnumerable<GroundReading> readings,Func<uint,bool> replica)
    {
        var result=new List<GroundActor>();
        foreach (var o in readings)
        {
            if (o.Id==0 || replica(o.Id) || !GroundItem.SafeTitle(o.Title) || Kind(o.Title)==null ||
                !o.Point.IsValid || !double.IsFinite(o.AboveGround+o.Heading) || o.AboveGround is < -.65 or > 32.8) continue;
            var (north,east)=FormationGeometry.Displacement(origin,o.Point);
            if (Math.Sqrt(north*north+east*east)*1852>75) continue;
            var raw=Channel(o.Title) switch {
                ApronChannel.BodyY=>o.BodyY,ApronChannel.Front=>o.Front,ApronChannel.Back=>o.Back,_=>0 };
            int animation=double.IsFinite(raw) && raw is >0 and <=16384 ? (int)Math.Round(raw) : 0;
            var a=new GroundActor(o.Id,o.Title,(int)Math.Round(east*18520),(int)Math.Round(north*18520),
                (int)Math.Round(FormationGeometry.Normalize(o.Heading))%360,(int)Math.Round(o.AboveGround*30.48),animation);
            if (a.Valid) result.Add(a);
        }
        // Keep the same people while visible. A dense queue must not displace
        // all the service staff, or put the existing vehicle stream at risk.
        var order=result.OrderBy(a=>a.I).ToArray();
        return order.GroupBy(a=>Kind(a.M)).SelectMany(g=>g.Take(2)).Concat(order)
            .DistinctBy(a=>a.I).Take(Limit).OrderBy(a=>a.I).ToArray();
    }
}
