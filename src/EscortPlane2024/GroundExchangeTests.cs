using System.Runtime.InteropServices;
using System.Text.Json;

namespace EscortPlane2024;

internal static class GroundExchangeTests
{
    internal static void Run(Action<bool,string> check)
    {
        var now=DateTimeOffset.UtcNow;
        var origin=new Position(25.252,55.364,62);
        CheckAirport(check);
        CheckMotion(check);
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
        var apron=new ApronDisplay();
        var h1=new Position(25.2350438,55.389044,24);
        var h2=new Position(25.2346245,55.3896934,22);
        var parked=apron.Update("a",h1,224.96,0,h2,259.87,0);
        var slight=FormationGeometry.Offset(h2,.3/1852,0);
        check(apron.Update("a",h1,225,.002,slight,260,.01)==parked &&
            apron.Update("a",h1,225,0,slight,260,1).Other.Point==slight,
            "Anchor apron jitter independently and release as soon as pushback begins");
        check(apron.Update("b",h1,359.9,0,h2,260,0).Other.Point==h2 &&
            apron.Update("b",h1,.1,0,h2,260,0).Own.Heading==359.9,"Changing pilots resets the anchor and north wraps");
        const GroundFlags both=GroundFlags.Loading|GroundFlags.Unloading;
        check(GroundSimulator.MergeCargo(GroundFlags.Deboarding,GroundFlags.Loading)==GroundFlags.Deboarding &&
            GroundSimulator.MergeCargo(GroundFlags.Loading,GroundFlags.Unloading)==GroundFlags.Loading &&
            GroundSimulator.MergeCargo(GroundFlags.Fuel,both)==GroundFlags.Fuel &&
            GroundSimulator.MergeCargo(GroundFlags.None,GroundFlags.Unloading)==GroundFlags.Unloading &&
            GroundSimulator.MergeCargo(both,GroundFlags.Unloading)==0,"Disputed cargo direction never produces both labels");
        GroundReading[] tractor=[new(22,"FSDT_TLD_JET_16_EK",h1,22,0)];
        check(GroundServices.Capture(h1,tractor,_=>false,true).Single().Kind=="Tugs" &&
            GroundServices.Capture(h1,tractor,_=>false).Length==0 && !GroundItem.SupportsJet16("1.1.18") &&
            !GroundItem.SupportsJet16(null) && GroundItem.SupportsJet16("1.1.19"),
            "Keep legacy scenes readable when a JET-16 is present");
        var receiver=new GroundJetways.Receiver();
        var bridges=new List<LocalJetway>();
        const uint own=540672;
        bool Sample(uint owner,int stage,int seconds=0,int truncate=0,uint bridge=106708997,
            string airport="OMDB",int page=0,int pages=1,int stride=160)
        {
            byte[] raw=new byte[28+stride];
            BitConverter.GetBytes(1).CopyTo(raw,16);
            BitConverter.GetBytes(page).CopyTo(raw,20);
            BitConverter.GetBytes(pages).CopyTo(raw,24);
            System.Text.Encoding.ASCII.GetBytes(airport).CopyTo(raw,28);
            BitConverter.GetBytes(64).CopyTo(raw,28+8);
            BitConverter.GetBytes(25.2346556).CopyTo(raw,28+12);
            BitConverter.GetBytes(55.3890842).CopyTo(raw,28+20);
            BitConverter.GetBytes(stage).CopyTo(raw,28+stride-112);
            BitConverter.GetBytes(1).CopyTo(raw,28+stride-108);
            BitConverter.GetBytes(-1.906).CopyTo(raw,28+stride-104);
            BitConverter.GetBytes(.914).CopyTo(raw,28+stride-96);
            BitConverter.GetBytes(12.769).CopyTo(raw,28+stride-88);
            BitConverter.GetBytes(bridge).CopyTo(raw,28+stride-8);
            BitConverter.GetBytes(owner).CopyTo(raw,28+stride-4);
            var pin=GCHandle.Alloc(raw,GCHandleType.Pinned);
            try { return receiver.Accept(pin.AddrOfPinnedObject(),(uint)(raw.Length-truncate),"OMDB",now.AddSeconds(seconds),own,bridges); }
            finally { pin.Free(); }
        }
        check(Sample(own,7) && bridges.Single() is {Parking:64,Door:1,Stage:7,Aircraft:own} &&
            Sample(0,4,2) && bridges[0].Ours(own) && Sample(0,6,4) && bridges[0].Ours(own) &&
            Sample(0,0,6) && !bridges[0].Ours(own),"Decode 160-byte jetways and clear ownership after retraction");
        check(Sample(own,7) && Sample(0,4,6) && !bridges[0].Ours(own) &&
            Sample(own,7) && Sample(0,4,2,bridge:999) && !bridges[0].Ours(own) &&
            Sample(own,7) && Sample(77,4,2) && !bridges[0].Ours(own),"Never inherit stale or foreign jetways");
        check(!Sample(0,4,truncate:1) && !Sample(0,4,airport:"OMDW") && bridges[0].Aircraft==77 &&
            !Sample(own,7,pages:2) && bridges[0].Aircraft==77 && Sample(0,0,bridge:22,page:1,pages:2) &&
            bridges.Count==2 && Sample(own,7,stride:172) && bridges.Single().Stage==7,
            "Commit only a complete jetway list from the expected airport and a known layout");
        var trace=new ApronTrace{Received=2,Rejected=1,WithJetway=3,Missed=4};
        var row=trace.Read(now,15,receiver.Layout,bridges,own,f,[scene],"OMDB",0,6,0);
        check(row.Length==24 && row[1]==172 && row[3]==1 && row[4]==128 && row[5]==1 &&
            row[6]==-1906 && row[7]==914 && row[8]==12769 && row[12]==3 && row[13]==2 &&
            row[14]==1 && row[15]==1 && row[16]==128 && row[23]==4 && trace.Received==0 &&
            !trace.Due(now) && trace.Due(now.AddSeconds(1)),"Numeric apron trace records only relative geometry, stages and counters");
        check(Sample(own,7) && receiver.Layout==160 && bridges[0].Forward==12.769 &&
            trace.Read(now,0,160,bridges,999,null,[],"",0,0,0)[6]==DevReport.Missing,
            "Do not report a foreign door as our own");
        const string pax="FSDT_Passenger_CASUAL_F_0002";
        var line=Enumerable.Range(1,28).Select(i=>new GroundReading((uint)i+100,pax,
            FormationGeometry.Offset(origin,0,(double)i/1852),90,1.5,316+i)).ToArray();
        GroundReading handler=new(55,"FSDT_Baggage_Loader_Man_02_CARGO_EK",origin,34,0,0,0,1350);
        GroundReading cleaner=new(65,"FSDT_cleaning_crew_M_0018",origin,50,0,0,42);
        var actors=GroundActor.Capture(origin,[..line,handler,cleaner],i=>i==101);
        var leadPax=actors.Single(a=>a.I==102);
        check(actors.Length==12 && actors.All(a=>a.I!=101) && actors.Single(a=>a.I==55).A==1350 &&
            actors.Single(a=>a.I==65).A==42 && leadPax is {Z:46,A:318},
            "Dense queues keep crew, local animation channels and height above the pavement");
        check(GroundItem.Classify("FSDT_Passenger_BUSINESS_F_0008")==null &&
            GroundItem.Classify("FSDT_Van_Passengers_DUBAI")=="Service vehicles" &&
            GroundActor.Kind("FSDT_Passengers_Seats_FNX_A320_01")==null &&
            GroundActor.Kind("FSDT_GSX_Luggage_Large_Black")=="Baggage and equipment",
            "Distinguish a business passenger, passenger van and seated cabin objects");
        var busy=f with {Actors=actors};
        var fast=busy with {Sequence=58, Actors=[leadPax with {X=90,A=417}]};
        var slow=busy with {Sequence=58, Actors=[leadPax with {X=31,A=321}]};
        var restored=JsonSerializer.Deserialize<GroundFrame>(JsonSerializer.Serialize(fast.Compress(busy),wire),wire)!.Expand(busy);
        check(busy.Valid && restored?.Actors?.Single().A==417 && slow.Compress(busy).Expand(busy)?.Actors?.Single().A==321 &&
            busy.Actors![Array.FindIndex(actors,a=>a.I==102)].A==318,"Per-pilot boarding speed survives deltas and never mutates the baseline");
        var near=FormationGeometry.Offset(origin,.12,0);
        var mix=new GroundVisibility().Targets([scene with {Frame=busy}],near,_=>false).ToArray();
        check(mix.Length==48 && mix.Count(m=>m.Actor==null)==44 &&
            new GroundVisibility().Targets([scene with {Frame=busy}],FormationGeometry.Offset(origin,.4,0),_=>false).Count()==44,
            "Near passengers respect the vehicle budget and are suppressed beyond 0.35 NM");
        check(!(busy with {Actors=[leadPax with {I=1}]}).Valid && !(busy with {Actors=[leadPax with {Z=1001}]}).Valid &&
            !(busy with {Actors=[leadPax with {A=90000}]}).Valid && !(busy with {Actors=[leadPax with {M="FSDT_Passenger_../x"}]}).Valid &&
            !(busy with {Actors=[..actors,leadPax]}).Valid,"Reject foreign models, duplicate IDs and invalid animation samples");
        check(JsonSerializer.SerializeToUtf8Bytes(new {type="ground",ground=busy},wire).Length<8192,
            "A 44-vehicle ramp with a full passenger sample stays within the relay budget");
        var demand=new JetwayDemand();
        double[] readings=[0,100,-5.53,1.4,38.25,2,0,5.33,1.4,38.18,1,25,3,2,-31,
            4,100,1,2,3,99,0,1,2,3,0,0,0,0,0,0,0,double.NaN,1,1];
        var attached=new LocalJetway(origin,9,7,99,90079235,own){Side=-1.906,Up=.914,Forward=3.883};
        var doors=ApronDoors.Read(readings,[attached],own)!;
        check(doors.SequenceEqual(new[]{0,0,-169,43,1166,100,1,2,162,43,1164,0,2,1,91,61,-945,25,9,0,-191,91,388,-1}),
            "Read own door positions in centimetres, with unknown opening for a jetway-only point");
        check(ApronDoors.Read([], [attached with {Stage=0},attached with {Aircraft=0},attached with {Aircraft=1}],own)==null &&
            ApronDoors.Read(readings,[attached with {Door=0}],own)![5]==100,
            "Ignore stale or foreign jetways and never replace measured door opening");
        var withDoors=busy with {Sequence=66,Doors=doors};
        var decoded=JsonSerializer.Deserialize<GroundFrame>(JsonSerializer.Serialize(withDoors.Compress(busy),wire),wire)!.Expand(busy);
        check(decoded is {Valid:true} && decoded.Doors!.SequenceEqual(doors) && decoded.Items.Length==44 &&
            decoded.Actors?.Length==12 && (busy with {Sequence=67}).Compress(withDoors).Expand(withDoors)!.Doors==null,
            "Door changes survive deltas with actors and vehicles and expire without a fresh reading");
        check(!ApronDoors.Valid([0,0,1,2,3,101]) && !ApronDoors.Valid([0,0,0,0,0,0]) &&
            !ApronDoors.Valid([..doors,..doors]) && !ApronDoors.Valid([1,1,2]) && !ApronDoors.Valid(new int[150]),
            "Reject invalid, duplicate, truncated and oversized door tuples");
        var dense=Enumerable.Range(1,44).Select(i=>new GroundReading((uint)i,"FSDT_BaggageWagon_towbar",origin,0,0));
        check(GroundServices.Capture(origin,[..dense,new(50,"FSDT_BaggageWagon_Closed",FormationGeometry.Offset(origin,.01,0),0,0)],_=>false)
            .Any(o=>o.I==50),"Keep a baggage cart ahead of removable towbar detail on a full apron");
        var fenix=t with {Model="FenixA321 CFM SL SC",GroundSpeedKnots=0};
        void Phase(int phase,int second,RelayTelemetry? peer=null)
        {
            var frame=f with {Sequence=100+second,Services=phase==7?GroundFlags.Jetway:GroundFlags.JetwayMoving,
                Jets=phase==0 ? [] : [jet with {Stage=phase,Door=0}]};
            var time=now.AddSeconds(second);
            demand.Read(scene with {Frame=frame,At=time},peer??fenix,"OMDB",[gate],own,time);
        }
        Phase(0,0);Phase(7,1);Phase(7,2);Phase(1,3);Phase(1,3);
        check(demand.Active==null,"Parking, a cached attachment and duplicate samples cannot start a jetway");
        Phase(2,4);Phase(7,6);
        var active=demand.Active;
        check(active is {Profile:"A321-CEO",Parking:98,Bridge:22} && JetwayLab.Isolated(active,[gate]) &&
            !JetwayLab.Isolated(active,[gate,gate with {Parking=62,Bridge=32}]) &&
            !JetwayLab.Matches(active,gate with {Aircraft=11,Door=0},100),
            "Only the matching model, real pivot, local helper ID and isolated gate qualify");
        Phase(0,7);demand.Expire(now.AddSeconds(12));
        check(demand.Active==active,"A GSX restart is not a request to retract");
        Phase(4,13);
        check(demand.Active==null,"Release on confirmed retraction");
        Phase(1,14);Phase(2,15);demand.Expire(now.AddSeconds(28));
        check(demand.Active==null && JetwayDemand.Profile("Fenix A321 NEO")==null &&
            JetwayDemand.Profile("PMDG 737-800BDSF SSW")=="B738-BDSF","No stale or substitute helper");
        Phase(1,30);Phase(2,31,fenix with {GroundSpeedKnots=2});
        check(demand.Active==null,"Taxiing cancels a pending connection");
        var temp=Directory.CreateTempSubdirectory("WingMan-fleet-");
        try
        {
            var dir=temp.CreateSubdirectory("FSDT_TPX_100_E");
            File.WriteAllText(Path.Combine(dir.FullName,"sim.cfg"),"title=FSDT_TPX_100_E\ntitle=FSDT_TPX_100_E_DXB\n");
            var catalog=GroundCatalog.Load(temp.FullName,CancellationToken.None);
            check(catalog.Alternate("FSDT_TPX_100_E_AA")=="FSDT_TPX_100_E" &&
                catalog.Alternate("FSDT_TPX_100_E_SK_WHITE")=="FSDT_TPX_100_E" &&
                catalog.Alternate("FSDT_TPX_100_E_CARGO")==null && catalog.Alternate("FSDT_Tug_AA")==null,
                "Only a locally known version of the same GSX vehicle can replace a missing operator variant");
        }
        finally { temp.Delete(true); }
    }

