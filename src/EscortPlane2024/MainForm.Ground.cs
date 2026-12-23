using System.Text.Json;

namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private bool groundEnabled;
    private bool groundVisuals = UserPreferences.Get("GroundVisuals")!="0";
    private GroundSimulator? groundSimulator;
    private RelayTelemetry? groundSample;
    private readonly Dictionary<string,GroundScene> groundScenes=[];
    private GroundFrame? lastGround;
    private DateTimeOffset retryGround,nextGroundRefresh;
    private long lastGroundSequence;

    private bool LocalGround(DateTimeOffset now) =>
        groundEnabled && !Program.DemoMode && relay.Connected && relay.ClockReady && sim.Connected &&
        followable.Checked && confirmedShare && !sim.Paused && !reconnectingToSim &&
        sim.Own is { GroundSpeedKnots: >=0 and <=45, Position.IsValid:true } own &&
        sim.Flight is { OnGround:1,SimRate:1 } f && (now-own.ReceivedAt).TotalSeconds<1.5 &&
        (now-f.ReceivedAt).TotalSeconds<1.5 && GroundServices.Eligible(groundSample,lastPublished,now);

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
            if (frame is not {Valid:true} || groundScenes.TryGetValue(id,out var old) && old.At>=at) return;
            var t=relayTracks.Get(id)!.Telemetry;
            Position origin=new(message.GetProperty("latitude").GetDouble(),message.GetProperty("longitude").GetDouble(),t.AltitudeFeet);
            if (!origin.IsValid || origin.DistanceNm(new(t.Latitude,t.Longitude,t.AltitudeFeet))*1852>75 ||
                origin.DistanceNm(sim.Own!.Position)>GroundServices.RangeNm) return;
            groundScenes[id]=new(id,origin,at,frame);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or JsonException or InvalidOperationException or
            FormatException or ArgumentOutOfRangeException) { }
    }

    private void TickGround(DateTimeOffset now)
    {
        if (!LocalGround(now) || !relayTracks.All.Any(track=>NearbyGround(track.Id,now)))
        {
            if (groundSimulator!=null || groundScenes.Count>0) ResetGround();
            return;
        }
        foreach(var (id,scene) in groundScenes.ToArray())
            if (!NearbyGround(id,now) || (now-scene.At).TotalSeconds>3) groundScenes.Remove(id);
        if (now<retryGround) return;
        try
        {
            var own=sim.Own!.Position;
            var models=groundVisuals && !observeOnly ?
                groundScenes.Values.Where(s=>s.Origin.DistanceNm(own)*1852>20)
                    .OrderBy(s=>s.Origin.DistanceNm(own)).SelectMany(GroundServices.Targets)
                    .Where(t=>t.Point.DistanceNm(own)*1852>12) : Enumerable.Empty<GroundTarget>();
            groundSimulator??=new();
            var frame=groundSimulator.Step(groundSample!,sim.OwnObjectId,now,models);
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

    private void ResetGround()
    {
        groundScenes.Clear(); lastGround=null; lastGroundSequence=0; groundSample=null;
        groundSimulator?.Dispose();
        groundSimulator=null;
    }

    private object? GroundDisplay(string? id)
    {
        if (id==null || !groundScenes.TryGetValue(id,out var scene) || relayTracks.Get(id) is not {} track) return null;
        var f=scene.Frame;
        return new
        {
            flags=(int)f.Services, f.Stand, f.Jets,
            speed=track.Telemetry.GroundSpeedKnots, heading=track.Telemetry.HeadingDegrees,
            objects=f.Items.Where(o=>o.Kind!="Towbar").Select(o=>new {o.Kind,o.X,o.Y,o.H})
        };
    }
}
