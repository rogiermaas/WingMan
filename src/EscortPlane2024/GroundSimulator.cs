using System.Runtime.InteropServices;
using static EscortPlane2024.NativeSimConnect;

namespace EscortPlane2024;

// Dedicated SimConnect connection. Never issue flight commands, GSX commands or
// jetway events. Closing this handle also drops any outstanding AI creations.
internal sealed class GroundSimulator : IGroundRenderer, IDisposable
{
    private nint handle;
    private uint request=100;
    private readonly GroundReplicas replicas;
    private readonly GsxMonitor gsx;
    private readonly Task<GroundCatalog> catalog;
    private readonly CancellationTokenSource stopCatalog=new();
    private GroundReading[] nearby=[];
    private readonly Dictionary<uint,uint> creates = [];
    private readonly Dictionary<uint,GroundReading> local = [];
    private readonly List<LocalJetway> jetways = [], pendingJets=[];
    private uint nextJetPacket;
    private DateTimeOffset nextScan,nextMove,nextGate,nextSystems,jetwayAt,systemAt,cargoAt,scanAt,lastComplete;
    private string airport="";
    private GroundFlags systemFlags,cargoFlags;
    private uint? ownId;
    private uint scan;
    private bool scanComplete;
    internal int Drawn => replicas.Count;
    internal int DrawnFor(string id) => replicas.DrawnFor(id);
    internal int Unavailable => replicas.Unavailable;
    internal GsxMonitor.Reading GsxReading => gsx.Last;
    internal string? JetwayStatus(GroundScene scene,GroundJet jet,DateTimeOffset now)
    {
        if (scene.Frame.Airport==null || now-jetwayAt>TimeSpan.FromSeconds(4)) return null;
        return GroundJetways.State(GroundJetways.Match(airport,scene,jet,jetways),ownId);
    }

    internal GroundSimulator(string? vehicleDirectory=null)
    {
        if (SimConnect_Open(out handle,"WingMan ground services",0,0,0,uint.MaxValue)<0)
            throw new IOException("Ground connection unavailable");
        try
        {
            var token=stopCatalog.Token;
            catalog=Task.Run(()=>GroundCatalog.Load(vehicleDirectory,token),token);
            replicas=new(this,model=>catalog.IsCompletedSuccessfully ? catalog.Result.Alternate(model) : null);
            void Add(uint id,string name,string? units="Bool",uint type=4)
            {
                if (SimConnect_AddToDataDefinition(handle,id,name,units,type,0,uint.MaxValue)<0)
                    throw new IOException("Ground definition unavailable");
            }
            Add(1,"TITLE",null,9);
            Add(1,"PLANE LATITUDE","degrees");
            Add(1,"PLANE LONGITUDE","degrees");
            Add(1,"PLANE HEADING DEGREES TRUE","degrees");
            Add(1,"PLANE ALT ABOVE GROUND","feet");
            Add(2,"Initial Position",null,12);
            Add(3,"ATC ON PARKING SPOT");
            Add(3,"EXTERNAL POWER AVAILABLE:1");
            Add(4,"L:FSDT_GSX_BOARDING_CARGO","Number");
            Add(4,"L:FSDT_GSX_DEBOARDING_CARGO","Number");
            SimConnect_SubscribeToSystemEvent(handle,1,"ObjectRemoved");
            gsx=new();
        }
        catch { stopCatalog.Cancel();stopCatalog.Dispose();SimConnect_Close(handle); handle=0; throw; }
    }

