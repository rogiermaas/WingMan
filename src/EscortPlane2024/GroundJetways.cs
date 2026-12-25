using System.Runtime.InteropServices;

namespace EscortPlane2024;

// Both object IDs in these samples belong exclusively to the local simulator.
// A partner can describe a bridge, but cannot supply an object ID to control.
internal sealed record LocalJetway(Position Point,int Door,int Stage,int Parking,uint Bridge,uint Aircraft)
{
    internal double Side {get;init;}=double.NaN;
    internal double Up {get;init;}=double.NaN;
    internal double Forward {get;init;}=double.NaN;
    internal bool RetractingFromOwn {get;init;}
    internal bool Ours(uint? own) => own is >0 && (Aircraft==own || RetractingFromOwn);
}

internal static class GroundJetways
{
    // One instance per SimConnect connection. Never publish a partial set of bridges.
    internal sealed class Receiver
    {
        private readonly List<LocalJetway> pending=[];
        internal int Layout {get;private set;}
        private uint nextPage,expectedPages;
        private uint? lastOwn;
        private DateTimeOffset last;
        private string priorAirport="";
        internal void Reset()
        {
            pending.Clear();
            nextPage=expectedPages=0;
            Layout=0; last=default; lastOwn=null; priorAirport="";
        }
        private static uint U(nint p,int offset) => unchecked((uint)Marshal.ReadInt32(p,offset));
        private static double D(nint p,int offset) => BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p,offset));
        internal bool Accept(nint packet,uint size,string airport,DateTimeOffset now,uint? own,List<LocalJetway> current)
        {
            if (size<28 || airport.Length!=4) return false;
            uint count=U(packet,16), page=U(packet,20), pages=Math.Max(1u,U(packet,24));
            if (page==0) {pending.Clear();nextPage=0;expectedPages=pages;}
            if (page!=nextPage || pages!=expectedPages || page>=pages || count>1024-pending.Count) return false;
            // MSFS 2024 packs Pitch, Bank, Heading as three floats. Only accept
            // complete, known layouts. Do not stride past the received buffer.
            int stride=count==0 ? 160 : (int)((size-28)/count);
            if (stride is not (160 or 172) || size-28!=count*stride) return false;
            Layout=stride;
            int stateOffset=stride==160 ? 48 : 60;
            bool continuous=lastOwn==own && own is >0 && priorAirport==airport &&
                (now-last).TotalSeconds is >=0 and <5;
            for(int i=0;i<count;i++)
            {
                nint j=packet+28+i*stride;
                if (Marshal.PtrToStringAnsi(j,4)!=airport) {Reset();return false;}
                var b=new LocalJetway(new(D(j,12),D(j,20),0),Marshal.ReadInt32(j,stateOffset+4),
                    Marshal.ReadInt32(j,stateOffset),Marshal.ReadInt32(j,8),U(j,stride-8),U(j,stride-4))
                    {Side=D(j,stateOffset+8),Up=D(j,stateOffset+16),Forward=D(j,stateOffset+24)};
                // MSFS clears AttachedObjectId at the start of retraction. Only
                // carry our identity across consecutive samples of this exact bridge.
                if (continuous && b is {Stage:>=4 and <=6,Aircraft:0,Bridge:>0} &&
                    current.Any(v=>v.Ours(own) && v.Bridge==b.Bridge && v.Parking==b.Parking &&
                        v.Stage is >=1 and <=7 && v.Point.DistanceNm(b.Point)*1852<1))
                    b=b with {RetractingFromOwn=true};
                pending.Add(b);
            }
            if (++nextPage!=pages) return false;
            current.Clear();current.AddRange(pending);
            last=now;lastOwn=own;priorAirport=airport;
            expectedPages=0;
            return true;
        }
    }

    internal static GroundJet[] Capture(Position origin,IReadOnlyList<LocalJetway> local,uint? own,ref GroundFlags flags)
    {
        var jets=new List<GroundJet>();
        foreach(var j in local)
        {
            if (!j.Ours(own)) continue;
            var stage=j.RetractingFromOwn ? GroundFlags.JetwayMoving : GroundServices.JetwayState(own??0,j.Aircraft,j.Stage);
            if (stage==0 || !j.Point.IsValid || origin.DistanceNm(j.Point)*1852>150) continue;
            var (n,e)=FormationGeometry.Displacement(origin,j.Point);
            var jet=new GroundJet((int)Math.Round(e*18520),(int)Math.Round(n*18520),j.Door,j.Stage,j.Parking);
            if (!jet.Valid) continue;
            jets.Add(jet);
            flags|=stage;
            if (jets.Count==4) break;
        }
        return jets.ToArray();
    }

    internal static LocalJetway? Match(string airport,GroundScene scene,GroundJet jet,IEnumerable<LocalJetway> local)
    {
        if (airport.Length!=4 || !string.Equals(airport,scene.Frame.Airport,StringComparison.OrdinalIgnoreCase) || !jet.Valid)
            return null;
        var pivot=FormationGeometry.Offset(scene.Origin,jet.Y/18520d,jet.X/18520d);
        // Sceneries may use different parking indexes. Never assume that the
        // same index is the same gate, or that a multi-bridge gate is unique.
        LocalJetway? found=null;
        foreach(var j in local)
        {
            if (!j.Point.IsValid || j.Point.DistanceNm(pivot)*1852>5) continue;
            if (found!=null) return null;
            found=j;
        }
        return found;
    }

    internal static string? State(LocalJetway? j,uint? own) => j switch
    {
        null=>"No local match",
        {Stage:0,Aircraft:0}=>"Free in MSFS",
        {Aircraft:not 0} when j.Aircraft==own=>"Your jetway",
        {Stage:7,Aircraft:not 0}=>"Docked in MSFS",
        _=>"Busy in MSFS"
    };
}
