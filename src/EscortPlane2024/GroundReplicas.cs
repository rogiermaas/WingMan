namespace EscortPlane2024;

internal interface IGroundRenderer
{
    uint Create(GroundTarget target);
    void Move(uint id, GroundTarget target);
    void Remove(uint id);
}

// Only simulator-assigned IDs from our private connection may be moved/deleted.
// Keep pending removals excluded from the scanner until MSFS acknowledges them.
internal sealed class GroundReplicas(IGroundRenderer renderer, Func<string,string?>? fallback=null)
{
    private sealed record Pending(GroundTarget Target, DateTimeOffset Sent);
    private readonly Dictionary<uint,Pending> waiting = [];
    private readonly Dictionary<uint,GroundTarget> visible = [];
    private readonly Dictionary<uint,DateTimeOffset> moveAfter=[];
    private readonly Dictionary<uint,VehicleMotion> motion=[];
    private readonly HashSet<uint> removing = [];
    private readonly HashSet<string> unavailable = [];
    private Dictionary<(string,uint),GroundTarget> wanted = [];
    internal int Count => visible.Count;
    internal int DrawnFor(string id)=>visible.Values.Count(t=>t.Pilot==id);
    internal int Unavailable => unavailable.Count;
    internal bool Owns(uint id) => visible.ContainsKey(id) || removing.Contains(id);
    internal bool Waiting => waiting.Count != 0;
    internal bool IsActor(uint id) => visible.GetValueOrDefault(id)?.Actor!=null;
    internal void RejectActor(uint id)
    {
        if (!IsActor(id)) return;
        unavailable.Add(visible[id].Model);
        Delete(id);
    }

    internal void Created(uint request, uint id)
    {
        if (!waiting.Remove(request,out var entry) || id is 0 or uint.MaxValue || Owns(id)) return;
        var t=entry.Target;
        if (wanted.TryGetValue((t.Pilot,t.Number),out var current) && current.Model==t.Model)
        {
            visible[id]=t;
            if (t.Actor==null) motion[id]=new(t);
        }
        else Delete(id);
    }
    internal void Failed(uint request)
    {
        if (waiting.Remove(request,out var entry)) unavailable.Add(entry.Target.Model);
    }
    internal void Removed(uint id)
    {
        motion.Remove(id);
        moveAfter.Remove(id);
        removing.Remove(id);
        visible.Remove(id);
    }
    private void Delete(uint id)
    {
        motion.Remove(id);
        moveAfter.Remove(id);
        visible.Remove(id);
        if (removing.Add(id)) renderer.Remove(id);
    }

    internal void Update(IEnumerable<GroundTarget> targets,DateTimeOffset now)
    {
        // Close the private connection rather than lose track of an unacknowledged spawn.
        if (waiting.Values.Any(p=>now-p.Sent>TimeSpan.FromSeconds(4)) || removing.Count>96)
            throw new IOException("Ground object acknowledgement timed out");
        wanted=[];
        foreach (var target in targets)
        {
            var t=target;
            if (unavailable.Contains(t.Model))
            {
                if (fallback?.Invoke(t.Model) is not {} other || unavailable.Contains(other)) continue;
                t=t with { Model=other };
            }
            wanted.TryAdd((t.Pilot,t.Number),t);
            if(wanted.Count==48) break;
        }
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
            if (target.Held) { motion.Remove(id); continue; }
            if (target.Actor==null)
            {
                if (!motion.TryGetValue(id,out var path)) motion[id]=path=new(target);
                path.Add(target);
            }
        }
        int burst=0;
        foreach (var (key,target) in wanted)
        {
            if (target.Held || existing.Contains(key)) continue;
            if (waiting.Count>=4 || ++burst>2) break;
            uint request=renderer.Create(target);
            if (request!=0) waiting.Add(request,new(target,now));
            else unavailable.Add(target.Model);
        }
        Animate(now);
    }

    // Animate already selected objects without redoing selection, scans or network work.
    internal void Animate(DateTimeOffset now)
    {
        foreach (var (id,old) in visible)
        {
            if (now<moveAfter.GetValueOrDefault(id) || !wanted.TryGetValue((old.Pilot,old.Number),out var t)
                || t.Held || t.Model!=old.Model) continue;
            int interval=t.MoveInterval;
            if (t.Actor==null)
            {
                if (!motion.TryGetValue(id,out var path)) continue;
                if (t.SampleAt!=default) t=path.At(now);
                if (ReferenceEquals(old,t)) continue;
                interval=interval<=200 ? 50 : 150;
                if (old.Point.DistanceNm(t.Point)*1852<.025 &&
                    Math.Abs(FormationGeometry.Angle(t.Heading-old.Heading))<.2) continue;
            }
            else if (t.MoveInterval<=100 && old.Point.DistanceNm(t.Point)*1852 is > .15 and < 12)
            {
                var (north,east)=FormationGeometry.Displacement(old.Point,t.Point);
                t=t with { Point=FormationGeometry.Offset(old.Point,north*.55,east*.55),
                    Heading=FormationGeometry.Normalize(old.Heading+FormationGeometry.Angle(t.Heading-old.Heading)*.55) };
            }
            renderer.Move(id,t);
            moveAfter[id]=now.AddMilliseconds(interval-10);
            visible[id]=t;
        }
    }

    internal void Clear()
    {
        wanted.Clear();
        foreach (uint id in visible.Keys.ToArray()) Delete(id);
    }
}

// Each replica has a short history in world coordinates. Use the source timestamps,
// never the variable receive/render intervals, and never predict beyond a stop.
internal sealed class VehicleMotion(GroundTarget initial)
{
    private readonly List<GroundTarget> samples=new(6){initial};
    private static readonly TimeSpan Delay=TimeSpan.FromMilliseconds(460);
    internal void Add(GroundTarget sample)
    {
        var last=samples[^1];
        if (sample.SampleAt<=last.SampleAt) return;
        var gap=(sample.SampleAt-last.SampleAt).TotalSeconds;
        double metres=last.Point.DistanceNm(sample.Point)*1852;
        if (gap>2 || metres>Math.Min(24,2+30*gap))
            samples.Clear();
        else if (gap>.75)
        {
            // Idle scenes send only a heartbeat. Don't stretch the first movement
            // over the entire parked interval.
            samples.Clear();
            samples.Add(last with {SampleAt=sample.SampleAt.AddMilliseconds(-320)});
        }
        if (samples.Count==6) samples.RemoveAt(0);
        samples.Add(sample);
    }
    internal GroundTarget At(DateTimeOffset now)
    {
        var time=now-Delay;
        while (samples.Count>1 && samples[1].SampleAt<=time) samples.RemoveAt(0);
        var a=samples[0];
        if (samples.Count==1 || time<=a.SampleAt) return a;
        var b=samples[1];
        if (a.Point==b.Point && a.Heading==b.Heading) return b;
        var fraction=(time-a.SampleAt).TotalSeconds/(b.SampleAt-a.SampleAt).TotalSeconds;
        var (north,east)=FormationGeometry.Displacement(a.Point,b.Point);
        return b with {Point=FormationGeometry.Offset(a.Point,north*fraction,east*fraction),
            Heading=FormationGeometry.Normalize(a.Heading+FormationGeometry.Angle(b.Heading-a.Heading)*fraction)};
    }
}