    private static uint U(nint p,int offset) => unchecked((uint)Marshal.ReadInt32(p,offset));
    private static double D(nint p,int offset) => BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p,offset));

    private void Dispatch(nint p,uint size,DateTimeOffset now)
    {
        switch (U(p,8))
        {
            case 3: throw new IOException("Ground connection closed");
            case 1 when size>=24:
                if (creates.Remove(U(p,16),out uint failed)) replicas.Failed(failed);
                break;
            case 5 when size>=28:
                uint removed=U(p,20);
                replicas.Removed(removed);
                local.Remove(removed);
                break;
            case 12 when size>=20:
                uint created=U(p,16);
                if (created==ownId) throw new InvalidDataException();
                var sent=creates.FirstOrDefault(e=>e.Value==U(p,12));
                creates.Remove(sent.Key);
                replicas.Created(U(p,12),created);
                local.Remove(created);
                break;
            case 9 when size>=328 && U(p,12)==scan && U(p,20)==1:
                uint id=U(p,16);
                if (!replicas.Owns(id) && id!=ownId && local.Count<256)
                {
                    var title=Marshal.PtrToStringAnsi(p+40,256)?.Split('\0')[0] ?? "";
                    if (GroundItem.Classify(title)!=null)
                        local[id]=new(id,title,new(D(p,296),D(p,304),0),D(p,312),D(p,320));
                }
                if (U(p,28)+1>=U(p,32)) scanComplete=true;
                break;
            case 8 when size>=56 && U(p,20)==3:
                systemAt=now;
                systemFlags=(D(p,40)==1?GroundFlags.Parked:0) | (D(p,48)==1?GroundFlags.Power:0);
                break;
            case 8 when size>=56 && U(p,20)==4:
                cargoAt=now;
                cargoFlags=(D(p,40)==1?GroundFlags.Loading:0) | (D(p,48)==1?GroundFlags.Unloading:0);
                break;
            case 31 when size>=28:
                // SIMCONNECT_RECV_JETWAY_DATA / SIMCONNECT_JETWAY_DATA, pack(1).
                uint count=U(p,16);
                if (count>(size-28)/172 || airport.Length!=4) return;
                uint page=U(p,20),pages=Math.Max(1u,U(p,24));
                if (page==0) {pendingJets.Clear();nextJetPacket=0;}
                if (page!=nextJetPacket || page>=pages || count>1024-pendingJets.Count) return;
                for(int i=0;i<count;i++)
                {
                    nint j=p+28+i*172;
                    if (Marshal.PtrToStringAnsi(j,4)!=airport) return;
                    pendingJets.Add(new(new(D(j,12),D(j,20),0),Marshal.ReadInt32(j,64),
                        Marshal.ReadInt32(j,60),Marshal.ReadInt32(j,8),U(j,164),U(j,168)));
                }
                if(++nextJetPacket==pages)
                {
                    jetways.Clear();jetways.AddRange(pendingJets);
                    jetwayAt=now;
                }
                break;
        }
    }

    internal GroundFrame? Step(RelayTelemetry? source, uint? ownObject, DateTimeOffset now, IEnumerable<GroundTarget> targets, bool distant=false)
    {
        ownId=ownObject;
        for(int i=0;i<512;i++)
        {
            if (SimConnect_GetNextDispatch(handle,out var packet,out uint size)<0 || packet==0) break;
            if (size>=12) Dispatch(packet,size,now);
        }
        if (now>=nextMove)
        {
            nextMove=now.AddMilliseconds(100);
            replicas.Update(GroundServices.DistinctVehicles(targets,nearby),now);
        }
        if (source==null) return null;
        var state=gsx.Current;
        if (state.Airport!=airport)
        {
            airport=state.Airport; nextGate=jetwayAt=default; jetways.Clear();pendingJets.Clear();nextJetPacket=0;
        }
        if (now>=nextGate && airport.Length==4)
        {
            nextGate=now.AddSeconds(2);
            SimConnect_RequestJetwayData(handle,airport,0,0);
        }
        if (now>=nextSystems)
        {
            nextSystems=now.AddMilliseconds(500);
            SimConnect_RequestDataOnSimObject(handle,3,3,0,1,0,0,0,0);
            SimConnect_RequestDataOnSimObject(handle,4,4,0,1,0,0,0,0);
        }
        if (!scanComplete && now<nextScan) return null;
        var origin=new Position(source.Latitude,source.Longitude,source.AltitudeFeet);
        // No matches produces no data packet on some versions of SimConnect.
        bool complete=scanComplete && now-scanAt<TimeSpan.FromSeconds(1.5);
        if (complete)
        {
            lastComplete=now;
            if (!replicas.Waiting) nearby=local.Values.Where(o=>!replicas.Owns(o.Id)).ToArray();
        }
        else if(now-lastComplete>=TimeSpan.FromSeconds(2)) nearby=[];
        var objects=complete ? GroundServices.Capture(origin,nearby,replicas.Owns) : [];
        // A single missed scan is not an authoritative empty stand. MSFS also
        // returns no packet for a genuinely empty area, so bound this wait.
        bool skip=replicas.Waiting || !complete && now-lastComplete<TimeSpan.FromSeconds(2);
        local.Clear(); scanComplete=false;
        if (now>=nextScan)
        {
            nextScan=now.AddMilliseconds(distant?750:275);
            scanAt=now; scan=++request;
            if (SimConnect_RequestDataOnSimObjectType(handle,scan,1,150,5)<0) throw new IOException("Ground scan failed");
        }
        if (skip) return null;
        var flags=state.Services;
        if (now-systemAt<TimeSpan.FromSeconds(1.5)) flags|=systemFlags;
        if (now-cargoAt<TimeSpan.FromSeconds(1.5)) flags|=cargoFlags;
        var jets=new List<GroundJet>();
        if (now-jetwayAt<TimeSpan.FromSeconds(3))
            foreach(var j in jetways)
            {
                if(j.Aircraft==0 || j.Aircraft!=ownId)continue;
                if(jets.Count>=4)break;
                var stage=GroundServices.JetwayState(ownObject??0,j.Aircraft,j.Stage);
                if (stage==0 || !j.Point.IsValid || origin.DistanceNm(j.Point)*1852>150) continue;
                var (n,e)=FormationGeometry.Displacement(origin,j.Point);
                var jet=new GroundJet((int)Math.Round(e*18520),(int)Math.Round(n*18520),j.Door,j.Stage,j.Parking);
                if (jet.Valid) {jets.Add(jet);flags|=stage;}
            }
        var spot=source.GroundSpeedKnots<1.5 && (state.Spot!=null ? origin.DistanceNm(state.Spot)*1852<75 :
            flags.HasFlag(GroundFlags.Parked)) ? state.Stand : "";
        if (spot.Length>0) flags|=GroundFlags.Parked;
        if (spot.Contains("Gate",StringComparison.OrdinalIgnoreCase) || jets.Count!=0) flags|=GroundFlags.Gate;
        return new(source.Sequence,objects,flags,jets.ToArray(),spot) {Airport=jets.Count>0 ? airport : null};
    }

    private static GroundPosition Initial(GroundTarget target) => new()
    {
        Latitude=target.Point.Latitude,Longitude=target.Point.Longitude,Altitude=target.Point.AltitudeFeet,
        Heading=target.Heading,OnGround=1
    };

    uint IGroundRenderer.Create(GroundTarget target)
    {
        if (GroundItem.Classify(target.Model)==null || !target.Point.IsValid) return 0;
        uint key=++request;
        int hr;
        try { hr=SimConnect_AICreateSimulatedObject_EX1(handle,target.Model,null,Initial(target),key); }
        catch (EntryPointNotFoundException) { hr=SimConnect_AICreateSimulatedObject(handle,target.Model,Initial(target),key); }
        if (hr<0) return 0;
        if (SimConnect_GetLastSentPacketID(handle,out uint packet)>=0) creates[packet]=key;
        return key;
    }

    void IGroundRenderer.Move(uint id,GroundTarget target)
    {
        if (id==ownId || id==0 || !replicas.Owns(id)) return;
        var pose=Initial(target);
        SetGroundPosition(handle,2,id,0,1,56,ref pose);
    }

    void IGroundRenderer.Remove(uint id)
    {
        if (id!=0 && id!=ownId && replicas.Owns(id)) SimConnect_AIRemoveObject(handle,id,++request);
    }

    public void Dispose()
    {
        if (handle==0) return;
        try { replicas.Clear(); }
        finally { stopCatalog.Cancel();stopCatalog.Dispose();gsx.Dispose();SimConnect_Close(handle);handle=0; }
    }
}
