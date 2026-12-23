namespace EscortPlane2024;

internal interface IGroundRenderer
{
    uint Create(GroundTarget target);
    void Move(uint id, GroundTarget target);
    void Remove(uint id);
}

// Only simulator-assigned IDs from our private connection may be moved/deleted.
// Keep pending removals excluded from the scanner until MSFS acknowledges them.
internal sealed class GroundReplicas(IGroundRenderer renderer)
{
    private sealed record Pending(GroundTarget Target, DateTimeOffset Sent);
    private readonly Dictionary<uint,Pending> waiting = [];
    private readonly Dictionary<uint,GroundTarget> visible = [];
    private readonly HashSet<uint> removing = [];
    private readonly HashSet<string> unavailable = [];
    private Dictionary<(string,uint),GroundTarget> wanted = [];
    internal int Count => visible.Count;
    internal int Unavailable => unavailable.Count;
    internal bool Owns(uint id) => visible.ContainsKey(id) || removing.Contains(id);
    internal bool Waiting => waiting.Count != 0;

    internal void Created(uint request, uint id)
    {
        if (!waiting.Remove(request,out var entry) || id is 0 or uint.MaxValue || Owns(id)) return;
        var t=entry.Target;
        if (wanted.TryGetValue((t.Pilot,t.Number),out var current) && current.Model==t.Model)
            visible[id]=t;
        else Delete(id);
    }
    internal void Failed(uint request)
    {
        if (waiting.Remove(request,out var entry)) unavailable.Add(entry.Target.Model);
    }
    internal void Removed(uint id)
    {
        removing.Remove(id);
        visible.Remove(id);
    }
    private void Delete(uint id)
    {
        visible.Remove(id);
        if (removing.Add(id)) renderer.Remove(id);
    }

    internal void Update(IEnumerable<GroundTarget> targets,DateTimeOffset now)
    {
        // Close the private connection rather than lose track of an unacknowledged spawn.
        if (waiting.Values.Any(p=>now-p.Sent>TimeSpan.FromSeconds(4)) || removing.Count>96)
            throw new IOException("Ground object acknowledgement timed out");
        wanted=targets.Where(t=>!unavailable.Contains(t.Model)).Take(48).ToDictionary(t=>(t.Pilot,t.Number));
        var existing=waiting.Values.Select(p=>(p.Target.Pilot,p.Target.Number)).ToHashSet();
        foreach (var (id,old) in visible.ToArray())
        {
            var key=(old.Pilot,old.Number);
            if (!wanted.TryGetValue(key,out var target) || target.Model!=old.Model)
            {
                Delete(id);
                continue;
            }
            existing.Add(key);
            if (target.Held) continue;
            var (north,east)=FormationGeometry.Displacement(old.Point,target.Point);
            double distance=old.Point.DistanceNm(target.Point)*1852;
            double turn=FormationGeometry.Angle(target.Heading-old.Heading);
            if (distance<.04 && Math.Abs(turn)<.5) continue;
            // Blend short movements at 10 Hz. Never drive through a long discontinuity.
            if (distance is > .1 and < 12)
                target=target with { Point=FormationGeometry.Offset(old.Point,north*.55,east*.55),
                    Heading=FormationGeometry.Normalize(old.Heading+turn*.55) };
            renderer.Move(id,target);
            visible[id]=target;
        }
        int burst=0;
        foreach (var (key,target) in wanted)
        {
            if (target.Held || existing.Contains(key)) continue;
            if (waiting.Count>=8 || ++burst>4) break;
            uint request=renderer.Create(target);
            if (request!=0) waiting.Add(request,new(target,now));
            else unavailable.Add(target.Model);
        }
    }

    internal void Clear()
    {
        wanted.Clear();
        foreach (uint id in visible.Keys.ToArray()) Delete(id);
    }
}
