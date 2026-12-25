namespace EscortPlane2024;

internal static class FollowerTests
{
    internal sealed class Session : IFollowerSession
    {
        public bool Connected { get; set; } = true;
        public bool Paused { get; set; }
        public bool CameraActive => false;
        public OwnTelemetry? Own { get; set; }
        public FlightTelemetry? Flight { get; set; }
        public TargetEstimator Focus { get; } = new("Test aircraft");
        public string OwnTitle { get; set; } = "Stock test aircraft";
        public bool Pmdg737Identified => AircraftIdentification.IsPmdg737(OwnTitle, false, PmdgState != null);
        public PmdgState? PmdgState { get; set; }
        public AutopilotReadback? StandardState { get; set; }
        public List<(string Axis, double Value)> Outputs { get; } = [];
        public int ModeRequests { get; private set; }
        public bool Accept { get; set; } = true;
        public bool IgnoreSpeed { get; set; }
        public bool IgnoreAltitude { get; set; }
        public BrakeReading? Brakes { get; set; }
        public List<uint> BrakeEvents { get; }=[];
        public bool SetSpeedbrake(uint id) { BrakeEvents.Add(id); return true; }
        public void SendSelection(string axis, double value, bool mach, bool pmdg)
        {
            Outputs.Add((axis, value));
            if (!Accept || IgnoreAltitude && axis=="altitude" || IgnoreSpeed && axis=="speed") return;
            if (pmdg && PmdgState is { } p) PmdgState = axis switch
            {
                "speed" => p with { Speed = value }, "heading" => p with { Heading = (int)value },
                "altitude" => p with { Altitude = (int)value }, "vs" => p with { VerticalSpeed = (int)value }, _ => p
            };
            else if (StandardState is { } s) StandardState = axis switch
            {
                "speed" => mach ? s with { Mach = value } : s with { Ias = value }, "heading" => s with { Heading = value },
                "altitude" => s with { Altitude = value }, "vs" => s with { Vs = value }, _ => s
            };
        }
        public void RequestPmdgVs() { ModeRequests++; if (Accept && PmdgState is { } p) PmdgState = p with { VsMode = true, VsBlank=false, AltHold = false }; }
        public void RequestStandardVs() { ModeRequests++; if (Accept && StandardState is { } s) StandardState = s with { VsMode = true, AltitudeHold = false }; }
        public void Refresh(DateTimeOffset now, int second, bool target = true)
        {
            Own = Own! with { ReceivedAt = now }; Flight = Flight! with { ReceivedAt = now };
            StandardState = StandardState! with { ReceivedAt = now };
            if (PmdgState != null) PmdgState = PmdgState with { ReceivedAt = now };
            if (target) Focus.Observe(Sample(now, second));
        }
        public static CoherentAircraft Sample(DateTimeOffset now, int second) =>
            new(123, "Test aircraft", "Test", 0, second * 250.0 / 3600 / 60.04046, 10000 * 0.3048, 90, false, now, now);
        public Session(DateTimeOffset now)
        {
            Own = new(new(0, -2.0 / 60, 10000), 250, 90, 250, 0, 2, now);
            var mach = 250 * (1852.0 / 3600) / Math.Sqrt(1.4 * 287.05287 * 288.15);
            Flight = new(250, 90, 80, 10000, 101325, 288.15, mach, 0, 10000, 0, 0, 1, 100, now);
            StandardState = new(250, mach, 80, 10000, 0, false, true, true, true, now) { MasterEngaged = true };
            for (int second = -5; second <= 0; second++) Focus.Observe(Sample(now.AddSeconds(second), second));
        }
    }
    private static void CheckSpeedFallback(Diagnostics log, Action<bool,string> check, DateTimeOffset now, PmdgState mcp)
    {
        var s=new Session(now) {OwnTitle="737-800 PAX BW HD", IgnoreSpeed=true,
            PmdgState=mcp with { Speed=221, HeadingMode=true, Heading=55, VsMode=true, VerticalSpeed=0 }};
        s.Flight=s.Flight! with {PmdgNg=true, BarberPoleIas=370, BarberPoleMach=.821};
        s.Own=s.Own! with {Position=new(0,-20.0/60,9000),GroundSpeedKnots=210};
        var c=new FollowerController(s,log) {Settings=new(MinIas:163,MaxIas:370,MaxMach:.82,VerticalSpeed:true),
            ResumeWhenTelemetryReturns=true};
        void Tick(int i) { s.Refresh(now.AddSeconds(i),i); c.Tick(now.AddSeconds(i)); }
        c.Engage(now); Tick(0);
        check(s.Outputs.Contains(("speed",337)) && c.Preview?.IasCap is >336.999 and <=337,
            "737-800 automatic catch-up uses the NG limit instead of a 370 kt simulator pole");
        for (int i=1;i<=6;i++) Tick(i);
        check(c.Active && c.ManualSpeed && s.Outputs.Count(o=>o.Axis=="speed")==1,
            "An unchanged 221 kt MCP after five seconds releases only speed");
        int before=s.Outputs.Count;
        s.PmdgState=s.PmdgState! with {Heading=45,Speed=312};
        for (int i=7;i<=10;i++) Tick(i);
        check(c.Active && s.Outputs.Skip(before).Any(o=>o.Axis=="heading") &&
            s.Outputs.Skip(before).All(o=>o.Axis!="speed") && s.PmdgState.Speed==312,
            "Heading keeps updating without fighting the pilot's manual speed");
        c.TelemetryLost("Lead telemetry unavailable"); Tick(11);
        check(c.Active && c.ManualSpeed && s.Outputs.Count(o=>o.Axis=="speed")==1,
            "A lead reconnection does not undo the speed handoff");
        c.ApplySettings(c.Settings with {Speed=false});
        s.PmdgState=s.PmdgState with {Speed=.76}; Tick(12);
        check(c.Active && !c.ManualSpeed && s.Outputs.Count(o=>o.Axis=="speed")==1,
            "Manual IAS to Mach transition leaves heading and altitude engaged");
        s.IgnoreSpeed=false;
        c.ApplySettings(c.Settings with {Speed=true}); Tick(13);
        check(c.Active && s.Outputs.Any(o=>o.Axis=="speed" && o.Value<1),
            "Re-enabling speed uses the current Mach selector");
        s.PmdgState=s.PmdgState with {Speed=310}; Tick(14);
        check(c.Active && c.ManualSpeed && s.PmdgState.Speed==310,
            "A speed mode change releases speed without queueing the previous Mach target");
        s.PmdgState=s.PmdgState with {Cmd=false}; Tick(15);
        check(!c.Active && !c.WaitingForTelemetry,"The pilot disconnecting CMD still stops Follow");
        s=new Session(now) {OwnTitle="737-800 PAX BW HD", IgnoreAltitude=true,
            PmdgState=mcp with { Speed=221, HeadingMode=true, Heading=55, VsMode=true, VerticalSpeed=0 }};
        s.Own=s.Own! with {Position=new(0,-20.0/60,9000)};
        c=new FollowerController(s,log) {Settings=new(Speed:false,VerticalSpeed:true,Assist:true),ResumeWhenTelemetryReturns=true};
        c.Engage(now);
        for(int i=0;i<8;i++) Tick(i);
        check(c.Active && c.ManualAltitude && s.Outputs.Count(o=>o.Axis=="altitude")==1,
            "An unconfirmed MCP altitude hands altitude and V/S to the pilot");
        before=s.Outputs.Count; s.PmdgState=s.PmdgState! with { Heading=130 };
        Tick(8); c.TelemetryLost("Lead telemetry unavailable"); Tick(9);
        check(c.Active && c.ManualAltitude && s.Outputs.Skip(before).Any(o=>o.Axis=="heading") &&
            s.Outputs.Skip(before).All(o=>o.Axis=="heading"),"Heading survives a rejected altitude and lead reconnect");
        double Window(int dir,int leadVs,int selected=10000,int agl=10000,int ceiling=41000) =>
            FollowerController.MovingAltitude(c.Preview! with {AltitudeFeet=10000+dir*100,VerticalSpeedFpm=dir*800},
                s.Flight! with {AboveGround=agl},selected,leadVs,ceiling);
        check(Window(1,800)==12000 && Window(-1,-800)==8000 && Window(1,800,11500)==11500,
            "Moving lead gets a stable 2000 ft MCP window in the direction of travel");
        check(Window(1,0)==10100 && Window(-1,-800,agl:3500)==9900 && Window(1,800,ceiling:11000)==11000 &&
              Window(-1,800)==9900,"Level flight, terrain margin, altitude ceiling and direction constrain the MCP window");
        s.Flight=s.Flight! with {PmdgNg=true, BarberPoleIas=370, BarberPoleMach=.821};
        var fl300=s.Flight with {AmbientPressure=30090};
        var cap=AircraftSpeedLimits.Ceiling(c.Settings,fl300,1);
        check(cap.Ias is >307 and <309 && AircraftSpeedLimits.Ceiling(c.Settings,fl300 with {BarberPoleIas=280},1).Ias==277,
            "The 737 Mach cap and stricter live limits take precedence at altitude");
        check(AircraftSpeedLimits.Ceiling(c.Settings with {OverrideMaxSpeed=true,MaxIas=320},s.Flight,1).Ias==320 &&
            AircraftSpeedLimits.Ceiling(c.Settings,s.Flight with {PmdgNg=false},1).Ias==367,
            "Keep manual profile overrides and leave other aircraft untouched");
    }

