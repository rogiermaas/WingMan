using System.Text.Json;

namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private bool groundEnabled;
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
        return sim.Own!.Position.DistanceNm(new(t.Latitude,t.Longitude,t.AltitudeFeet))<=GroundServices.RangeNm;
    }

    private void ReceiveGround(JsonElement message,DateTimeOffset now)
    {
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
            pilotDisplay.Store(new(id,origin,at,frame));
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
        bool exchange=LocalGround(now) && relayTracks.All.Any(track=>NearbyGround(track.Id,now));
        if (!OnApron(now) || !exchange && pilotDisplay.SceneCount==0)
        {
            if (groundSimulator!=null || pilotDisplay.SceneCount>0) ResetGround();
            return;
        }
        if (now<retryGround) return;
        try
        {
            var own=sim.Own!.Position;
            var models=groundVisuals && !observeOnly ?
                pilotDisplay.Scenes.Where(s=>s.Origin.DistanceNm(own)*1852>20)
                    .OrderBy(s=>GroundHeld(s,now)).ThenBy(s=>s.Origin.DistanceNm(own))
                    .SelectMany(s=>GroundServices.Targets(s,GroundHeld(s,now)))
                    .Where(t=>t.Point.DistanceNm(own)*1852>12) : Enumerable.Empty<GroundTarget>();
            groundSimulator??=new();
            var frame=groundSimulator.Step(exchange ? groundSample : null,sim.OwnObjectId,now,models);
            if (frame==null || frame.Sequence<=lastGroundSequence || relay.Backlogged || !frame.Valid) return;
            if (now<nextGroundRefresh && lastGround!=null && lastGround.Services==frame.Services && lastGround.Stand==frame.Stand &&
                lastGround.Items.SequenceEqual(frame.Items) && lastGround.Jets.SequenceEqual(frame.Jets)) return;
            if (relay.Send(new {type="ground",ground=frame}))
            {
                lastGround=frame;
                lastGroundSequence=frame.Sequence;
                nextGroundRefresh=now.AddSeconds(1.25);
            }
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
        lastGround=null; lastGroundSequence=0; groundSample=null; nextGroundRefresh=default;
    }

    private void ResetGround()
    {
        pilotDisplay.ClearScenes(); ResetGroundPublish();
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
        return new
        {
            flags=(int)f.Services, f.Stand, f.Jets,
            held=GroundHeld(scene,now), speed=fix.Data.GroundSpeedKnots, heading=fix.Data.HeadingDegrees,
            objects=f.Items.Where(o=>o.Kind!="Towbar").Select(o=>new {o.Kind,o.X,o.Y,o.H})
        };
    }
}
