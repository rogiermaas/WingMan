using Session=EscortPlane2024.FollowerTests.Session;
namespace EscortPlane2024;

internal static class DescentTests
{
    internal static void Run(Diagnostics log,Action<bool,string> check,DateTimeOffset now,PmdgState mcp)
    {
        var route=new Session(now);
        var c=new FollowerController(route,log){ Settings=new(Route:true,BehindNm:.2),ResumeWhenTelemetryReturns=true };
        c.Engage(now); c.Tick(now);
        check(c.Active && c.Preview?.Route==true,"Start with a recorded route");
        route.Focus.Trail.Clear();
        void Step(int i) {route.Refresh(now.AddSeconds(i),i);c.Tick(now.AddSeconds(i));}
        Step(1);
        check(c.Active && c.RouteFallback && c.Settings.Route && c.Preview?.Route==false &&
            c.Preview?.Slot.IsValid==true && !c.WaitingForTelemetry,"Fresh lead and missing route use Formation while recording");
        for (int i=2;i<=5;i++) Step(i);
        check(c.Active && !c.RouteFallback && c.Preview?.Route==true,"The same route setting automatically resumes");
        c.ApplySettings(c.Settings with {BehindNm=4}); Step(6);
        check(c.Active && c.RouteFallback,"Extending separation while following does not stop control");
        c.TelemetryLost("Lead telemetry unavailable");
        check(c.WaitingForTelemetry && !c.Active,"A real outage cannot substitute stale Formation data");
        Step(7);
        check(c.Active && c.RouteFallback,"Reacquire a fresh lead without waiting for four miles");
        c.Stop("Stop"); Step(8);
        check(!c.Active && !c.WaitingForTelemetry && c.Preview==null,"Stop cancels fallback and preserves preview rules");

        var s=new Session(now){ OwnTitle="PMDG 737-800",
            PmdgState=mcp with {Speed=205, VsMode=true, HeadingMode=true, ThrottleControl=true, SpeedMode=true}};
        s.Own=s.Own! with {VerticalSpeedFpm=-2200};
        var a=new SpeedbrakeAssist(s,log);
        var plan=new GuidanceSolution("CAPTURE",.25,0,-800,210,205,.43,80,9000,-2400,"",new(0,0,9000))
            {OpeningKnots=-42};
        double Tick(int i,double handle=0,double surface=0,double power=0,double bank=0,bool arm=false)
        {
            var t=now.AddSeconds(i);s.Refresh(t,i);
            s.Brakes=new(t,handle,arm,surface,surface,power,bank,false);
            a.Observe(t);
            return a.Update(t,plan,205,163,true);
        }
        Tick(0); Tick(1);
        check(s.BrakeEvents.Count==0,"Short speed spikes cannot deploy spoilers");
        Tick(2);Tick(3,59.13,37.45);Tick(4,59.13,37.45);Tick(5,59.13,37.45);
        check(s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf]) && a.Status=="Speedbrakes 50%","Live 738 half detent and symmetric panel feedback");
        Tick(6,59.13,37.45);Tick(7,76.44,48.41);
        check(s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf,Pmdg737.BrakeFlight]) && a.Status=="Speedbrakes FLT DET",
            "Sustained excess and confirmed half deployment permit flight detent");
        check(Tick(10,76.44,48.41)==-1200 && a.SlowerDescent,"Insufficient braking eases descent towards zero");
        s.Own=s.Own with {IndicatedSpeedKnots=209};
        Tick(11,76.44,48.41); Tick(12);
        check(s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf,Pmdg737.BrakeFlight,Pmdg737.BrakeDown]) &&
            !a.Deployed && !a.CheckLever,"Retract once before reaching selected IAS");
        s.Own=s.Own with {IndicatedSpeedKnots=250,VerticalSpeedFpm=0};
        s.Brakes=s.Brakes! with {At=now.AddSeconds(18)};s.Refresh(now.AddSeconds(18),18);
        check(a.CanCloseFaster(now.AddSeconds(18),163),"Confirmed deployment and release allow a modest straight catch-up gain");
        s.Own=s.Own with {VerticalSpeedFpm=-2200};
        s.BrakeEvents.Clear();a=new(s,log);
        Tick(20);Tick(22);Tick(23,59.13,37.45);Tick(24,22,10);Tick(30,22,10);a.Release(now.AddSeconds(31));
        check(s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf]),"Pilot moving the handle takes priority over automatic release");
        s.BrakeEvents.Clear();a=new(s,log);
        Tick(40);Tick(42);Tick(45);Tick(46);Tick(50);
        check(s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf,Pmdg737.BrakeDown]) && !a.Deployed,
            "Missing feedback never escalates or repeatedly deploys");
        s.BrakeEvents.Clear();a=new(s,log);
        for(int i=0;i<6;i++) Tick(60+i,arm:true);
        for(int i=0;i<6;i++) Tick(66+i,power:25);
        for(int i=0;i<6;i++) Tick(72+i,bank:30);
        s.Flight=s.Flight! with {AboveGround=2000};
        for(int i=0;i<6;i++) Tick(78+i);
        check(s.BrakeEvents.Count==0,"Armed, high power, banked and low approach inhibit speedbrakes");
        s.Flight=s.Flight with {AboveGround=9000};
        Tick(90);Tick(93);Tick(94,59.13,37.45);a.Release(now.AddSeconds(95));a.Release(now.AddSeconds(96));
        check(s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf,Pmdg737.BrakeDown]),"Stop or data loss retracts owned spoilers only once");
        check(SpeedbrakeAssist.NeedBraking(.5,40) && !SpeedbrakeAssist.NeedBraking(3,40) &&
            !SpeedbrakeAssist.NeedBraking(0,2),"Braking anticipates arrival using actual closure");
        s=new Session(now){OwnTitle="PMDG 737-800",
            PmdgState=mcp with {Speed=205, VsMode=true, HeadingMode=true, ThrottleControl=true, SpeedMode=true}};
        s.Own=s.Own! with {Position=new(0,0,11000),GroundSpeedKnots=300,IndicatedSpeedKnots=260,VerticalSpeedFpm=-2000};
        s.Flight=s.Flight! with {TrueAirspeed=300, Mach=s.Flight.Mach*1.2};
        c=new FollowerController(s,log) {Settings=new(BehindNm:4,Speed:true,Assist:true,VerticalSpeed:true, MinIas:163)};
        c.Engage(now);
        for(int i=0;i<5;i++)
        {
            var t=now.AddSeconds(i);s.Refresh(t,i);
            var extended=s.BrakeEvents.Count!=0;
            s.Brakes=new(t,extended?59.13:0,false,extended?37:0,extended?37:0,0,0,false);
            c.Tick(t);
        }
        check(c.Active && s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf]),"Assisted Follow commands the confirmed 738 half detent on sustained excess");
        c.TelemetryLost("Lead telemetry unavailable");
        check(s.BrakeEvents.SequenceEqual([Pmdg737.BrakeHalf,Pmdg737.BrakeDown]),"Lead loss retracts owned brakes before waiting");
        var straight=new Session(now);
        straight.Own=straight.Own! with {Position=new(0,-4.0/60,10000)};
        var g=new GuidanceController();
        var original=g.Calculate(straight.Own,straight.Flight!,straight.Focus,new(),now);
        var faster=g.Calculate(straight.Own,straight.Flight!,straight.Focus,new(),now,true);
        check(faster.DesiredGroundSpeed>original.DesiredGroundSpeed && faster.Ias<=faster.IasCap,
            "A proven brake can close faster within the existing airspeed envelope");
    }
}
