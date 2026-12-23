namespace EscortPlane2024;

// The outer ring prepares the live scene. Only aircraft that crossed the
// inner ring can produce SimObjects. Hysteresis prevents churn at the edge.
internal sealed class GroundVisibility
{
    private readonly HashSet<string> visible=[];
    private readonly HashSet<(string,uint)> selected=[];
    internal void Clear() {visible.Clear();selected.Clear();}

    internal IEnumerable<GroundTarget> Targets(IEnumerable<GroundScene> scenes,Position own,Func<GroundScene,bool> held)
    {
        var active=new HashSet<string>();
        var candidates=new List<(double Distance,bool Held,GroundTarget[] Targets)>();
        foreach(var scene in scenes)
        {
            double nm=own.DistanceNm(scene.Origin);
            bool frozen=held(scene);
            if (nm*1852<=20 || nm>GroundServices.DespawnNm ||
                (!visible.Contains(scene.Pilot) && (frozen || nm>GroundServices.SpawnNm))) continue;
            active.Add(scene.Pilot);
            int interval=nm>1.5 ? 500 : nm>.5 ? 200 : 100;
            var targets=GroundServices.Targets(scene,frozen)
                .Where(o=>own.DistanceNm(o.Point)*1852>12)
                .Select(o=>o with {MoveInterval=interval})
                .OrderByDescending(o=>selected.Contains((o.Pilot,o.Number)))
                .ThenBy(o=>scene.Origin.DistanceNm(o.Point)).ToArray();
            if (targets.Length!=0) candidates.Add((nm,frozen,targets));
        }
        visible.IntersectWith(active);
        visible.UnionWith(active);
        selected.Clear();
        // Share the object budget between stands. Parked vehicles close to
        // their aircraft take priority over distant / unassigned vehicles.
        var order=candidates.OrderBy(c=>c.Held).ThenBy(c=>c.Distance).ToArray();
        for(int i=0;i<44;i++)
        {
            bool any=false;
            foreach(var c in order)
                if(i<c.Targets.Length)
                {
                    any=true;
                    var target=c.Targets[i];
                    if(selected.Count<48)selected.Add((target.Pilot,target.Number));
                    yield return target;
                }
            if(!any) yield break;
        }
    }
}
