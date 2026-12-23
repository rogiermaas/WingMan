using System.Runtime.InteropServices;
using static EscortPlane2024.NativeSimConnect;

namespace EscortPlane2024;

// Only a fresh movement of a bridge attached to the sending pilot can request
// a helper. An empty stand, a GSX menu action or a missing packet cannot.
internal sealed class JetwayDemand
{
    internal sealed record Request(string Pilot,string Airport,int Parking,uint Bridge,string Profile,int Door);
    private Request? current;
    private DateTimeOffset seen;
    private long sequence;
    private bool confirmed;
    internal Request? Active => confirmed ? current : null;

    internal static string? Profile(string model)
    {
        string name=model.ToUpperInvariant().Replace(" ","").Replace("-","");
        if (name.Contains("NEO") || name.Contains("A21N") || name.Contains("LEAP") ||
            name.Contains("PW11") || name.Contains("MAX")) return null;
        if (name.Contains("A321") && (name.Contains("CEO") || name.Contains("CFM") || name.Contains("IAE")))
            return "A321-CEO";
        if ((name.Contains("737800") || name.Contains("B738")) && name.Contains("BDSF")) return "B738-BDSF";
        return null;
    }
    internal void Reset()
    {
        current=null; seen=default; sequence=0; confirmed=false;
    }
    internal void Read(GroundScene s,RelayTelemetry peer,string airport,IReadOnlyList<LocalJetway> gates,
        uint own,DateTimeOffset now)
    {
        var f=s.Frame;
        if ((now-s.At).TotalSeconds is < -.25 or > 2 || s.At<=seen) return;
        if (!peer.OnGround || peer.Paused || peer.SimRate!=1 || peer.GroundSpeedKnots>=.35 ||
            Profile(peer.Model) is not {} type || s.Pilot!=current?.Pilot && current!=null)
        { Reset(); return; }
        // No service report during a GSX restart. Age the existing lease out.
        if ((f.Services & GroundFlags.Pushback)!=0) { Reset(); return; }
        if (f.Jets.Length==0) return;
        if (f.Jets.Length!=1 || f.Jets[0] is not {Door:0} jet || !f.Valid ||
            jet.Stage is >=4 and <=6)
        { Reset(); return; }
        if (GroundJetways.Match(airport,s,jet,gates) is not {Bridge:>0} gate || own==0 ||
            gate.Ours(own) || gates.Any(g=>g.Parking==gate.Parking && g.Ours(own)))
        { Reset(); return; }
        var key=new Request(s.Pilot,airport,gate.Parking,gate.Bridge,type,jet.Door);
        if (current!=key || now-seen>TimeSpan.FromSeconds(confirmed ? 12 : 5)) Reset();
        if (f.Sequence<=sequence) return;
        if (jet.Stage==7 && current==null) return; // A cached attachment is not a request.
        if (jet.Stage!=7 && (f.Services & GroundFlags.JetwayMoving)==0) return;
        if (jet.Stage==7 && (f.Services & GroundFlags.Jetway)==0) return;
        confirmed=current==key;
        current=key; sequence=f.Sequence; seen=s.At;
    }
    internal void Expire(DateTimeOffset now)
    {
        if (now-seen>TimeSpan.FromSeconds(12)) Reset();
    }
}

// Experimental parked-ATC port. Its own SimConnect connection owns exactly
// one request and one helper. No global jetway command or parking placeholders.
internal sealed class JetwayLab : IDisposable
{
    [DllImport("SimConnect.dll", ExactSpelling=true, CharSet=CharSet.Ansi)]
    private static extern int SimConnect_AICreateParkedATCAircraft_EX1(nint h,string title,string? livery,
        string tail,string airport,uint request);
    private nint handle;
    private uint helper, own;
    private DateTimeOffset start;
    private JetwayDemand.Request? attempted;
    internal static bool Isolated(JetwayDemand.Request d,IReadOnlyList<LocalJetway> gates) =>
        gates.Count(g=>g.Stage==0 && g.Aircraft==0)==1 &&
        gates.Any(g=>g.Bridge==d.Bridge && g.Parking==d.Parking && g.Stage==0 && g.Aircraft==0);
    internal static bool Matches(JetwayDemand.Request d,LocalJetway g,uint helper) =>
        helper!=0 && g.Aircraft==helper && g.Parking==d.Parking && g.Bridge==d.Bridge && g.Door==d.Door;
    internal void Tick(JetwayDemand.Request? desired,IReadOnlyList<LocalJetway> gates,
        uint ownId,DateTimeOffset now,bool fresh,Action<string> report)
    {
        if (desired!=attempted || ownId!=own && handle!=0) { Dispose(); attempted=null; }
        if (desired==null || ownId==0) return;
        if (attempted==null)
        {
            if (!fresh) return;
            attempted=desired;
            // Deliberate opt-in per airport and local stand. Never accept a gate
            // command, object ID, model path or activation option from the wire.
            if (Environment.GetEnvironmentVariable("WINGMAN_JETWAY_TRIAL")!=$"{desired.Airport}/{desired.Parking}")
            { report("request_only"); return; }
            if (!Isolated(desired,gates)) { report("needs_exact_stand"); return; }
            own=ownId; start=now;
            try
            {
                if (SimConnect_Open(out handle,"WingMan isolated jetway",0,0,0,uint.MaxValue)<0 ||
                    SimConnect_AICreateParkedATCAircraft_EX1(handle,"WingMan Jetway "+desired.Profile,null,
                        "WMJ",desired.Airport,1)<0)
                { Dispose(); report("unavailable"); return; }
                report("requested");
            }
            catch(EntryPointNotFoundException) { Dispose(); report("unavailable"); }
        }
        if (handle==0) return;
        for(int i=0;i<32 && SimConnect_GetNextDispatch(handle,out var p,out var size)>=0 && p!=0;i++)
        {
            if(size<12) continue;
            int k=Marshal.ReadInt32(p,8);
            if(k==3 || k==1) { Dispose(); report("cancelled"); return; }
            if(k==12 && size>=20 && Marshal.ReadInt32(p,12)==1 && helper==0)
            {
                uint id=unchecked((uint)Marshal.ReadInt32(p,16));
                if (id is 0 or uint.MaxValue || id==own || gates.Any(g=>g.Bridge==id))
                { Dispose(); report("invalid_assignment"); return; }
                helper=id;
            }
        }
        if (!fresh) return;
        var match=gates.FirstOrDefault(g=>g.Bridge==desired.Bridge);
        if (match==null || match.Aircraft!=0 && match.Aircraft!=helper ||
            helper!=0 && gates.Any(g=>g.Aircraft==helper && !Matches(desired,g,helper)) ||
            now-start>TimeSpan.FromSeconds(10) && (helper==0 || !Matches(desired,match,helper)) ||
            now-start>TimeSpan.FromSeconds(100) && match.Stage!=7)
        { Dispose(); report("wrong_or_missing_gate"); }
    }
    public void Dispose()
    {
        if (handle==0) return;
        try { if (helper!=0 && helper!=own) SimConnect_AIRemoveObject(handle,helper,2); }
        finally { SimConnect_Close(handle); handle=0; helper=0; }
    }
}
