namespace EscortPlane2024;

internal static class RelayContinuityTests
{
    private sealed class Renderer : IGroundRenderer
    {
        internal int Creates,Moves,Removals;
        public uint Create(GroundTarget target) => (uint)++Creates;
        public void Move(uint id,GroundTarget target) => Moves++;
        public void Remove(uint id) => Removals++;
    }

    internal static void Run(Action<bool,string> check)
    {
        var now=DateTimeOffset.UtcNow;
        string id=Guid.NewGuid().ToString("N");
        var pilot=new RelayMember(id,"Pilot",true,"",true,Guid.NewGuid().ToString("N"),true);
        var t=new RelayTelemetry(125,now.ToUnixTimeMilliseconds(),0,52,5,45,0,0,90,0,"A321",false,true,1);
        var origin=new Position(52,5,45);
        var own=FormationGeometry.Offset(origin,0,.49);
        var frame=new GroundFrame(125,[new(31,"FSDT_Tug",52,0,60)],GroundFlags.Pushback,[],"Gate A12");
        var scene=new GroundScene(id,origin,now,frame);
        var memory=new PilotDisplayCache();
        var tracks=new RelayTracks();
        var online=new Dictionary<string,RelayMember>{{id,pilot}};
        var offline=new Dictionary<string,RelayMember>();
        NearbyAircraft[] Rows(int seconds,bool connected=true) => NearbyAircraft.Build(
            (connected?online:offline).Values,tracks,[],[],own,now.AddSeconds(seconds),"self","",connected,true,memory).ToArray();
        void Start()
        {
            memory.Clear();
            memory.Remember(pilot,t,now);
            if (!memory.Store(scene)) throw new InvalidOperationException("Ground scene missing");
        }
        Start();
        tracks.Accept(id,pilot.Name,t,now,now);
        var initial=Rows(0).Single();
        check(initial.CanFollow && !initial.Cached && !memory.Store(scene),"Live pilot and replay protection");
        memory.Prune(now.AddSeconds(3),own);
        var delayed=Rows(3).Single();
        check(delayed.Cached && !delayed.CanFollow && delayed.Position==null && delayed.Distance==initial.Distance &&
            delayed.Model==initial.Model && memory.Scene(id)==scene,"Discovery jitter preserves visual data only");
        tracks.Clear();
        memory.Roster(online.Values,offline,now.AddSeconds(3));
        var held=Rows(8,false).Single();
        check(held.Key==initial.Key && held.Cached && held.Model=="A321" && !held.CanFollow && tracks.Get(id)==null &&
            !tracks.Contacts(now.AddSeconds(8)).Any(),"Reconnection cannot feed the autopilot from cache");
        memory.Roster([],online,now.AddSeconds(9));
        check(Rows(9).Single().Cached && memory.Scene(id)==scene,"Roster without telemetry does not erase the stand or enable follow");
        var next=t with {Sequence=1,SampleTimeMs=t.SampleTimeMs+10000};
        tracks.Accept(id,pilot.Name,next,now.AddSeconds(10),now.AddSeconds(10));
        memory.Remember(pilot,next,now.AddSeconds(10));
        check(Rows(10).Single().CanFollow && !Rows(10).Single().Cached && memory.Scene(id)==scene,
            "Same pilot resumes with a new sequence and no duplicate row");
        memory.Prune(now.AddSeconds(20),own);
        check(memory.Scene(id)==null && memory.Last(id)!=null,"New positions cannot renew old vehicles");
        Start();
        memory.Roster(online.Values,offline,now);
        memory.Prune(now.AddSeconds(20),own);
        check(memory.SceneCount==0 && memory.Last(id)==null && Rows(20,false).Length==0,"Disconnected pilot expires completely");
        Start();
        var parked=scene with {At=now.AddMilliseconds(10),Frame=frame with {Services=GroundFlags.Gate|GroundFlags.Parked}};
        memory.Store(parked);
        memory.Roster(online.Values,offline,now.AddSeconds(1));
        memory.Prune(now.AddSeconds(119),own);
        check(memory.Scene(id)==parked && Rows(119,false).Single() is {Cached:true,CanFollow:false,Status:"Parked · held"},
            "Preserve a stationary gate, aircraft and vehicles without turning them into live traffic");
        memory.Prune(now.AddSeconds(120),own);
        check(memory.SceneCount==0 && Rows(120,false).Length==0,"Expire a silent parked pilot after two minutes");
        Start(); memory.Store(parked);
        memory.Remember(pilot,t with {GroundSpeedKnots=5},now.AddSeconds(1));
        memory.Prune(now.AddSeconds(22),own);
        check(memory.SceneCount==0 && memory.Last(id)==null,"Taxiing no longer receives the parked grace period");
        tracks.Clear();
        memory.Remember(pilot,t with {OnGround=false,GroundTrackDegrees=90,GroundSpeedKnots=360,AltitudeFeet=9000},now);
        var estimated=Rows(4).Single();
        check(estimated is {Cached:true,CanFollow:false,Position:null,Status:"Estimated"} &&
            estimated.LastPosition is {} predicted && Math.Abs(origin.DistanceNm(predicted)-.4)<.001 &&
            Rows(6).Single().Status=="Last known" && tracks.Get(id)==null,
            "Predict only the displayed range for at most five seconds, never pilot input");
        foreach (var other in new[]{pilot with {Share=false},pilot with {PilotId="different"}})
        {
            Start();
            memory.Roster(online.Values,new Dictionary<string,RelayMember>{{id,other}},now);
            check(memory.SceneCount==0 && memory.Last(id)==null,"No inherited tracks after identity change or sharing off");
        }
        foreach (var data in new[]{t with {OnGround=false},t with {GroundSpeedKnots=46},t with {Model="737"},t with {Latitude=53}})
        {
            Start(); memory.Remember(pilot,data,now.AddSeconds(1));
            check(memory.SceneCount==0,"Clear ground objects on takeoff, high speed, aircraft switch or jump");
        }
        Start();
        memory.Prune(now.AddSeconds(1),FormationGeometry.Offset(origin,0,1.51));
        check(memory.SceneCount==0,"Leaving the service area clears retained objects");
        Start();
        check(memory.Store(scene with {At=now.AddSeconds(1),Frame=frame with {Items=[]}}) &&
            memory.Scene(id)?.Frame.Items.Length==0,"An explicit empty stand supersedes retained vehicles");
        var renderer=new Renderer(); var replicas=new GroundReplicas(renderer);
        var target=GroundServices.Targets(scene).Single();
        replicas.Update([target],now); replicas.Created(1,123);
        var moved=target with {Point=FormationGeometry.Offset(target.Point,0,.002)};
        replicas.Update([moved with {Held=true},target with {Number=32,Held=true}],now.AddSeconds(5));
        check(renderer.Creates==1 && renderer.Moves==0 && renderer.Removals==0 && replicas.Owns(123),
            "Held scenery neither moves nor generates new objects");
        replicas.Update([moved],now.AddSeconds(6));
        check(renderer.Creates==1 && renderer.Moves==1 && replicas.Count==1,"Fresh scenery reuses the assigned simulator object");
        replicas.Update([],now.AddSeconds(7));
        check(renderer.Removals==1 && replicas.Count==0,"Expired replica is removed once");
        using var relay=new RelayClient();
        void Ping(int ms)
        {
            var n=now.ToUnixTimeMilliseconds();
            relay.Pong(now,n-ms,n-ms/2+15);
        }
        Ping(4); Ping(2300);
        check(!relay.ClockReady,"A late pong cannot vouch for a position");
        Ping(56);
        check(relay.ClockReady && relay.ServerOffsetMs==15,"First good ping recovers even if slower than the previous record");
    }
}
