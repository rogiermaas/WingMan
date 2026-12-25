using System.Runtime.InteropServices;
using static EscortPlane2024.NativeSimConnect;

namespace EscortPlane2024;

// Local, read-only scenery lookup. Never accept an airport or parking index from a peer
// as a SimConnect request. An ATC parking indication by itself can also mean a ramp.
internal sealed class ApronAirport
{
    private const uint Definition=10;
    private static readonly string[] Fields=["OPEN AIRPORT","LATITUDE","LONGITUDE","OPEN TAXI_PARKING",
        "TYPE","NAME","NUMBER","SUFFIX","HEADING","RADIUS","BIAS_X","BIAS_Z",
        "CLOSE TAXI_PARKING","CLOSE AIRPORT"];
    internal sealed record Stand(int Index,int Type,int Name,int Number,int Suffix,double Heading,
        double Radius,double East,double North)
    {
        internal bool IsGate => Type is 8 or 9 or 10 or 15;
        private static string Letter(int code) => code is >=12 and <=37 ? ((char)('A'+code-12)).ToString() : "";
        internal string Label => Number is >0 and <=65535 ? $"{Letter(Name)}{Number}{Letter(Suffix)}" : "";
    }
    private sealed record Layout(string Code,Position Center,Stand[] Spots);
    private readonly Dictionary<string,Position> candidates=[];
    private readonly List<Layout> layouts=[];
    private readonly List<Stand> pending=[];
    private readonly Queue<string> requested=[];
    private Position? anchor,center,lastLookup;
    private string lastCode="";
    private string loading="", preferred="";
    private uint listId,detailId,page,pages,total;
    private bool defined,unsupported,failed;
    private DateTimeOffset retry,deadline;
    private static uint U(nint p,int offset)=>unchecked((uint)Marshal.ReadInt32(p,offset));
    private static double D(nint p,int offset)=>BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p,offset));
    private static float F(nint p,int offset)=>BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p,offset));

    internal void Update(nint handle,ref uint request,Position here,string gsx,DateTimeOffset now)
    {
        if (anchor==null || anchor.DistanceNm(here)>2 || gsx!=preferred)
        {
            anchor=here; preferred=gsx; lastLookup=null;
            candidates.Clear(); layouts.Clear(); requested.Clear();
            listId=detailId=0; retry=default;
        }
        if (unsupported) return; // A supplied GSX airport is still usable on older runtimes.
        try
        {
            if (!defined)
            {
                foreach(string field in Fields)
                    if (SimConnect_AddToFacilityDefinition(handle,Definition,field)<0)
                    { unsupported=true; return; }
                defined=true;
            }
            if (listId!=0 || detailId!=0)
            {
                if (now<deadline) return;
                if (listId!=0) candidates.Clear();
                listId=detailId=0;
            }
            if (requested.Count==0 && now>=retry)
            {
                retry=now.AddSeconds(30);
                if (preferred.Length==4) requested.Enqueue(preferred);
                else
                {
                    candidates.Clear(); lastLookup=null; page=pages=0;
                    deadline=now.AddSeconds(5);
                    if (SimConnect_RequestFacilitiesList_EX1(handle,0,++request)>=0) listId=request;
                    return;
                }
            }
            if (!requested.TryDequeue(out var code)) return;
            loading=code; center=null; total=0; failed=false; pending.Clear();
            deadline=now.AddSeconds(5);
            if (SimConnect_RequestFacilityData(handle,Definition,++request,code,"")>=0) detailId=request;
        }
        catch(EntryPointNotFoundException) { unsupported=true; }
    }

    // SimConnect.h packs the 9-byte ident, region and three doubles without padding.
    // Only the reality-bubble airport list is requested. Ignore late replies from a previous stop.
    internal void Receive(uint kind,nint p,uint size)
    {
        if (size<16 || anchor==null) return;
        uint id=U(p,12);
        if (kind==18 && listId!=0 && id==listId && size>=28)
        {
            uint count=U(p,16), parts=Math.Max(1u,U(p,24));
            if (U(p,20)!=page || page>=parts || parts>256 || page!=0 && pages!=parts ||
                !ValidListSize(size,count)) return;
            pages=parts;
            for(int i=0;i<count;i++)
            {
                nint item=p+28+i*36;
                if (Marshal.ReadByte(item,4)!=0) continue;
                string code=Marshal.PtrToStringAnsi(item,4)??"";
                var location=new Position(D(item,12),D(item,20),0);
                if (code.Length==4 && code.All(char.IsAsciiLetterOrDigit) && location.IsValid &&
                    anchor.DistanceNm(location)<=5) candidates[code]=location;
            }
            if (++page!=pages) return;
            lastLookup=null;
            listId=0;
            // A heliport may be closer than the reference point of a large airport.
            foreach(var pair in candidates.OrderBy(c=>anchor.DistanceNm(c.Value)).Take(3))
                requested.Enqueue(pair.Key);
            return;
        }
        if (detailId==0 || id!=detailId) return;
        if (kind==29)
        {
            detailId=0;
            if (failed || center==null || total==0 || pending.Count!=total) return;
            layouts.RemoveAll(a=>a.Code==loading);
            layouts.Add(new(loading,center,pending.ToArray()));
            lastLookup=null;
            retry=DateTimeOffset.MaxValue;
            return;
        }
        if (kind!=28 || size<40) return;
        if (U(p,24)==0 && size>=56)
        {
            center=new(D(p,40),D(p,48),0);
            if (!center.IsValid || anchor.DistanceNm(center)>5) failed=true;
        }
        else if (U(p,24)==15 && size>=72)
        {
            uint index=U(p,32), count=U(p,36);
            if (count is 0 or >4096 || index!=pending.Count || index>=count || index!=0 && count!=total)
            { failed=true; return; }
            total=count;
            pending.Add(new((int)index,(int)U(p,40),(int)U(p,44),(int)U(p,48),(int)U(p,52),
                F(p,56),F(p,60),F(p,64),F(p,68)));
        }
    }

    // At EFHK the native array includes a spare slot after the advertised
    // 60 entries. Never decode that slot, even if it looks like an airport.
    internal static bool ValidListSize(uint size,uint count) =>
        count<=4096 && (size==28+count*36 || size==28+(count+1)*36);

    internal string Code(Position here)
    {
        if (preferred.Length==4) return preferred;
        if (listId!=0 || candidates.Count==0) return "";
        if (candidates.Count==1) return candidates.First().Key;
        if (lastLookup!=null && lastLookup.DistanceNm(here)<.05) return lastCode;
        string code="";
        double nearest=double.MaxValue;
        foreach(var layout in layouts)
        {
            var (north,east)=FormationGeometry.Displacement(layout.Center,here);
            foreach(var spot in layout.Spots)
            {
                if (spot.Type is 0 or 13) continue;
                double dx=spot.East-east*1852,dz=spot.North-north*1852,d2=dx*dx+dz*dz;
                if (d2<nearest) {nearest=d2;code=layout.Code;}
            }
        }
        lastLookup=here;
        lastCode=nearest<=500*500 ? code : candidates.MinBy(c=>here.DistanceNm(c.Value)).Key;
        return lastCode;
    }

    internal Stand? At(string airport,Position here,double heading)
    {
        var layout=layouts.Find(a=>a.Code==airport);
        if (layout==null) return null;
        var (north,east)=FormationGeometry.Displacement(layout.Center,here);
        return Closest(layout.Spots,east*1852,north*1852,heading);
    }

    internal static (GroundFlags Flags,string Label) Describe(GroundFlags flags,string gsxLabel,
        Stand? native,bool hasJetway,double speed)
    {
        if (speed>=1.5 || flags.HasFlag(GroundFlags.Pushback)) return (flags,"");
        bool gate=hasJetway || gsxLabel.Contains("Gate",StringComparison.OrdinalIgnoreCase);
        if ((hasJetway || flags.HasFlag(GroundFlags.Parked)) && native is {IsGate:true})
        {
            gate=true;
            if (gsxLabel.Length==0) gsxLabel=native.Label;
        }
        if (gsxLabel.Length>0) flags|=GroundFlags.Parked;
        if (gate) flags|=GroundFlags.Gate;
        return (flags,gsxLabel);
    }

    internal static Stand? Closest(Stand[] spots,double east,double north,double heading)
    {
        Stand? first=null;
        double best=double.MaxValue,second=double.MaxValue;
        foreach(var s in spots)
        {
            if (s.Type is 0 or 13 || !double.IsFinite(s.Radius+s.Heading+s.East+s.North) || s.Radius<=0) continue;
            double dx=s.East-east,dz=s.North-north,d2=dx*dx+dz*dz;
            double radius=Math.Min(32,s.Radius);
            if (d2>radius*radius) continue;
            if (d2<best) { second=best; best=d2; first=s; }
            else if (d2<second) second=d2;
        }
        if (first==null || Math.Sqrt(second)-Math.Sqrt(best)<3 ||
            !(Math.Abs(FormationGeometry.Angle(first.Heading-heading))<=40)) return null;
        return first;
    }
}