    private sealed class MotionRenderer : IGroundRenderer
    {
        internal readonly List<GroundTarget> Moves=[];
        public uint Create(GroundTarget target)=>1;
        public void Move(uint id,GroundTarget target)=>Moves.Add(target);
        public void Remove(uint id) { }
    }

    private static void CheckMotion(Action<bool,string> check)
    {
        var start=DateTimeOffset.UtcNow;
        var p=new Position(59.65,17.92,135);
        GroundTarget Sample(int ms,double heading=1)=>new("peer",1,"FSDT_Tug_AA",
            FormationGeometry.Offset(p,0,ms*.005/1852),heading,MoveInterval:200,SampleAt:start.AddMilliseconds(ms));
        var path=new VehicleMotion(Sample(0,359));
        path.Add(Sample(300));
        path.Add(Sample(200,180));
        var half=path.At(start.AddMilliseconds(610));
        check(Math.Abs(FormationGeometry.Angle(half.Heading))<.001 &&
            Math.Abs(p.DistanceNm(half.Point)*1852-.75)<.005,
            "Interpolate a tug across north and ignore a reordered sample");
        var renderer=new MotionRenderer();
        var replicas=new GroundReplicas(renderer);
        replicas.Update([Sample(0)],start);
        replicas.Created(1,123);
        // 5 m/s, at the range of the two ESSA stands (0.53 NM). Uneven packet
        // intervals, uneven transit delays, selection at 10 Hz, animation at 20 Hz.
        int[] sent=[0,300,650,900,1200,1550,1800];
        int[] received=[0,400,700,1000,1300,1600,1900];
        int i=0;
        for(int ms=50;ms<=2600;ms+=50)
        {
            var now=start.AddMilliseconds(ms);
            if (i+1<sent.Length && ms>=received[i+1]) i++;
            if (ms%100==0) replicas.Update([Sample(sent[i])],now);
            else replicas.Animate(now);
        }
        var moves=renderer.Moves;
        check(moves.Count==37 && moves.Zip(moves.Skip(1),(a,b)=>a.Point.DistanceNm(b.Point)*1852)
            .All(step=>step is >0 and <.26) && moves[^1].Point==Sample(1800).Point,
            "A moving tug advances smoothly between packets and stops at the last measured pose");
        replicas.Update([Sample(2700)],start.AddMilliseconds(2700));
        int before=moves.Count;
        replicas.Update([Sample(2700) with {Held=true}],start.AddMilliseconds(2800));
        replicas.Animate(start.AddMilliseconds(3100));
        check(moves.Count==before,"A disconnect cancels queued movement immediately");
        path.Add(Sample(600) with {Point=FormationGeometry.Offset(p,1,0)});
        check(path.At(start.AddMilliseconds(700)).Point==FormationGeometry.Offset(p,1,0),
            "Never draw a continuous path across an implausible vehicle relocation");
        var idle=new VehicleMotion(Sample(0));
        idle.Add(Sample(1500) with {Point=Sample(300).Point});
        check(idle.At(start.AddMilliseconds(1550)).Point==Sample(0).Point &&
            Math.Abs(p.DistanceNm(idle.At(start.AddMilliseconds(1800)).Point)*1852-.75)<.005,
            "The first movement after a parked heartbeat uses a short transition");
        renderer.Moves.Clear();
        replicas.Update([Sample(1800)],start.AddMilliseconds(3200));
        renderer.Moves.Clear();
        for(int ms=3300;ms<=5300;ms+=100)
            replicas.Update([Sample(1800) with {SampleAt=start.AddMilliseconds(ms)}],start.AddMilliseconds(ms));
        check(renderer.Moves.Count==0,"Parked vehicles send no redundant simulator moves");
    }