    private static void CheckRecapture(Diagnostics log, Action<bool,string> check, DateTimeOffset now, PmdgState mcp)
    {
        var s=new Session(now) {OwnTitle="737-800 PAX BW HD",
            PmdgState=mcp with {Altitude=12000, VsMode=true, VsBlank=false, AltHold=false, VerticalSpeed=600}};
        var c=new FollowerController(s,log) {Settings=new(Speed:false,Heading:false,VerticalSpeed:true,Assist:true)};
        void Tick(int i) { s.Refresh(now.AddSeconds(i),i); c.Tick(now.AddSeconds(i)); }
        c.Engage(now); Tick(0);
        check(s.PmdgState!.Altitude==10000 && s.ModeRequests==0,
            "A level lead restores the real capture altitude from a 2000 ft offset");
        s.PmdgState=s.PmdgState with {AltHold=true, VsMode=false, VsBlank=true,VerticalSpeed=0};
        Tick(1);
        check(c.Active && s.ModeRequests==0,"ALT HOLD at the correct height needs no button press");
        c.ApplySettings(c.Settings with {AboveNm=100/FormationGeometry.FeetPerNm});
        Tick(2);
        check(s.PmdgState.Altitude==10100 && s.ModeRequests==0,"After ALT HOLD a new 100 ft offset moves ALT first");
        Tick(3); Tick(4);
        check(c.Active && s.ModeRequests==1 && s.PmdgState.VerticalSelected && s.PmdgState.VerticalSpeed>0,
            "PMDG V/S re-engages automatically once after ALT HOLD and confirmed ALT");
        s.PmdgState=s.PmdgState with {AltHold=true, VsMode=false, VsBlank=true,VerticalSpeed=0};
        s.Flight=s.Flight! with {IndicatedAltitude=10100};
        s.Own=s.Own! with {Position=new(0,-2.0/60,10100)};
        Tick(5);
        c.ApplySettings(c.Settings with {AboveNm=0});
        Tick(6); Tick(7); Tick(8);
        check(c.Active && s.ModeRequests==2 && s.PmdgState.VerticalSelected && s.PmdgState.VerticalSpeed<0,
            "A second ALT HOLD can re-enter V/S for descent without a pilot press");
    }
    public static void Run(Diagnostics log, Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var design = new Session(now).Flight! with { StallSpeed = 175, DesignCruiseSpeed = 400, TrueAirspeed = 55 };
        var limits = AircraftSpeedLimits.Suggest(design, false);
        check(limits == (228, 320) && limits == AircraftSpeedLimits.Suggest(design with { TrueAirspeed = 450 }, false),
            "787 design limits remain usable and independent of takeoff speed");
        check(AircraftSpeedLimits.IsLegacyCollapsedRange(new(MinIas: 227.5, MaxIas: 228.5), design)
            && !AircraftSpeedLimits.IsLegacyCollapsedRange(new(MinIas: 210, MaxIas: 320), design)
            && !AircraftSpeedLimits.IsLegacyCollapsedRange(new(MinIas: 250, MaxIas: 251), design),
            "Legacy repair matches the automatic one-knot stall-derived range, not unrelated custom limits");
        check(AircraftSpeedLimits.Suggest(design with { StallSpeed = 45, DesignCruiseSpeed = 120 }, false) == (59, 120),
            "Light aircraft use their design cruise speed instead of jet defaults");
        check(AircraftSpeedLimits.Suggest(design with { DesignCruiseSpeed = double.NaN }, false).Max == 320,
            "Unavailable design cruise telemetry has a usable stall-derived fallback");
        var advisorySession = new Session(now);
        advisorySession.Flight = advisorySession.Flight! with { StallSpeed = 175 };
        var advisoryController = new FollowerController(advisorySession, log) { Settings = new(MinIas: 150, MaxIas: 220) };
        advisoryController.Engage(now);
        for (var i = 0; i <= 8; i++) { advisorySession.Refresh(now.AddSeconds(i), i); advisoryController.Tick(now.AddSeconds(i)); }
        check(advisoryController.Active && advisoryController.DesignSpeedAdvisory == "",
            "An indicated airspeed of 250 kt does not raise a clean-speed advisory when the requested speed is lower");
        advisorySession.Own = advisorySession.Own! with { IndicatedSpeedKnots = 210 };
        for (var i = 9; i <= 16; i++) { advisorySession.Refresh(now.AddSeconds(i), i); advisoryController.Tick(now.AddSeconds(i)); }
        check(advisoryController.DesignSpeedAdvisory == "", "A brief drop below the clean reference stays quiet");
        advisorySession.Refresh(now.AddSeconds(17), 17); advisoryController.Tick(now.AddSeconds(17));
        check(advisoryController.DesignSpeedAdvisory.Contains("Measured IAS"), "Sustained low IAS produces a clean-speed advisory");
        advisorySession.Flight = advisorySession.Flight! with { EffectiveFlapIndex = 1 };
        advisorySession.Refresh(now.AddSeconds(18), 18); advisoryController.Tick(now.AddSeconds(18));
        check(advisoryController.DesignSpeedAdvisory == "", "Effective flaps suppress an advisory based on the clean reference");
        check(AircraftIdentification.IsPmdg737("737-800 PAX BW HD", true, false), "PMDG preset without vendor in TITLE is identified by active instrument evidence");
        check(AircraftIdentification.SharedTitle("737-800BDSF SSW",true)=="PMDG 737-800BDSF SSW" &&
            AircraftIdentification.SharedTitle("PMDG 737-800BDSF SSW",true)=="PMDG 737-800BDSF SSW" &&
            AircraftIdentification.SharedTitle("737-800BDSF SSW",false)=="737-800BDSF SSW",
            "The public model includes PMDG exactly once when confirmed by the aircraft adapter");
        check(AircraftIdentification.SharedTitle("FenixA321 CFM SL SC",false)=="Fenix A321 CFM SL SC" &&
            AircraftIdentification.SharedTitle("iniBuilds A350",false)=="iniBuilds A350" &&
            AircraftIdentification.SharedTitle("Boeing 737 MAX",false)=="Boeing 737 MAX" &&
            AircraftIdentification.SharedTitle("",false)=="","Public model labels preserve variants and unknown manufacturers");
        check(!AircraftIdentification.IsPmdg737("Boeing 737 MAX", false, false), "A stock Boeing title alone cannot select the PMDG adapter");
        var periods = new List<uint>();
        var subscription = new Pmdg737(log, () => throw new InvalidOperationException("Unexpected native access"), (_, _) => { });
        foreach (var title in new[] { "", "787-10", "Airbus A320", "PMDG 777" })
            subscription.AircraftChanged(title, periods.Add);
        check(periods.Count == 0, "Other aircraft never request NG3 telemetry");
        subscription.AircraftChanged("737-800 PAX BW HD", periods.Add);
        subscription.AircraftChanged("PMDG 737-700", periods.Add);
        check(periods.SequenceEqual([4u]), "Vendor-less 737 starts one NG3 subscription across 737 changes");
        subscription.AircraftChanged("787-10", periods.Add);
        subscription.AircraftChanged("Cessna 172", periods.Add);
        check(periods.SequenceEqual([4u, 0u]), "Leaving a 737 cancels NG3 telemetry once");
        subscription.AircraftChanged("PMDG 737-800", periods.Add);
        subscription.Clear();
        subscription.AircraftChanged("PMDG 737-800", periods.Add);
        check(periods.SequenceEqual([4u, 0u, 4u, 4u]), "NG3 subscriptions restart on return and on a new SimConnect session");
        var origin = new Position(0, 0, 10000);
        var north = FormationGeometry.Slot(origin, 0, new(1, 0.2, 0.1));
        var d = FormationGeometry.Displacement(origin, north);
        check(Math.Abs(d.North + 1) < 0.001 && Math.Abs(d.East - 0.2) < 0.001, "Northbound formation: behind is south, right is east");
        var east = FormationGeometry.Slot(origin, 90, new(1, 0.2, -0.1));
        d = FormationGeometry.Displacement(origin, east);
        check(Math.Abs(d.North + 0.2) < 0.001 && Math.Abs(d.East + 1) < 0.001, "Eastbound formation rotates behind and right offsets");
        check(Math.Abs(north.AltitudeFeet - 10607.61155) < 0.01 && Math.Abs(east.AltitudeFeet - 9392.38845) < 0.01, "Signed vertical 0.1 NM converts to 607.612 feet");
        var date = FormationGeometry.Offset(new(0, 179.99, 0), 0, 2);
        check(date.Longitude < -179.9 && origin.IsValid, "Formation offset wraps the dateline");
        check(Math.Abs(GuidanceController.MachFromCas(GuidanceController.Cas(0.78, 30000), 30000) - 0.78) < 1e-9, "Compressible IAS/Mach conversion round trips at altitude");
        check(Math.Abs(GuidanceController.Cas(0.5, 30000) - GuidanceController.Cas(0.5, 101325)) > 100, "Groundspeed is not sent directly as indicated speed");
        var session = new Session(now); var guide = new GuidanceController();
        var s = new FormationSettings(MinIas: 150, MaxIas: 350);
        var solution = guide.Calculate(session.Own!, session.Flight!, session.Focus, s, now);
        check(solution.Mode == "CAPTURE" && solution.DesiredGroundSpeed > 250 && Math.Abs(solution.MagneticHeading - 80) < 0.1, "Behind target: accelerate on target track with magnetic correction");
        session.Own = session.Own! with { Position = new(0, 2.0 / 60, 10000) };
        solution = guide.Calculate(session.Own, session.Flight!, session.Focus, s, now);
        check(solution.Mode == "AHEAD HOLD" && solution.DesiredGroundSpeed < 250 && Math.Abs(FormationGeometry.Angle(solution.MagneticHeading - 80)) < 0.1, "Ahead target: slow down without a reversal");
        session.Own = session.Own with { Position = new(0, -0.9 / 60, 10000), GroundSpeedKnots = 210 };
        solution = guide.Calculate(session.Own, session.Flight!, session.Focus, s, now);
        check(solution.DesiredGroundSpeed > 248, "Overtake recovery starts accelerating before the formation slot reaches us");
        session = new Session(now);
        solution = guide.Calculate(session.Own!, session.Flight! with { IndicatedAltitude = 10200 }, session.Focus, s with { AboveNm = 0.1 }, now);
        check(Math.Abs(solution.AltitudeFeet - 10807.61155) < 0.1, "Altitude selection includes signed vertical offset and own barometric correction");
        solution = guide.Calculate(session.Own!, session.Flight!, session.Focus, s with { MaxIas = 240 }, now);
        check(solution.Ias <= 240 && solution.CatchUpCap == "Max IAS 240 kt", "Unreachable speed demand is bounded by the correct cap");
        check(FollowerController.Slew(359, 350, 2) == 357 && FollowerController.Slew(200, 300, 1) == 201, "Output changes are rate bounded");
        check(SimConnectManager.EncodeSelection("vs", -1800, false, true) == 8200 && unchecked((int)SimConnectManager.EncodeSelection("vs", -1800, false, false)) == -1800,
            "PMDG and standard descent commands use their distinct signed encodings");
        check(SimConnectManager.EncodeSelection("speed", 0.78, true, true) == 78, "Mach selector encoding uses hundredths");
        var bytes = new byte[Pmdg737.DataSize];
        BitConverter.GetBytes(250f).CopyTo(bytes, 420); BitConverter.GetBytes((ushort)80).CopyTo(bytes, 428);
        BitConverter.GetBytes((ushort)10000).CopyTo(bytes, 430); BitConverter.GetBytes((short)-1800).CopyTo(bytes, 432);
        BitConverter.GetBytes((ushort)5).CopyTo(bytes, 654); bytes[437] = bytes[453] = bytes[457] = 1;
        var pmdg = Pmdg737.Decode(bytes, now);
        check(pmdg is { Speed: 250, Heading: 80, Altitude: 10000, VerticalSpeed: -1800, Model: 5, Cmd: true, AtArmed: true, Powered: true }, "PMDG packet decodes native field offsets and flags");
        check(Pmdg737.Decode(new byte[100], now) == null && Pmdg737.Decode(new byte[916], now) == null, "Incomplete/uninitialized PMDG data cannot enable outputs");
        CheckSpeedFallback(log,check,now,pmdg!);
        CheckRecapture(log,check,now,pmdg!);
        DescentTests.Run(log,check,now,pmdg!);
        var blank = new Session(now) { OwnTitle = "PMDG 737-800", PmdgState = pmdg! with { SpeedBlank = true } };
        var assist = new FollowerController(blank, log) { Settings = new(Assist: true) };
        var blankReason = new ModePreparation().Advance(blank, assist, now, _ => throw new Exception("Unexpected AP command"), out var blocked);
        check(!blocked && PilotAdvice.CockpitStep(blankReason)?.Contains("speed window") == true,
            "A blank PMDG speed window needs a manual step and leaves Follow pending");
        var lamps=new double[23]; lamps[10]=lamps[13]=1;
        blank.PmdgState=blank.PmdgState! with {Heading=207,McpIndicators=lamps,VsBlank=true};
        assist.Settings=assist.Settings with {Route=true,BehindNm=5,VerticalSpeed=true};
        var checklist=McpChecklist.Read(blank,assist,now,true)!;
        check(checklist.Instruction==McpChecklist.Speed && checklist.Items.Select(x=>x.State).SequenceEqual(["ok","ok","required","required","auto"]) &&
            checklist.Items[3].Label=="HDG → 080°" && assist.DataBlockReason(now)!.Contains("Building route"),
            "The live NG3 checklist detects VNAV and LNAV before a five mile route is complete");
        blank.PmdgState=blank.PmdgState with {SpeedBlank=false,Heading=80};
        check(McpChecklist.Read(blank,assist,now,true)!.Instruction!.Contains("LNAV"),
            "Matching the heading knob alone does not confirm HDG SEL");
        assist.Settings=assist.Settings with {Route=false};
        var hdgReason=new ModePreparation().Advance(blank,assist,now,_=>throw new Exception("Premature mode change"),out var hdgFailed);
        check(!hdgFailed && hdgReason==McpChecklist.Heading && assist.BlockReason(now)==hdgReason,
            "Follow waits for HDG SEL without claiming control of LNAV");
        blank.PmdgState=blank.PmdgState with {McpIndicators=new double[23],HeadingMode=true,VsMode=true,VsBlank=false};
        check(McpChecklist.Read(blank,assist,now,true)!.Complete &&
            McpChecklist.Read(blank,assist,now.AddSeconds(3),true)==null,
            "Fresh 737 mode feedback clears all instructions and stale packets cannot confirm anything");
        assist.SetPilotOnly(true);
        check(McpChecklist.Read(blank,assist,now,true)==null,"Read-only advice takes precedence over cockpit switching");
        session = new Session(now);
        session.StandardState = session.StandardState! with { Heading = 70 };
        var controller = new FollowerController(session, log) { Settings = s with { Speed = false, Altitude = false } };
        controller.Engage(now); controller.Tick(now);
        check(controller.Active && session.Outputs.Count == 1 && session.Outputs[0].Axis == "heading", "Independent output selection sends heading only");
        var sent = session.Outputs.Count; controller.Stop("Pilot stop"); session.Refresh(now.AddSeconds(1), 1); controller.Tick(now.AddSeconds(1));
        check(!controller.Active && session.Outputs.Count == sent, "Stop immediately prevents all further selector commands");
        controller.Engage(now.AddSeconds(1)); session.Refresh(now.AddSeconds(4), 4, false); controller.Tick(now.AddSeconds(4));
        check(controller.Active && controller.Status.StartsWith("DATA HOLD") && session.Outputs.Count == sent, "Brief target gap holds MCP values without extrapolated commands");
        session.Refresh(now.AddSeconds(7), 7, false); controller.Tick(now.AddSeconds(7));
        check(!controller.Active && controller.Status.Contains("Target data"), "Target gap beyond five seconds stops following");
        session.Refresh(now.AddSeconds(8), 8); controller.Tick(now.AddSeconds(8));
        check(!controller.Active, "Target recovery never automatically re-engages stopped outputs");
        session = new Session(now) { Accept = false };
        controller = new(session, log) { Settings = s with { Heading = false, Altitude = false } };
        controller.Engage(now);
        for (int i = 0; i < 14; i++) { session.Refresh(now.AddSeconds(i), i); controller.Tick(now.AddSeconds(i)); }
        check(!controller.Active && controller.Status.Contains("not confirmed"), "Unsupported selector writes stop on readback timeout");
        session = new Session(now) { OwnTitle = "PMDG 737-800", PmdgState = pmdg! with { VerticalSpeed = 0 } };
        session.Own = session.Own! with { Position = session.Own.Position with { AltitudeFeet = 9000 } };
        controller = new(session, log) { Settings = s with { Speed = false, Heading = false, VerticalSpeed = true } };
        controller.Engage(now); controller.Tick(now);
        check(session.ModeRequests == 0 && controller.Active && session.PmdgState!.Altitude==11000,
            "PMDG auto height matching sets the full altitude before requesting V/S");
        session.Refresh(now.AddSeconds(1), 1); controller.Tick(now.AddSeconds(1));
        check(session.ModeRequests == 1 && session.Outputs.All(o=>o.Axis!="vs"), "PMDG V/S waits for ALT readback");
        session.Refresh(now.AddSeconds(2), 2); controller.Tick(now.AddSeconds(2));
        check(session.ModeRequests == 1 && session.Outputs.Any(o => o.Axis == "vs" && o.Value > 0), "V/S updates begin only after PMDG confirms the mode");
        session.PmdgState = session.PmdgState! with { Cmd = false }; session.Refresh(now.AddSeconds(3), 3); controller.Tick(now.AddSeconds(3));
        check(!controller.Active, "Pilot disconnecting PMDG CMD stops automatic height matching");
        session = new Session(now) { OwnTitle = "PMDG 737-800", PmdgState = pmdg! with {Altitude=11000}, Accept = false };
        session.Own = session.Own! with { Position = session.Own.Position with { AltitudeFeet = 9000 } };
        controller = new(session, log) { Settings = s with { Speed = false, Heading = false, VerticalSpeed = true } };
        controller.Engage(now);
        for (int i = 0; i < 8; i++) { session.Refresh(now.AddSeconds(i), i); controller.Tick(now.AddSeconds(i)); }
        check(controller.Active && controller.ManualVertical && session.ModeRequests == 1 && session.Outputs.All(o=>o.Axis!="vs"),
            "An unconfirmed PMDG V/S request prompts once without stopping or toggling repeatedly");
        check(McpChecklist.Read(session,controller,now.AddSeconds(7),false,"vertical")!.Instruction==McpChecklist.Vertical,
            "No V/S acknowledgement after five seconds turns the manual V/S prompt red");
        session.PmdgState=session.PmdgState! with {VsMode=true,VerticalSpeed=500};
        session.Accept=true;
        session.Refresh(now.AddSeconds(8),8); controller.Tick(now.AddSeconds(8));
        check(!controller.ManualVertical && controller.Active && session.ModeRequests==1 && session.Outputs.Any(o=>o.Axis=="vs"),
            "Manual V/S confirmation enables rate commands without another button press");
        session = new Session(now) {OwnTitle="PMDG 737-800",PmdgState=pmdg! with {AltHold=true,VsBlank=true}};
        session.Flight=session.Flight! with {IndicatedAltitude=9840};
        session.Own=session.Own! with {Position=session.Own.Position with {AltitudeFeet=9840},VerticalSpeedFpm=1050};
        controller=new(session,log){Settings=s with {Speed=false,Heading=false,VerticalSpeed=true}};
        controller.Engage(now);
        for(int i=0;i<8;i++){session.Refresh(now.AddSeconds(i),i);controller.Tick(now.AddSeconds(i));}
        check(controller.Active && !controller.ManualVertical && session.ModeRequests==0,
            "A PMDG climbing into the selected altitude 160 ft away can capture without a V/S toggle or timeout");
        session.Own=session.Own with {VerticalSpeedFpm=0};
        session.Refresh(now.AddSeconds(8),8);controller.Tick(now.AddSeconds(8));
        check(session.ModeRequests==1,"A real 160 ft level-off error still calls for a correction");
        session=new Session(now){OwnTitle="PMDG 737-800",PmdgState=pmdg! with {AltHold=true,VsBlank=true,VerticalSpeed=-16960}};
        session.Flight=session.Flight! with {IndicatedAltitude=9380};
        session.Own=session.Own! with {Position=session.Own.Position with {AltitudeFeet=9380},VerticalSpeedFpm=2880};
        controller=new(session,log){Settings=s with {Speed=false,Heading=false,VerticalSpeed=true,Assist=true}};
        controller.Engage(now);
        for(int i=0;i<8;i++){
            session.Flight=session.Flight with {IndicatedAltitude=9380+48*i};
            session.Own=session.Own with {Position=session.Own.Position with {AltitudeFeet=9380+48*i}};
            session.Refresh(now.AddSeconds(i),i);controller.Tick(now.AddSeconds(i));
        }
        check(controller.Active && session.ModeRequests==0 && session.Outputs.Count==0,
            "The fast NG3 capture observed 620 ft from target needs neither a V/S retry nor an ALT adjustment");
        session=new Session(now){OwnTitle="PMDG 737-800",PmdgState=pmdg! with {AltHold=false,VsBlank=true,VerticalSpeed=-16960}};
        controller=new(session,log){Settings=s with {Speed=false,Heading=false,VerticalSpeed=true,Assist=true}};
        controller.Engage(now);controller.Tick(now);
        check(controller.Active && session.ModeRequests==0 && session.Outputs.Count==0,
            "Both MCP lights can be off at the assigned altitude without requiring V/S");
        session.Own=session.Own! with {Position=session.Own.Position with {AltitudeFeet=9000}};
        session.Refresh(now.AddSeconds(1),1);controller.Tick(now.AddSeconds(1));
        session.Own=session.Own with {Position=session.Own.Position with {AltitudeFeet=8800}};
        session.Refresh(now.AddSeconds(2),2);controller.Tick(now.AddSeconds(2));
        check(controller.Active && session.ModeRequests==1 && session.Outputs.Count(o=>o.Axis=="altitude")==1,
            "A moving destination cannot indefinitely delay a V/S request after the first confirmed ALT");
        session.PmdgState=session.PmdgState! with {VsBlank=false,VsMode=true,VerticalSpeed=-1000};
        session.Own=session.Own with {VerticalSpeedFpm=-1100};
        session.Refresh(now.AddSeconds(3),3);controller.Tick(now.AddSeconds(3));
        check(session.Outputs.Any(o=>o.Axis=="vs" && o.Value is >=0 and <=200) && !session.Outputs.Any(o=>o.Axis=="vs" && o.Value<0),
            "V/S entry during a descent starts a requested climb from zero rather than continuing down");
        session = new Session(now) {OwnTitle="PMDG 737-800",PmdgState=pmdg! with {Speed=310,Altitude=15000,VsMode=true,VerticalSpeed=4500}};
        session.Flight=session.Flight! with {ThrottlePercent=88};
        session.Own=session.Own! with {IndicatedSpeedKnots=300,VerticalSpeedFpm=4500};
        controller=new(session,log){Settings=s with {Speed=false,Heading=false,VerticalSpeed=true,MaxVs=4500,AboveNm=.82}};
        controller.Engage(now);controller.Tick(now);
        session.Own=session.Own with {IndicatedSpeedKnots=297};
        session.Refresh(now.AddSeconds(2),2);controller.Tick(now.AddSeconds(2));
        check(controller.Active && controller.Preview!.VerticalSpeedFpm<=3900 &&
            controller.Preview.Limit.Contains("while airspeed recovers"),"NG3 climb is reduced when losing speed at 88 percent thrust lever travel");
        session = new Session(now) { Paused = true }; controller = new(session, log) { Settings = s }; controller.Engage(now);
        check(!controller.Active && session.Outputs.Count == 0, "Paused simulator cannot engage output control");
        session.Paused = false; session.Flight = session.Flight! with { SimRate = 2 }; controller.Engage(now);
        check(!controller.Active, "Time acceleration blocks wall-clock target velocity control");
        session.Flight = session.Flight with { SimRate = 1, OnGround = 1 }; controller.Engage(now);
        check(!controller.Active, "Ground aircraft cannot engage airborne following");
        session = new Session(now);
        session.Flight = session.Flight! with { OnGround = 1, AboveGround = 14.6, TrueAirspeed = 0, Mach = 0 };
        session.Own = session.Own! with { IndicatedSpeedKnots = 0, GroundSpeedKnots = 0 };
        controller = new(session, log) { Settings = s };
        controller.Engage(now); controller.Tick(now);
        check(!controller.Active && session.Outputs.Count == 0 && controller.Status.StartsWith("Take off and climb"),
            "Stationary ground aircraft gets an actionable takeoff message without any commands");
        session.Flight = session.Flight with { OnGround = 0, AboveGround = 499 };
        controller.Engage(now);
        check(!controller.Active && controller.Status.StartsWith("Climb to at least 500 ft"),
            "Low-altitude following explains height requirement before airspeed validation");
        session = new Session(now);
        session.Flight = session.Flight! with { AmbientPressure = double.NaN };
        controller = new(session, log) { Settings = s }; controller.Engage(now);
        check(!session.Flight.Valid && !controller.Active && session.Outputs.Count == 0 && controller.Status.Contains("air pressure"),
            "Invalid airborne telemetry identifies the missing value and blocks commands");
        session = new Session(now);
        session.Flight = session.Flight! with { TrueAirspeed = 50 };
        controller = new(session, log) { Settings = s }; controller.Engage(now);
        check(!session.Flight.Valid && !controller.Active && controller.Status.Contains("above 50 kt"),
            "True airspeed threshold remains enforced with an actionable explanation");
        session = new Session(now);
        session.Own = session.Own! with { IndicatedSpeedKnots = double.NaN };
        controller = new(session, log) { Settings = s }; controller.Engage(now);
        check(!controller.Active && controller.Status.Contains("indicated airspeed"),
            "Invalid indicated airspeed identifies the offending own-aircraft field");
        session = new Session(now);
        session.Flight = session.Flight! with { AboveGround = 500 };
        controller = new(session, log) { Settings = s }; controller.Engage(now);
        check(controller.Active, "Valid airborne telemetry at 500 ft still permits following");
        var motion = new Session(now).Focus;
        var rejection = motion.Observe(Session.Sample(now.AddSeconds(1), 1) with { RawAltitude = 9000 });
        check(rejection == "implausible vertical jump", "Vertical network teleport cannot become an altitude command");
        motion = new Session(now).Focus;
        var frozen = Session.Sample(now.AddSeconds(1), 0);
        var beforeSpeed = motion.GroundSpeedKnots;
        check(motion.Observe(frozen) == "multiplayer position frozen" && motion.GroundSpeedKnots == beforeSpeed,
            "Frozen network coordinates cannot collapse the estimated speed");
        motion.Observe(Session.Sample(now.AddSeconds(2), 2));
        check(motion.LastIssue == null && motion.GroundSpeedKnots is > 249 and < 251, "Normal motion recovers from a single frozen update");
        var jump = Session.Sample(now.AddSeconds(3), 3) with { Longitude = 0.2 };
        motion.Observe(jump);
        check(motion.LastIssue != null && motion.GroundTrackDegrees is > 89 and < 91, "Forward server skip cannot reverse or spike the estimated track");
        for (int i = 4; i <= 7; i++) motion.Observe(Session.Sample(now.AddSeconds(i), i) with { Longitude = 0.2 + (i-3) * 250.0 / 3600 / 60.04046 });
        check(motion.LastIssue == null && motion.GroundSpeedKnots is > 249 and < 251,
            "Persistent server correction reacquires a consistent trajectory without differentiating across the jump");
        motion = new Session(now).Focus; motion.SampleLimit = 15;
        for (int i = 1; i <= 20; i++)
        {
            var sample = Session.Sample(now.AddSeconds(i), i);
            motion.Observe(sample with { Latitude = (i % 2 == 0 ? 1 : -1) * 0.00005 });
        }
        check(motion.GroundSpeedKnots is > 249 and < 251 && motion.GroundTrackDegrees is > 89 and < 91 && motion.SmoothedPosition != null,
            "Adjustable position regression filters multiplayer coordinate jitter");
        session = new Session(now); controller = new(session, log) { Settings = s with { Heading = false, Altitude = false } };
        controller.Engage(now); controller.Tick(now); sent = session.Outputs.Count;
        session.Refresh(now.AddSeconds(1), 1, false); session.Focus.Observe(Session.Sample(now.AddSeconds(1), 0)); controller.Tick(now.AddSeconds(1));
        check(controller.Active && session.Outputs.Count == sent, "An isolated freeze sends no new MCP commands");
        session.Refresh(now.AddSeconds(2), 2); controller.Tick(now.AddSeconds(2));
        check(controller.Active && controller.Preview != null && !controller.Status.StartsWith("DATA HOLD"),
            "Consistent motion resumes a brief hold without re-engaging the aircraft AP");
        session = new Session(now);
        session.StandardState = session.StandardState! with { Heading = 260, Altitude = 1000, Ias = 100 };
        controller = new(session, log) { Settings = s }; controller.Engage(now); controller.Tick(now);
        check(Math.Abs(FormationGeometry.Angle(session.Outputs.Single(x => x.Axis == "heading").Value - 260)) == 5
            && session.Outputs.Single(x => x.Axis == "altitude").Value is >= 9800 and <= 10200
            && session.Outputs.Single(x => x.Axis == "speed").Value == 103,
            "First output slews speed and heading from their selectors, and uses current flight altitude");
        session = new Session(now);
        session.Own = session.Own! with { Position = new(0.03, -1.2 / 60, 10000), GroundSpeedKnots = 330, IndicatedSpeedKnots = 330 };
        session.Flight = session.Flight! with { TrueAirspeed = 330, Mach = session.Flight.Mach * 330 / 250 };
        controller = new(session, log) { Settings = s with { Altitude = false } };
        controller.Engage(now); controller.Tick(now);
        check(controller.Active && controller.Preview!.Ias < 250 && session.Outputs.Single(x => x.Axis == "speed").Value is >= 244 and < 250,
            "Fast ground closure requests braking while the selector decelerates smoothly");
        check(Math.Abs(session.Outputs.Single(x => x.Axis == "heading").Value - 80) == 5,
            "A large intercept is limited to five degrees on the first write");
        session.Accept = false; session.StandardState = session.StandardState! with { Heading = 80, Ias = 330 };
        sent = session.Outputs.Count;
        session.Refresh(now.AddSeconds(1), 1); controller.Tick(now.AddSeconds(1));
        check(session.Outputs.Count == sent, "Faster selector response still waits for command confirmation");
        session = new Session(now);
        session.Focus.FastTelemetry = true;
        session.Flight = session.Flight! with { MagneticHeading = 1 };
        session.StandardState = session.StandardState! with { Heading = 358 };
        controller = new(session, log) { Settings = s with { Speed = false, Altitude = false } };
        controller.Engage(now); controller.Tick(now);
        session.Flight = session.Flight with { MagneticHeading = 30 };
        session.Refresh(now.AddMilliseconds(200), 0, false); controller.Tick(now.AddMilliseconds(200));
        check(session.Outputs.SequenceEqual(new[] { ("heading", 1.0) }), "Heading crosses north and ignores sub-second target changes");
        session.Refresh(now.AddSeconds(1), 0, false); controller.Tick(now.AddSeconds(1));
        check(session.Outputs.Last() == ("heading", 6), "The next heading write is allowed after one second and limited to five degrees");
        session.Own = session.Own! with { Position = new(.03, -1.2 / 60, 10000), GroundSpeedKnots = 330, IndicatedSpeedKnots = 330 };
        session.Flight = session.Flight with { TrueAirspeed = 330, Mach = session.Flight.Mach * 330 / 250, MagneticHeading = 80 };
        solution = new GuidanceController().Calculate(session.Own!, session.Flight!, session.Focus, s with { MinIas = 280 }, now.AddSeconds(1));
        check(solution.Ias >= 280 && solution.Limit.Contains("may overtake"), "Minimum speed is preserved and explains why spacing cannot be maintained");
        motion = new("Turn test") { SampleLimit = 30 };
        var turnPosition = new Position(10, 10, 10000);
        for (int i = -30; i <= 30; i++)
        {
            var course = i <= 0 ? 350 : FormationGeometry.Normalize(350 + 2 * i);
            turnPosition = FormationGeometry.Offset(turnPosition, 250.0 / 3600 * Math.Cos(course * Math.PI / 180), 250.0 / 3600 * Math.Sin(course * Math.PI / 180));
            var at = now.AddSeconds(i);
            motion.Observe(new(456, "Turn test", "", turnPosition.Latitude, turnPosition.Longitude, 3048, 0, false, at, at));
        }
        check(motion.RejectedSamples == 0 && motion.GroundTrackDegrees is { } turnTrack && Math.Abs(FormationGeometry.Angle(turnTrack - 50)) < 5,
            "A sustained waypoint turn across north stays within five degrees with a 30-sample filter, without anomaly holds");
        check(motion.GroundSpeedKnots is > 248 and < 252, "Turn adaptation preserves speed instead of mistaking the curve for deceleration");
        session = new Session(now); controller = new(session, log) { Settings = s };
        controller.Engage(now); controller.Tick(now);
        var oldSlot = controller.Preview!.Slot;
        var changed = s with { BehindNm = 2, RightNm = 0.5, AboveNm = 0.1, SmoothingSamples = 20 };
        check(controller.ApplySettings(changed) && controller.Active, "Changing formation values preserves active following");
        session.Refresh(now.AddSeconds(1), 1); controller.Tick(now.AddSeconds(1));
        check(controller.Active && controller.Preview!.Slot.DistanceNm(oldSlot) > 0.8
            && Math.Abs(controller.Preview.Slot.AltitudeFeet - 10607.61155) < 0.01 && session.Focus.SampleLimit == 20,
            "Next control cycle uses new spacing, lateral/vertical offsets and smoothing without re-engagement");
        check(!controller.ApplySettings(changed with { MinIas = 400 }) && controller.Active && controller.Settings == changed,
            "An invalid edit preserves the last valid settings and active following");
        controller.ApplySettings(changed with { Speed = false });
        sent = session.Outputs.Count(x => x.Axis == "speed");
        session.Refresh(now.AddSeconds(2), 2); controller.Tick(now.AddSeconds(2));
        check(controller.Active && session.Outputs.Count(x => x.Axis == "speed") == sent,
            "Disabling speed output leaves other axes following without more speed commands");
        controller.ApplySettings(changed with { Speed = false, Heading = false, Altitude = false });
        check(!controller.Active, "Turning off every output ends control explicitly");
        session = new Session(now);
        session.StandardState = session.StandardState! with { Heading = 70 };
        var nativeId = new ContactId(true, 123);
        session.Focus.LockIdentity(nativeId.TrackingId, true);
        for (int second = -5; second <= 0; second++)
        {
            var observation = Session.Sample(now.AddSeconds(second), second);
            var contact = new TrafficContact(nativeId, "", "", new(observation.Latitude, observation.Longitude, observation.RawAltitude / 0.3048), observation.SourceTime, "Aircraft");
            session.Focus.Observe(contact.MotionSample(observation.SourceTime)!);
        }
        controller = new(session, log) { Settings = s with { AboveNm = .1 } }; controller.Engage(now); controller.Tick(now);
        check(controller.Active && session.Outputs.Any(x => x.Axis == "speed") && session.Outputs.Any(x => x.Axis == "heading") && session.Outputs.Any(x => x.Axis == "altitude"),
            "Unnamed native ID feeds the existing speed, heading and altitude controller through a fake transport");
        foreach (var direction in new[] { 1, -1 })
        {
            session = new Session(now); session.Focus.FastTelemetry = true;
            var startAltitude = 10000 - direction * 1000;
            session.Own = session.Own! with { Position = session.Own.Position with { AltitudeFeet = startAltitude } };
            session.Flight = session.Flight! with { IndicatedAltitude = startAltitude };
            session.StandardState = session.StandardState! with { Altitude = startAltitude };
            controller = new(session, log) { Settings = s with { VerticalSpeed = true } };
            controller.Engage(now); controller.Tick(now);
            for (var i = 1; i <= 9; i++)
            {
                var at = now.AddMilliseconds(i * 200);
                session.Refresh(at, 0, false); controller.Tick(at);
            }
            check(controller.Active && direction * session.StandardState.Vs >= 500
                && direction * (session.StandardState.Altitude - startAltitude) >= 500,
                $"5 Hz {(direction > 0 ? "climb" : "descent")} accumulates fractional steps for altitude and V/S selectors");
        }
    }
}
