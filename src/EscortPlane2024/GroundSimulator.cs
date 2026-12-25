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
    private readonly Dictionary<uint,(uint Id,DateTimeOffset Deadline)> freezeChecks=[];
    private readonly Dictionary<uint,DateTimeOffset> verifyAfter=[];
    private readonly Dictionary<uint,double> groundFeet=[];
    private readonly bool actorSupport;
    private readonly bool doorSupport;
    private readonly double[] doorPoints=new double[ApronDoors.Points*5];
    private DateTimeOffset doorAt;
    private uint doorRequest;
    private readonly List<LocalJetway> jetways = [];
    private readonly GroundJetways.Receiver jetReceiver=new();
    private readonly ApronAirport apron=new();
    private DateTimeOffset nextScan,nextMove,nextGate,nextSystems,jetwayAt,systemAt,cargoAt,scanAt,lastComplete;
    private string airport="";
    private GroundFlags systemFlags,cargoFlags;
    private uint? ownId;
    private uint scan;
    private bool scanComplete,detailedScan;
    private DateTimeOffset retryDetails,lastExchange;
    internal int Drawn => replicas.Count;
    internal int DrawnFor(string id) => replicas.DrawnFor(id);
    internal int Unavailable => replicas.Unavailable;
    internal GsxMonitor.Reading GsxReading => gsx.Last;
    // Keep diagnostics numeric. Never record the full GSX snapshot or a pilot identifier.
    internal (string Connection,bool Stand,int Operations,int? Cargo) Evidence(DateTimeOffset now)
    {
        var current=gsx.Current;
        return (gsx.Last.State,current.Stand.Length>0,(int)current.Services,
            now-cargoAt<TimeSpan.FromSeconds(1.5) ? (int)cargoFlags : null);
    }
    private readonly Dictionary<string,JetwayDemand> demands=[];
    private readonly JetwayLab lab=new();
    private DateTimeOffset nextMirror;
    internal void UpdateJetways(PilotDisplayCache pilots,Position own,DateTimeOffset now,bool enabled,
        Func<GroundScene,bool> held,Action<string> report)
    {
        if (!enabled || ownId is not >0)
        {
            demands.Clear();
            lab.Tick(null,jetways,0,now,false,report);
            return;
        }
        if (now<nextMirror) return;
        nextMirror=now.AddMilliseconds(200);
        bool fresh=(now-jetwayAt).TotalSeconds is >=0 and <3;
        foreach(var id in demands.Keys.ToArray())
            if (pilots.Scene(id)==null) demands.Remove(id);
        foreach(var s in pilots.Scenes)
        {
            if (pilots.Last(s.Pilot) is not {} pilot || own.DistanceNm(s.Origin)*1852 is <25 or >650)
            { demands.Remove(s.Pilot); continue; }
            if (!demands.TryGetValue(s.Pilot,out var demand)) demands[s.Pilot]=demand=new();
            demand.Expire(now);
            if (fresh && !held(s)) demand.Read(s,pilot.Data,airport,jetways,ownId.Value,now);
        }
        // One isolated experiment at a time, never choose between two pilots.
        var active=demands.Values.Select(d=>d.Active).OfType<JetwayDemand.Request>().Take(2).ToArray();
        lab.Tick(active.Length==1 ? active[0] : null,jetways,ownId.Value,now,fresh,report);
    }

    internal double[] Trace(ApronTrace trace,DateTimeOffset now,GroundFrame? queued,
        IEnumerable<GroundScene> peers,bool exchange,bool busy)
    {
        bool fresh=(now-jetwayAt).TotalSeconds is >=0 and <3;
        int flags=(gsx.Last.State=="ready"?1:0) | (airport.Length==4?2:0) | (ownId is >0?4:0) |
            (fresh?8:0) | (gsx.Current.Stand.Length>0?16:0) | (exchange?32:0) | (busy?64:0);
        return trace.Read(now,flags,jetReceiver.Layout,fresh?jetways:[],ownId,queued,peers,
            airport,demands.Values.Count(d=>d.Active!=null),Drawn,Unavailable);
    }

    internal string? JetwayStatus(GroundScene scene,GroundJet jet,DateTimeOffset now)
    {
        if (scene.Frame.Airport==null || now-jetwayAt>TimeSpan.FromSeconds(4)) return null;
        return GroundJetways.State(GroundJetways.Match(airport,scene,jet,jetways),ownId);
    }

    // Older senders can report just ATC ON PARKING SPOT. Only enrich the
    // display from local scenery. This is never proof of a connected jetway.
    internal ApronAirport.Stand? DisplayGate(GroundScene scene,RelayTelemetry peer)
    {
        if (scene.Frame.Stand.Length!=0 || !peer.OnGround || peer.GroundSpeedKnots>=1.5 ||
            (scene.Frame.Services & (GroundFlags.Parked|GroundFlags.Pushback|GroundFlags.Gate))!=GroundFlags.Parked)
            return null;
        var spot=apron.At(airport,scene.Origin,peer.HeadingDegrees);
        return spot is { IsGate:true } ? spot : null;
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
            // Optional definitions go in a separate scan so an unsupported
            // variable can never prevent ordinary vehicles from being shared.
            Add(2,"Initial Position",null,12);
            try
            {
                Add(5,"TITLE",null,9);
                Add(5,"PLANE LATITUDE","degrees");
                Add(5,"PLANE LONGITUDE","degrees");
                Add(5,"PLANE HEADING DEGREES TRUE","degrees");
                Add(5,"PLANE ALT ABOVE GROUND","feet");
                Add(5,"VELOCITY BODY Y","m/s");
                Add(5,"WAGON FRONT LINK ORIENTATION","number");
                Add(5,"WAGON BACK LINK ORIENTATION","number");
                Add(6,"IS ALTITUDE FREEZE ON");
                Add(6,"PLANE ALTITUDE","feet");
                Add(6,"PLANE ALT ABOVE GROUND","feet");
                Add(7,"VELOCITY BODY Y","m/s");
                Add(8,"WAGON FRONT LINK ORIENTATION","number");
                Add(9,"WAGON BACK LINK ORIENTATION","number");
                actorSupport=SimConnect_MapClientEventToSimEvent(handle,22,"FREEZE_ALTITUDE_SET")>=0;
            }
            catch(IOException) { actorSupport=false; }
            try
            {
                for(int i=0;i<ApronDoors.Points;i++)
                {
                    Add(10,$"INTERACTIVE POINT TYPE:{i}","Enum");
                    Add(10,$"INTERACTIVE POINT OPEN:{i}","percent");
                    Add(10,$"INTERACTIVE POINT POSX:{i}","feet");
                    Add(10,$"INTERACTIVE POINT POSY:{i}","feet");
                    Add(10,$"INTERACTIVE POINT POSZ:{i}","feet");
                }
                doorSupport=true;
            }
            catch(IOException) { doorSupport=false; }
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
                groundFeet.Remove(removed);
                verifyAfter.Remove(removed);
                replicas.Removed(removed);
                local.Remove(removed);
                break;
            case 12 when size>=20:
                uint created=U(p,16);
                if (created==ownId) throw new InvalidDataException();
                var sent=creates.FirstOrDefault(e=>e.Value==U(p,12));
                creates.Remove(sent.Key);
                replicas.Created(U(p,12),created);
                if (replicas.IsActor(created))
                {
                    if (SimConnect_AIReleaseControl(handle,created,++request)<0 ||
                        SimConnect_TransmitClientEvent(handle,created,22,1,1,16)<0)
                        replicas.RejectActor(created);
                    // The simulator can return the previous frame if queried in
                    // the same dispatch as the event. Never animate before ACK.
                    else verifyAfter[created]=now.AddMilliseconds(250);
                }
                local.Remove(created);
                break;
            case 8 when size>=64 && U(p,20)==6:
                if (freezeChecks.Remove(U(p,12),out var check) && check.Id==U(p,16) && replicas.IsActor(check.Id))
                {
                    double elevation=D(p,48)-D(p,56);
                    if (D(p,40)==1 && double.IsFinite(elevation) && Math.Abs(D(p,56))<3)
                        groundFeet[check.Id]=elevation;
                    else replicas.RejectActor(check.Id);
                }
                break;
            case 9 when size>=328 && U(p,12)==scan && (U(p,20)==1 || U(p,20)==5 && size>=352):
                uint id=U(p,16);
                if (!replicas.Owns(id) && id!=ownId && local.Count<512)
                {
                    var title=Marshal.PtrToStringAnsi(p+40,256)?.Split('\0')[0] ?? "";
                    if (GroundItem.Classify(title)!=null)
                        local[id]=new(id,title,new(D(p,296),D(p,304),0),D(p,312),D(p,320));
                    else if (local.Count<256 && U(p,20)==5 && GroundActor.Kind(title)!=null && GroundItem.SafeTitle(title))
                        local[id]=new(id,title,new(D(p,296),D(p,304),0),D(p,312),D(p,320),D(p,328),D(p,336),D(p,344));
                }
                if (U(p,28)+1>=U(p,32)) scanComplete=true;
                break;
            case 8 when size>=40+ApronDoors.Points*40 && U(p,20)==10 &&
                U(p,12)==doorRequest && U(p,16)==ownId && U(p,36)==doorPoints.Length:
                Marshal.Copy(p+40,doorPoints,0,doorPoints.Length);
                doorAt=now;
                break;
            case 8 when size>=56 && U(p,20)==3:
                systemAt=now;
                systemFlags=(D(p,40)==1?GroundFlags.Parked:0) | (D(p,48)==1?GroundFlags.Power:0);
                break;
            case 8 when size>=56 && U(p,20)==4:
                cargoAt=now;
                cargoFlags=(D(p,40)==1?GroundFlags.Loading:0) | (D(p,48)==1?GroundFlags.Unloading:0);
                break;
            case 18 or 28 or 29:
                apron.Receive(U(p,8),p,size);
                break;
            case 31 when size>=28:
                if (jetReceiver.Accept(p,size,airport,now,ownId,jetways)) jetwayAt=now;
                break;
        }
    }

    // Prefer the current GSX operation over an incompatible simulator hint.
    // If only the two conflicting L-vars are available the direction is unknown.
    internal static GroundFlags MergeCargo(GroundFlags gsx, GroundFlags simulator)
    {
        const GroundFlags both=GroundFlags.Loading | GroundFlags.Unloading;
        bool loading=(gsx & (GroundFlags.Loading | GroundFlags.Boarding))!=0;
        bool unloading=(gsx & (GroundFlags.Unloading | GroundFlags.Deboarding))!=0;
        if (loading && unloading) return gsx & ~both;
        var hint=simulator & both;
        if (hint==both) return gsx;
        if (loading) hint&=~GroundFlags.Unloading;
        if (unloading) hint&=~GroundFlags.Loading;
        return gsx | hint;
    }

    internal GroundFrame? Step(RelayTelemetry? source, uint? ownObject, DateTimeOffset now, IEnumerable<GroundTarget> targets, bool distant=false, bool includeJet16=false, bool shareActors=false)
    {
        if (ownId!=ownObject) { doorRequest=0; doorAt=default; }
        ownId=ownObject;
        for(int i=0;i<512;i++)
        {
            if (SimConnect_GetNextDispatch(handle,out var packet,out uint size)<0 || packet==0) break;
            if (size>=12) Dispatch(packet,size,now);
        }
        if (verifyAfter.Count!=0)
            foreach(var (id,after) in verifyAfter.Where(p=>now>=p.Value).ToArray())
            {
                verifyAfter.Remove(id);
                if (id==ownId || !replicas.IsActor(id)) continue;
                uint test=++request;
                if (SimConnect_RequestDataOnSimObject(handle,test,6,id,1,0,0,0,0)<0)
                    replicas.RejectActor(id);
                else freezeChecks[test]=(id,now.AddSeconds(2));
            }
        if (freezeChecks.Count!=0)
            foreach(var pair in freezeChecks.Where(p=>now>=p.Value.Deadline).ToArray())
            {
                freezeChecks.Remove(pair.Key);
                replicas.RejectActor(pair.Value.Id);
            }
        if (now>=nextMove)
        {
            nextMove=now.AddMilliseconds(100);
            replicas.Update(GroundServices.DistinctVehicles(targets,nearby),now);
        }
        else replicas.Animate(now);
        if (source==null) return null;
        // No scan was requested while disconnected. On rejoin wait for a new
        // scan instead of publishing an empty stand before MSFS can reply.
        if (now-lastExchange>=TimeSpan.FromSeconds(1.5))
        {
            local.Clear(); scan=0; scanComplete=false; nextScan=default;
            lastComplete=now;
        }
        lastExchange=now;
        var state=gsx.Current;
        var origin=new Position(source.Latitude,source.Longitude,source.AltitudeFeet);
        apron.Update(handle,ref request,origin,state.Airport,now);
        var code=apron.Code(origin);
        if (code!=airport)
        {
            airport=code; nextGate=jetwayAt=default; jetways.Clear();jetReceiver.Reset();
            demands.Clear();
        }
        if (now>=nextGate && airport.Length==4)
        {
            nextGate=now.AddSeconds(2);
            SimConnect_RequestJetwayData(handle,airport,0,0);
        }
        bool close=shareActors && source.GroundSpeedKnots<1.5;
        if (now>=nextSystems)
        {
            nextSystems=now.AddMilliseconds(500);
            SimConnect_RequestDataOnSimObject(handle,3,3,0,1,0,0,0,0);
            SimConnect_RequestDataOnSimObject(handle,4,4,0,1,0,0,0,0);
            if (close && doorSupport && ownId is >0)
                SimConnect_RequestDataOnSimObject(handle,doorRequest=++request,10,0,1,0,0,0,0);
        }
        if (!scanComplete && now<nextScan) return null;
        // No matches produces no data packet on some versions of SimConnect.
        bool complete=scanComplete && now-scanAt<TimeSpan.FromSeconds(1.5);
        if (complete)
        {
            lastComplete=now;
            if (!replicas.Waiting) nearby=local.Values.Where(o=>!replicas.Owns(o.Id)).ToArray();
        }
        else if(now-lastComplete>=TimeSpan.FromSeconds(2)) nearby=[];
        var objects=complete ? GroundServices.Capture(origin,nearby,replicas.Owns,includeJet16) : [];
        // An older sim may reject a variable in the extended definition
        // asynchronously. Retry with the baseline scan before retiring vehicles.
        if (detailedScan && scan!=0 && !complete && now>=nextScan) retryDetails=now.AddSeconds(15);
        bool detailed=close && actorSupport && now>=retryDetails;
        var actors=complete && detailedScan && detailed ? GroundActor.Capture(origin,nearby,replicas.Owns) : [];
        // A single missed scan is not an authoritative empty stand. MSFS also
        // returns no packet for a genuinely empty area, so bound this wait.
        bool skip=replicas.Waiting || !complete && now-lastComplete<TimeSpan.FromSeconds(2);
        // A completed scan is consumed once. The idle tick that schedules its
        // successor is not another failed scan of the same request.
        local.Clear(); scanComplete=false; scan=0;
        if (now>=nextScan)
        {
            nextScan=now.AddMilliseconds(distant?750:275);
            scanAt=now; scan=++request;
            detailedScan=detailed;
            // Some GSX objects are not in the GROUND category. At nearby stands
            // scan ALL types, still accepting only known FSDT vehicles and actors.
            if (detailed && SimConnect_RequestDataOnSimObjectType(handle,scan,5,150,1)<0)
            {
                retryDetails=now.AddSeconds(15);
                detailedScan=false;
            }
            if (!detailedScan && SimConnect_RequestDataOnSimObjectType(handle,scan,1,150,5)<0)
                throw new IOException("Ground scan failed");
        }
        if (skip) return null;
        var flags=state.Services;
        if (now-systemAt<TimeSpan.FromSeconds(1.5)) flags|=systemFlags;
        flags=MergeCargo(flags,now-cargoAt<TimeSpan.FromSeconds(1.5) ? cargoFlags : GroundFlags.None);
        var jets=now-jetwayAt<TimeSpan.FromSeconds(3)
            ? GroundJetways.Capture(origin,jetways,ownId,ref flags) : [];
        bool parked=flags.HasFlag(GroundFlags.Parked);
        var spot=(state.Spot!=null ? origin.DistanceNm(state.Spot)*1852<75 : parked) ? state.Stand : "";
        var native=source.GroundSpeedKnots<1.5 && (parked || jets.Length!=0) ? apron.At(airport,origin,source.HeadingDegrees) : null;
        var place=ApronAirport.Describe(flags,spot,native,jets.Length!=0,source.GroundSpeedKnots);
        var doors=close ? ApronDoors.Read(now-doorAt<TimeSpan.FromSeconds(1.5) ? doorPoints : [],
            jets.Length>0 ? jetways : [],ownId) : null;
        return new(source.Sequence,objects,place.Flags,jets,place.Label)
            {Airport=jets.Length>0 ? airport : null,Actors=actors.Length>0 ? actors : null,Doors=doors};
    }

    private static GroundPosition Initial(GroundTarget target) => new()
    {
        Latitude=target.Point.Latitude,Longitude=target.Point.Longitude,Altitude=target.Point.AltitudeFeet,
        Heading=target.Heading,OnGround=1
    };

    uint IGroundRenderer.Create(GroundTarget target)
    {
        if (!target.Point.IsValid) return 0;
        if (target.Actor is {} a)
        {
            if (!actorSupport || !a.Valid || a.I!=target.Number || a.M!=target.Model) return 0;
        }
        else if (GroundItem.Classify(target.Model)==null) return 0;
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
        if (target.Actor is {} actor)
        {
            // VELOCITY BODY Y drives GSX passenger animation, but an unfrozen
            // object actually moves vertically. Require positive readback first.
            if (!replicas.IsActor(id) || !groundFeet.TryGetValue(id,out var ground)) return;
            if (actor.Z>3) { pose.Altitude=ground+actor.Z/30.48; pose.OnGround=0; }
            if (SetGroundPosition(handle,2,id,0,1,56,ref pose)<0) return;
            var channel=GroundActor.Channel(actor.M);
            if (channel!=ApronChannel.None)
            {
                double sample=actor.A;
                SimConnect_SetDataOnSimObject(handle,6u+(uint)channel,id,0,1,8,ref sample);
            }
        }
        else SetGroundPosition(handle,2,id,0,1,56,ref pose);
    }

    void IGroundRenderer.Remove(uint id)
    {
        groundFeet.Remove(id);
        verifyAfter.Remove(id);
        if (id!=0 && id!=ownId && replicas.Owns(id)) SimConnect_AIRemoveObject(handle,id,++request);
    }

    public void Dispose()
    {
        if (handle==0) return;
        try { lab.Dispose(); replicas.Clear(); }
        finally { stopCatalog.Cancel();stopCatalog.Dispose();gsx.Dispose();SimConnect_Close(handle);handle=0; }
    }
}