    private static void CheckAirport(Action<bool,string> check)
    {
        check(ApronAirport.ValidListSize(2224,60) && ApronAirport.ValidListSize(2188,60) &&
            !ApronAirport.ValidListSize(2187,60) && !ApronAirport.ValidListSize(2225,60) &&
            !ApronAirport.ValidListSize(28,uint.MaxValue),
            "Accept packed and padded airport lists while enforcing the advertised count");
        var gate=new ApronAirport.Stand(111,9,34,46,0,137.5,26,20,50);
        var ramp=gate with {Index=114,Type=2,Name=34,Number=48,East=73};
        check(ApronAirport.Closest([gate,ramp],29.8,50,137.5)==gate && gate.Label=="W46" &&
            ApronAirport.Closest([gate,ramp],73,50,135)==ramp && !ramp.IsGate,
            "Separate gate and ramp types even with the same scenery name prefix");
        check(ApronAirport.Closest([gate],60,50,137)==null &&
            ApronAirport.Closest([gate],20,50,305)==null &&
            ApronAirport.Closest([gate,gate with {Index=112,East=30}],24,50,137)==null &&
            ApronAirport.Closest([gate with {Heading=359}],20,50,2)!=null,
            "Do not infer a nearby gate from a distant, opposite or ambiguous parking position");
        const GroundFlags parked=GroundFlags.Parked, atGate=parked|GroundFlags.Gate;
        check(ApronAirport.Describe(parked,"",gate,false,0)==(atGate,"W46") &&
            ApronAirport.Describe(parked,"",ramp,false,0)==(parked,"") &&
            ApronAirport.Describe(parked,"",null,false,0)==(parked,"") &&
            ApronAirport.Describe(0,"",gate,false,0)==(GroundFlags.None,""),
            "MSFS parking without GSX can identify a gate without inventing a jetway");
        check(ApronAirport.Describe(parked,"Gate 46",gate,true,0)==(atGate,"Gate 46") &&
            ApronAirport.Describe(GroundFlags.Jetway,"",null,true,0)==(GroundFlags.Jetway|GroundFlags.Gate,"") &&
            ApronAirport.Describe(parked|GroundFlags.Pushback,"Gate 46",gate,false,0)==(parked|GroundFlags.Pushback,"") &&
            ApronAirport.Describe(parked,"Gate 46",gate,false,1.5)==(parked,""),
            "Keep GSX labels and confirmed jetways, clear the gate at pushback and taxi");
        var plane=new Position(60.32,24.96,160);
        var bridge=new LocalJetway(FormationGeometry.Offset(plane,.015,-.01),0,7,111,12,100);
        GroundFlags flags=parked;
        var jets=GroundJetways.Capture(plane,[bridge,bridge with {Aircraft=205,Parking=110}],100,ref flags);
        var place=ApronAirport.Describe(flags,"",gate,jets.Length>0,0);
        var outbound=new GroundFrame(1,[],place.Flags,jets,place.Label){Airport="EFHK"};
        var received=JsonSerializer.Deserialize<GroundFrame>(
            JsonSerializer.SerializeToUtf8Bytes(outbound,RelayClient.Json),RelayClient.Json)!;
        var scene=new GroundScene("pilot",plane,DateTimeOffset.UtcNow,received);
        check(received.Valid && received.Jets is [{Stage:7,Parking:111}] &&
            received.Services==(atGate|GroundFlags.Jetway) && received.Stand=="W46" &&
            new[]{ 45, 99 }.All(index=>GroundJetways.Match("EFHK",scene,received.Jets[0],
                [bridge with {Parking=index,Aircraft=0,Stage=0}])?.Parking==index),
            "A sender without GSX shares only its own jetway and two clients can match different scenery indexes");
        flags=parked;
        check(GroundJetways.Capture(plane,[bridge],null,ref flags).Length==0 &&
            GroundJetways.Capture(plane,[bridge],205,ref flags).Length==0 &&
            GroundJetways.Capture(plane,[bridge with {Stage=0,Aircraft=0}],100,ref flags).Length==0 &&
            flags==parked,"Missing ownership, another plane and an empty jetway never imply a connection");
    }
}
