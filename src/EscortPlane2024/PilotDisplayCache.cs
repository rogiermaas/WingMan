namespace EscortPlane2024;

// Display only. Never return retained positions to RelayTracks, the estimator or the autopilot.
internal sealed class PilotDisplayCache
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ParkedLifetime = TimeSpan.FromMinutes(2);
    internal sealed record Snapshot(RelayMember Pilot, RelayTelemetry Data, DateTimeOffset At)
    {
        internal Position Point => new(Data.Latitude, Data.Longitude, Data.AltitudeFeet);
        internal Position? Estimate(DateTimeOffset now)
        {
            double age=(now-At).TotalSeconds;
            if (Data.OnGround || Data.Paused || Data.SimRate!=1 || age is <=2 or >5 ||
                Data.GroundSpeedKnots is <=40 or >750 || Data.AboveGroundFeet is <500) return null;
            double track=Data.GroundTrackDegrees*Math.PI/180, nm=age*Data.GroundSpeedKnots/3600;
            var estimate=FormationGeometry.Offset(Point,nm*Math.Cos(track),nm*Math.Sin(track));
            return estimate.IsValid ? estimate : null;
        }
    }

    private readonly Dictionary<string, Snapshot> fixes = [];
    private readonly Dictionary<string, GroundScene> scenes = [];
    private readonly Dictionary<string, (RelayMember Pilot, DateTimeOffset At)> departed = [];
    internal IEnumerable<GroundScene> Scenes => scenes.Values;
    internal int SceneCount => scenes.Count;
    internal GroundScene? Scene(string id) => scenes.GetValueOrDefault(id);
    internal Snapshot? Last(string id) => fixes.GetValueOrDefault(id);
    internal TimeSpan Retention(string id) =>
        Last(id)?.Data is { OnGround:true, GroundSpeedKnots:<.35, Paused:false, SimRate:1 } &&
        Scene(id) is {} scene && (scene.Frame.Services & GroundFlags.Pushback)==0 &&
        (scene.Frame.Services & (GroundFlags.Gate|GroundFlags.Parked|GroundFlags.Jetway))!=0
        ? ParkedLifetime : Lifetime;
    internal void ClearScenes() => scenes.Clear();
    internal void Clear() { fixes.Clear(); scenes.Clear(); departed.Clear(); }
    internal void Forget(string id)
    {
        fixes.Remove(id);
        scenes.Remove(id);
        departed.Remove(id);
    }

    // A socket may reconnect with the same installation. A reused display name or
    // a different installation must never inherit the old pilot's aircraft.
    internal void Roster(IEnumerable<RelayMember> previous, IReadOnlyDictionary<string,RelayMember> current,
        DateTimeOffset now)
    {
        foreach (var m in previous)
            if (m.Online && current.GetValueOrDefault(m.Id)?.Online != true)
                departed.TryAdd(m.Id,(m,now));
        foreach (var m in current.Values)
        {
            if (m.Online) departed.Remove(m.Id);
            if (!m.Share || Last(m.Id) is {} prior && prior.Pilot.PilotId != m.PilotId)
                Forget(m.Id);
            else if (!m.GroundSync) scenes.Remove(m.Id);
        }
        Prune(now);
    }

    internal IEnumerable<RelayMember> Offline(DateTimeOffset now) =>
        departed.Values.Where(d => now-d.At < Retention(d.Pilot.Id)).Select(d => d.Pilot with { Online=false, Lead="" });

    internal void Remember(RelayMember pilot, RelayTelemetry data, DateTimeOffset at)
    {
        string id=pilot.Id;
        if (!pilot.Share || !pilot.Online) { Forget(id); return; }
        departed.Remove(id);
        var old=Last(id);
        var fix=new Snapshot(pilot,data,at);
        fixes[id]=fix;
        if (!pilot.GroundSync || !GroundServices.Eligible(data,at,at) || old?.Pilot.PilotId!=pilot.PilotId ||
            old!=null && !RelayClient.SameAircraft(old.Data,data) ||
            Scene(id) is {} scene && scene.Origin.DistanceNm(fix.Point)*1852>75)
            scenes.Remove(id);
    }

    internal bool Store(GroundScene scene)
    {
        if (scene.Frame.Basis!=0)
        {
            if (Scene(scene.Pilot) is not {} prior || scene.At-prior.At>TimeSpan.FromSeconds(3) ||
                scene.Frame.Expand(prior.Full) is not {} full) return false;
            scene=scene with {Frame=full,Full=prior.Full};
        }
        if (Last(scene.Pilot) is not {} fix || !fix.Pilot.GroundSync ||
            !GroundServices.Eligible(fix.Data,fix.At,scene.At) || !scene.Frame.Valid ||
            scene.Origin.DistanceNm(fix.Point)*1852>75 || Scene(scene.Pilot)?.At>=scene.At) return false;
        scenes[scene.Pilot]=scene;
        return true;
    }

    internal void Prune(DateTimeOffset now, Position? own=null)
    {
        foreach (var (id,item) in departed.ToArray())
            if (now-item.At>=Retention(id)) departed.Remove(id);
        foreach (var (id,fix) in fixes.ToArray())
            if (now-fix.At>=Retention(id)) { fixes.Remove(id); scenes.Remove(id); }
        foreach (var (id,scene) in scenes.ToArray())
        {
            double range=fixes[id].Pilot.GroundDeltas ? GroundServices.RangeNm : GroundServices.LegacyRangeNm;
            if (now-scene.At>=Retention(id) || own!=null && (own.DistanceNm(scene.Origin)>range ||
                own.DistanceNm(fixes[id].Point)>range)) scenes.Remove(id);
        }
    }
}
