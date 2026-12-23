using System.Text.Json;

namespace EscortPlane2024;

internal static class GroundExchangeTests
{
    internal static void Run(Action<bool,string> check)
    {
        var now=DateTimeOffset.UtcNow;
        var origin=new Position(25.252,55.364,62);
        var pilot=new RelayMember("a","Pilot",true,"",true,"123",true,"1.1.18",true);
        var t=new RelayTelemetry(50,now.ToUnixTimeMilliseconds(),0,origin.Latitude,origin.Longitude,62,0,0,10,0,"PMDG",false,true,1);
        var items=Enumerable.Range(1,44).Select(i=>new GroundItem((uint)i,"FSDT_BaggageWagon_Closed",i*20,0,90)).ToArray();
        var jet=new GroundJet(-350,120,1,7,92);
        var f=new GroundFrame(50,items,GroundFlags.Deboarding|GroundFlags.Jetway,[jet],"Gate A20") {Airport="OMDB"};
        var scene=new GroundScene(pilot.Id,origin,now,f);
        var cache=new PilotDisplayCache();
        cache.Remember(pilot,t,now);
        check(cache.Store(scene),"Store the initial complete ramp");
        var wire=RelayClient.Json;
        var changed=items.ToArray();
        changed[13]=items[13] with {X=371,H=0};
        var fresh=f with {Sequence=53,Items=changed};
        var patch=fresh.Compress(f);
        check(patch.Basis==50 && patch.Moves!.SequenceEqual(new[]{13,371,0,0}),"Encode only the changed vehicle pose");
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new {type="ground",ground=patch},wire);
        var original=JsonSerializer.SerializeToUtf8Bytes(new {type="ground",ground=fresh},wire);
        check(bytes.Length*6<original.Length,"Moving a single cart costs less than one sixth of a full 44 vehicle frame");
        check(cache.Store(new(pilot.Id,origin,now.AddMilliseconds(350),patch)) &&
            cache.Scene(pilot.Id)!.Frame.Items.SequenceEqual(changed),"Restore a complete stand without intermediate packets");
        var reset=(f with {Sequence=56}).Compress(f) with { Moves=null };
        check(cache.Store(new(pilot.Id,origin,now.AddMilliseconds(600),reset)) &&
            cache.Scene(pilot.Id)!.Frame.Items.SequenceEqual(items),"A return to the initial pose handles omitted empty moves");
        check(!cache.Store(new(pilot.Id,origin,now.AddMilliseconds(900),reset with {Basis=12})) &&
            !cache.Store(new(pilot.Id,origin,now.AddMilliseconds(950),reset with {Moves=[45,1,2,3]})) &&
            !cache.Store(new(pilot.Id,origin,now.AddMilliseconds(980),reset with {Moves=[0,5,5,400]})),
            "Reject missing baselines, invalid model indexes and false headings");
        check((fresh with {Items=[changed[1]]}).Compress(f).Basis==0,"A departing vehicle triggers a full frame");
        var maxFrame=f with {Items=items.Select(o=>o with {M="FSDT_Tug_"+new string('A',87)}).ToArray(),
            Jets=[jet,jet,jet,jet],Stand=new string('A',32)};
        check(maxFrame.Valid && JsonSerializer.SerializeToUtf8Bytes(new {type="ground",ground=maxFrame},wire).Length<8192,
            "The maximum ordinary frame fits the relay message budget");
        var vis=new GroundVisibility();
        int Count(double distance,bool held=false)=>vis.Targets([scene],FormationGeometry.Offset(origin,0,distance),_=>held).Count();
        check(Count(3.9)==0 && Count(2.6)==0 && Count(2.4)==44 && Count(2.65)==44 && Count(2.9)==0,
            "Warm up, draw at 2.5 NM and clear beyond 2.8 NM without edge flicker");
        check(Count(1,true)==0 && Count(1)>0 && Count(0)==0,"No first spawn from stale data or next to own aircraft");
        var range=vis.Targets([scene],FormationGeometry.Offset(origin,0,2.4),_=>false).First();
        check(range.MoveInterval==500 &&
            vis.Targets([scene],FormationGeometry.Offset(origin,0,.8),_=>false).First().MoveInterval==200 &&
            vis.Targets([scene],FormationGeometry.Offset(origin,0,.1),_=>false).First().MoveInterval==100,
            "Raise the move rate only when the pilot approaches");
        var target=GroundServices.Targets(scene).First();
        check(GroundServices.DistinctVehicles([target,target with {Pilot="other"}],[]).Count()==1 &&
            !GroundServices.DistinctVehicles([target],[new(111,target.Model,target.Point,0,0)]).Any(),
            "No duplicate stand vehicle from another report or a local add-on");
        var gate=new LocalJetway(FormationGeometry.Offset(origin,jet.Y/18520d,jet.X/18520d),1,0,98,22,0);
        check(GroundJetways.Match("OMDB",scene,jet,[gate])==gate &&
            GroundJetways.Match("OMDW",scene,jet,[gate])==null &&
            GroundJetways.Match("OMDB",scene,jet,[gate,gate with {Bridge=23}])==null &&
            GroundJetways.Match("OMDB",scene,jet,[gate with {Point=origin,Parking=92}])==null,
            "Jetway matching needs one physical pivot at the right airport, not a local parking index");
        check(GroundJetways.State(gate with {Aircraft=11,Stage=7},11)=="Your jetway" &&
            GroundServices.JetwayState(12,11,7)==GroundFlags.None,"Distinguish your own jetway from another pilot's");
        check(GroundItem.Classify("FSDT_TPX_100_E_UAE")=="Tugs" && GroundItem.Classify("FSDT_Trepel_700")=="Tugs" &&
            GroundItem.Classify("FSDT_Water_Truck_Man")==null,"Recognize GSX tow vehicles without replicating operators");
        var temp=Directory.CreateTempSubdirectory("WingMan-fleet-");
        try
        {
            var dir=temp.CreateSubdirectory("FSDT_TPX_100_E");
            File.WriteAllText(Path.Combine(dir.FullName,"sim.cfg"),"title=FSDT_TPX_100_E\ntitle=FSDT_TPX_100_E_DXB\n");
            var catalog=GroundCatalog.Load(temp.FullName,CancellationToken.None);
            check(catalog.Alternate("FSDT_TPX_100_E_AA")=="FSDT_TPX_100_E" &&
                catalog.Alternate("FSDT_TPX_100_E_CARGO")==null && catalog.Alternate("FSDT_Tug_AA")==null,
                "Only a locally known version of the same GSX vehicle can replace a missing operator variant");
        }
        finally { temp.Delete(true); }
    }
}
