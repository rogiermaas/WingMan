namespace EscortPlane2024;

// Event 14, schema 3 parts only. No pilot, gate, object ID, airport, absolute
// coordinates or raw GSX data. Door geometry is relative to our own aircraft.
internal sealed class ApronTrace
{
    internal int Received, Rejected, WithJetway, Missed;
    private DateTimeOffset next;
    internal void Clear() => (Received,Rejected,WithJetway,Missed,next)=(0,0,0,0,default);
    internal bool Due(DateTimeOffset now) => now>=next;
    private static double Millimetres(double n) => double.IsFinite(n) && Math.Abs(n)<90 ?
        Math.Round(n*1000) : DevReport.Missing;
    internal double[] Read(DateTimeOffset now,int flags,int stride,IReadOnlyList<LocalJetway> gates,
        uint? own,GroundFrame? queued,IEnumerable<GroundScene> peers,string airport,int approved,int drawn,int unavailable)
    {
        int mine=0,localMask=0,remote=0,remoteMask=0,matched=0,actors=0,pilots=0;
        LocalJetway? door=null;
        foreach(var g in gates)
        {
            if (!g.Ours(own) || g.Stage is <1 or >7) continue;
            localMask|=1<<g.Stage;
            mine++;
            if (g.Aircraft==own && (door==null || g.Door<door.Door)) door=g;
        }
        foreach(var scene in peers)
        {
            pilots++;
            actors+=scene.Frame.Actors?.Length??0;
            foreach(var jet in scene.Frame.Jets)
            {
                if (!jet.Valid) continue;
                remote++;
                remoteMask|=1<<jet.Stage;
                if (GroundJetways.Match(airport,scene,jet,gates)!=null) matched++;
            }
        }
        double[] row=[flags,stride,gates.Count,mine,localMask,door?.Door??-1,
            Millimetres(door?.Side??double.NaN),Millimetres(door?.Up??double.NaN),
            Millimetres(door?.Forward??double.NaN),(int)(queued?.Services??0),
            queued?.Items.Length??0,queued?.Actors?.Length??0,WithJetway,Received,Rejected,
            remote,remoteMask,matched,approved,actors,drawn,unavailable,pilots,Missed];
        Clear();next=now.AddSeconds(1);
        return row;
    }
}
