using System.Text.Json;

namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private bool groundEnabled,groundDeltas,supportsApronTrace;
    private readonly ApronTrace apronTrace=new();
    private bool TraceApron => devMode && supportsParts && supportsApronTrace && relay.Connected && devReport.Stream!=null;
    private (string Connection,bool Stand,int Operations,int? Cargo)? previousGroundEvidence;
    private DateTimeOffset nextGroundEvidence;
    private readonly GroundVisibility groundVisibility=new();
    private GroundFrame? fullGround;
    private DateTimeOffset nextFullGround;
    private DateTimeOffset nextGroundReport;
    private bool groundVisuals = UserPreferences.Get("GroundVisuals")!="0";
    private GroundSimulator? groundSimulator;
    private RelayTelemetry? groundSample;
    private GroundFrame? lastGround;
    private DateTimeOffset retryGround,nextGroundRefresh;
    private long lastGroundSequence;
    private GsxInstallation? gsxInstallation;
    private GsxMonitor.Reading gsxReading = new("checking");
    private bool checkingGsx;
    private bool? checkedWithSim;
    private DateTimeOffset nextGsxCheck;

    // Run after every launch (including update restarts) and again when MSFS
    // connects. Only a nearby sharing pilot needs a continuous subscription.
    private async Task CheckGsx(DateTimeOffset now, bool requested=false)
    {
        bool connected=sim.Connected && !reconnectingToSim;
        if (checkingGsx || closing || Program.DemoMode ||
            checkedWithSim==connected && (!requested || now<nextGsxCheck)) return;
        checkingGsx=true;
        checkedWithSim=connected;
        nextGsxCheck=now.AddSeconds(10);
        gsxReading=new("checking");
        var token=runtimeCancellation.Token;
        try
        {
            gsxInstallation=await Task.Run(GsxInstallation.Inspect,token);
            if (token.IsCancellationRequested) return;
            if (!connected) gsxReading=new("noSim");
            else if (groundSimulator!=null) gsxReading=groundSimulator.GsxReading;
            else if (!gsxInstallation.Running) gsxReading=new(gsxInstallation.Engine ? "stopped" : "notFound");
            else gsxReading=await Task.Run(()=>GsxMonitor.Read(token),token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            gsxReading=new("incomplete");
            log.Write("gsx_check_failed",new {error=ex.GetType().Name});
        }
        finally { checkingGsx=false; }
    }

    private object GsxDiagnostics()
    {
        var reading=sim.Connected && !reconnectingToSim ? groundSimulator?.GsxReading ?? gsxReading : new("noSim");
        return new {reading.State, reading.Milliseconds, linked=gsxInstallation?.Linked, models=gsxInstallation?.Models,
            rejected=groundSimulator?.Unavailable ?? 0};
    }

    private bool OnApron(DateTimeOffset now) =>
        groundEnabled && !Program.DemoMode && sim.Connected && followable.Checked && (!relay.Connected || confirmedShare) &&
        !sim.Paused && !reconnectingToSim &&
        sim.Own is { GroundSpeedKnots: >=0 and <=45, Position.IsValid:true } own &&
        sim.Flight is { OnGround:1,SimRate:1 } f && (now-own.ReceivedAt).TotalSeconds<2 &&
        (now-f.ReceivedAt).TotalSeconds<2;

    private bool LocalGround(DateTimeOffset now) =>
        OnApron(now) && relay.Connected && relay.ClockReady && confirmedShare &&
        GroundServices.Eligible(groundSample,lastPublished,now);

    private bool NearbyGround(string id, DateTimeOffset now)
    {
        if (id==networkOptions.Id || members.GetValueOrDefault(id) is not {GroundSync:true,Share:true,Online:true} ||
            relayTracks.Get(id) is not {} track || !GroundServices.Eligible(track.Telemetry,track.At,now)) return false;
        var t=track.Telemetry;
        double limit=groundDeltas && members[id].GroundDeltas ? GroundServices.RangeNm : GroundServices.LegacyRangeNm;
        return sim.Own!.Position.DistanceNm(new(t.Latitude,t.Longitude,t.AltitudeFeet))<=limit;
    }

    private void ReceiveGround(JsonElement message,DateTimeOffset now)
    {
        bool trace=TraceApron;
        if(trace) {apronTrace.Received++;apronTrace.Rejected++;}
        if (!LocalGround(now)) return;
        try
        {
            string? id=message.GetProperty("id").GetString();
            if (id==null || !NearbyGround(id,now)) return;
            var at=DateTimeOffset.FromUnixTimeMilliseconds((long)(message.GetProperty("serverTimeMs").GetInt64()-relay.ServerOffsetMs));
            if ((now-at).TotalMilliseconds is < -250 or > 1500) return;
            var frame=message.GetProperty("ground").Deserialize<GroundFrame>(RelayClient.Json);
            if (frame==null) return;
            var t=relayTracks.Get(id)!.Telemetry;
            Position origin=new(message.GetProperty("latitude").GetDouble(),message.GetProperty("longitude").GetDouble(),t.AltitudeFeet);
            if (!origin.IsValid || origin.DistanceNm(sim.Own!.Position)>GroundServices.RangeNm) return;
            if (pilotDisplay.Store(new(id,origin,at,frame)) && trace) apronTrace.Rejected--;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or JsonException or InvalidOperationException or
            FormatException or ArgumentOutOfRangeException) { }
    }

    private void TickGround(DateTimeOffset now)
    {
        if (checkedWithSim != (sim.Connected && !reconnectingToSim)) _=CheckGsx(now);
        // A missing discovery pulse is not evidence that the other aircraft took off.
        // Keep existing replicas stationary. Only a fresh pair may exchange new data.
        pilotDisplay.Prune(now,sim.Own?.Position);
        bool exchange=false, compact=groundDeltas, distant=true, includeJet16=true, shareActors=false;
        if (LocalGround(now))
        {
            foreach(var track in relayTracks.All)
            {
                if (!NearbyGround(track.Id,now)) continue;
                exchange=true;
                includeJet16 &= GroundItem.SupportsJet16(members[track.Id].ClientVersion);
                compact &= members[track.Id].GroundDeltas;
                var t=track.Telemetry;
                if (sim.Own!.Position.DistanceNm(new(t.Latitude,t.Longitude,t.AltitudeFeet))<=GroundServices.DespawnNm)
                    distant=false;
                if (t.GroundSpeedKnots<1.5 && sim.Own.Position.DistanceNm(new(t.Latitude,t.Longitude,t.AltitudeFeet))<=.35 &&
                    GroundItem.SupportsJet16(members[track.Id].ClientVersion)) shareActors=true;
                if (!compact && !distant && !includeJet16 && shareActors) break;
            }
        }
        if (!OnApron(now) || !exchange && pilotDisplay.SceneCount==0)
        {
            if (groundSimulator!=null || pilotDisplay.SceneCount>0) ResetGround();
            return;
        }
        if (now<retryGround) return;
        try
        {
            var own=sim.Own!.Position;
            groundSimulator??=new(gsxInstallation?.VehicleDirectory);
            var models=groundVisuals && !observeOnly ?
                groundVisibility.Targets(pilotDisplay.Scenes,own,s=>GroundHeld(s,now)) : Enumerable.Empty<GroundTarget>();
            var frame=groundSimulator.Step(exchange ? groundSample : null,sim.OwnObjectId,now,models,distant,includeJet16,shareActors);
            groundSimulator.UpdateJetways(pilotDisplay,own,now,
                devMode && groundVisuals && !observeOnly && sim.Own.GroundSpeedKnots<.35,
                scene=>GroundHeld(scene,now),status=>log.Write("jetway_trial",new {status}));
            if (TraceApron && apronTrace.Due(now))
                devReport.Observe(now,14,groundSimulator.Trace(apronTrace,now,lastGround,
                    pilotDisplay.Scenes.Where(s=>!GroundHeld(s,now)),exchange,relay.Backlogged));
            if (devMode && now>=nextGroundEvidence)
            {
                var evidence=groundSimulator.Evidence(now);
                if (previousGroundEvidence!=evidence)
                {
                    nextGroundEvidence=now.AddSeconds(1);
                    previousGroundEvidence=evidence;
                    log.Write("ground_sources",new {evidence.Connection,evidence.Stand,evidence.Operations,
                        evidence.Cargo, vehicles=frame?.Items.Length, jets=frame?.Jets.Length});
                }
            }
            if(devMode && now>=nextGroundReport)
            {
                nextGroundReport=now.AddSeconds(30);
                log.Write("ground_scene",new {preparing=distant,exchange,gsx=groundSimulator.GsxReading.State,
                    localVehicles=(frame??lastGround)?.Items.Length, localJets=(frame??lastGround)?.Jets.Length,
                    peers=pilotDisplay.SceneCount, reported=pilotDisplay.Scenes.Sum(s=>s.Frame.Items.Length),
                    jetways=pilotDisplay.Scenes.Sum(s=>s.Frame.Jets.Length),
                    localActors=(frame??lastGround)?.Actors?.Length??0,actors=pilotDisplay.Scenes.Sum(s=>s.Frame.Actors?.Length??0),
                    localDoors=(frame??lastGround)?.Doors?.Length/ApronDoors.Width??0,
                    remoteDoors=pilotDisplay.Scenes.Sum(s=>(s.Frame.Doors?.Length??0)/ApronDoors.Width),
                    drawn=groundSimulator.Drawn,rejected=groundSimulator.Unavailable,compact});
            }
            if (frame==null || frame.Sequence<=lastGroundSequence) return;
            if (relay.Backlogged || !frame.Valid) {if (TraceApron) apronTrace.Missed++;return;}
            if (now<nextGroundRefresh && lastGround!=null && lastGround.Airport==frame.Airport && lastGround.Services==frame.Services && lastGround.Stand==frame.Stand &&
                lastGround.Items.SequenceEqual(frame.Items) && lastGround.Jets.SequenceEqual(frame.Jets) &&
                (lastGround.Actors??[]).SequenceEqual(frame.Actors??[]) &&
                (lastGround.Doors??[]).SequenceEqual(frame.Doors??[])) return;
            var send=compact && fullGround!=null && now<nextFullGround ? frame.Compress(fullGround) : frame;
            if (relay.SendGround(send,out bool included))
            {
                if (send.Basis==0) { fullGround=frame; nextFullGround=now.AddSeconds(2); }
                lastGround=included ? frame : frame with {Actors=null};
                if (TraceApron && send.Jets.Length>0) apronTrace.WithJetway++;
                lastGroundSequence=frame.Sequence;
                nextGroundRefresh=now.AddSeconds(1.25);
            }
            else if (TraceApron) apronTrace.Missed++;
        }
        catch(Exception ex)
        {
            log.Write("ground_unavailable",new {error=ex.GetType().Name});
            ResetGround();
            retryGround=now.AddSeconds(15);
        }
    }

    private void ResetGroundPublish()
    {
        fullGround=lastGround=null; lastGroundSequence=0; groundSample=null; nextGroundRefresh=default;
    }

    private void ResetGround()
    {
        pilotDisplay.ClearScenes(); ResetGroundPublish();
        groundVisibility.Clear();
        previousGroundEvidence=null;apronTrace.Clear();
        if (groundSimulator!=null) gsxReading=groundSimulator.GsxReading;
        groundSimulator?.Dispose();
        groundSimulator=null;
    }

    private bool GroundHeld(GroundScene scene,DateTimeOffset now) =>
        !relay.Connected || !relay.ClockReady || (now-scene.At).TotalSeconds>3 ||
        relayTracks.Get(scene.Pilot) is not {} track || (now-track.At).TotalSeconds>2;

    private object? GroundDisplay(string? id,DateTimeOffset now)
    {
        if (id==null || pilotDisplay.Scene(id) is not {} scene || pilotDisplay.Last(id) is not {} fix) return null;
        var f=scene.Frame;
        bool held=GroundHeld(scene,now);
        var localGate=held ? null : groundSimulator?.DisplayGate(scene,fix.Data);
        return new
        {
            flags=(int)(localGate==null ? f.Services : f.Services|GroundFlags.Gate),
            Stand=localGate?.Label??f.Stand,
            drawn=groundSimulator?.DrawnFor(id)??0,
            distant=sim.Own is {} own && own.Position.DistanceNm(scene.Origin)>GroundServices.SpawnNm,
            doors=ApronDoors.Display(f.Doors),
            jets=f.Jets.Select(j=>new {j.X,j.Y,j.Stage,j.Door,local=groundSimulator?.JetwayStatus(scene,j,now)}),
            held, speed=fix.Data.GroundSpeedKnots, heading=fix.Data.HeadingDegrees,
            objects=f.Items.Where(o=>o.Kind!="Towbar").Select(o=>new {o.Kind,o.X,o.Y,o.H})
                .Concat((f.Actors??[]).Select(a=>new {Kind=GroundActor.Kind(a.M),a.X,a.Y,a.H}))
        };
    }
}
