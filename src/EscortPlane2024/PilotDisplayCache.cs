namespace EscortPlane2024;

// Display only. Never return retained positions to RelayTracks, the estimator or the autopilot.
internal sealed class PilotDisplayCache
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);
    internal sealed record Snapshot(RelayMember Pilot, RelayTelemetry Data, DateTimeOffset At)
    {
        internal Position Point => new(Data.Latitude, Data.Longitude, Data.AltitudeFeet);
    }

    private readonly Dictionary<string, Snapshot> fixes = [];
    private readonly Dictionary<string, GroundScene> scenes = [];
    private readonly Dictionary<string, (RelayMember Pilot, DateTimeOffset At)> departed = [];
    internal IEnumerable<GroundScene> Scenes => scenes.Values;
    internal int SceneCount => scenes.Count;
    internal GroundScene? Scene(string id) => scenes.GetValueOrDefault(id);
    internal Snapshot? Last(string id) => fixes.GetValueOrDefault(id);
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
        departed.Values.Where(d => now-d.At < Lifetime).Select(d => d.Pilot with { Online=false, Lead="" });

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
            if (now-item.At>=Lifetime) departed.Remove(id);
        foreach (var (id,fix) in fixes.ToArray())
            if (now-fix.At>=Lifetime) { fixes.Remove(id); scenes.Remove(id); }
        foreach (var (id,scene) in scenes.ToArray())
        {
            double range=fixes[id].Pilot.GroundDeltas ? GroundServices.RangeNm : GroundServices.LegacyRangeNm;
            if (now-scene.At>=Lifetime || own!=null && (own.DistanceNm(scene.Origin)>range ||
                own.DistanceNm(fixes[id].Point)>range)) scenes.Remove(id);
        }
    }
}
