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
                .Where(o=>own.DistanceNm(o.Point)*1852>12 && (o.Actor==null || nm<=.35))
                .Select(o=>o with {MoveInterval=interval})
                .OrderBy(o=>o.Actor==null && GroundItem.Classify(o.Model)=="Towbar")
                .ThenByDescending(o=>selected.Contains((o.Pilot,o.Number)))
                .ThenBy(o=>scene.Origin.DistanceNm(o.Point)).ToArray();
            if (targets.Length!=0) candidates.Add((nm,frozen,targets));
        }
        visible.IntersectWith(active);
        visible.UnionWith(active);
        selected.Clear();
        // Share the object budget between stands. Parked vehicles close to
        // their aircraft take priority over distant / unassigned vehicles.
        var order=candidates.OrderBy(c=>c.Held).ThenBy(c=>c.Distance).ToArray();
        // A fast boarding queue never evicts a previously supported vehicle.
        // Round-robin within each layer, enforcing the existing total budget.
        foreach(bool details in new[]{false,true})
        {
            var groups=order.Select(c=>c.Targets.Where(t=>(t.Actor!=null)==details).ToArray()).ToArray();
            for(int i=0;i<(details ? GroundActor.Limit : 44);i++)
            {
                bool any=false;
                foreach(var group in groups)
                {
                    if(i>=group.Length) continue;
                    if(selected.Count>=48) yield break;
                    any=true;
                    var target=group[i];
                    selected.Add((target.Pilot,target.Number));
                    yield return target;
                }
                if (!any) break;
            }
        }
    }
}
