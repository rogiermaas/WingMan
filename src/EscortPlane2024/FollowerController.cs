namespace EscortPlane2024;

// Tracks selectors. Optional initial cockpit requests are isolated in ModePreparation.
internal sealed class FollowerController(IFollowerSession sim, Diagnostics log)
{
    private readonly GuidanceController guidance = new();
    private readonly SpeedbrakeAssist brakes = new(sim,log);
    internal bool RouteFallback => Active && Settings.Route && Preview is {Route:false,Mode:not "CIRCLE"};
    internal string? BrakeStatus => brakes.Status;
    private bool AutoBrake => Active && !PilotOnly && IsPmdg && SpeedControl && Settings.Assist &&
        !UsingRememberedData && !sim.Focus.SpeedDisagreement && !sim.Focus.Turning &&
        sim.OwnTitle==engagedAircraft && sim.Focus.TargetId==engagedTarget;
    private bool CanRebuildRoute => (Active || WaitingForTelemetry) && !PilotOnly &&
        sim.Focus.TargetId==engagedTarget && sim.Focus.Name==engagedTargetName &&
        engagedAircraft==sim.OwnTitle;
    private readonly Dictionary<string, (double Value, DateTimeOffset Sent)> pending = [];
    private readonly Dictionary<string, double> initial = [];
    private DateTimeOffset lastTick;
    private DateTimeOffset lastHeadingWrite, lastSpeedWrite;
    private DateTimeOffset? openingAtCapSince;
    private (DateTimeOffset At, double Ias)? airspeedSample;
    private double? climbCeiling;
    private DateTimeOffset? climbRecoverySince;
    private bool lowSpeedClimbHold;
    private DateTimeOffset? belowDesignSpeedSince;
    public string CatchUpWarning { get; private set; } = "";
    public string DesignSpeedAdvisory { get; private set; } = "";
    private string engagedAircraft = "";
    private bool engagedMach;
    private ulong? engagedTarget;
    private string engagedTargetName = "";
    private bool resumeWhenTelemetryReturns;
    public bool WaitingForTelemetry { get; private set; }
    public bool ResumeWhenTelemetryReturns
    {
        get => resumeWhenTelemetryReturns;
        set
        {
            resumeWhenTelemetryReturns = value;
            if (!value && WaitingForTelemetry) Stop("Automatic resume disabled; enable Follow user to follow again");
        }
    }
    private DateTimeOffset? verticalModeRequested;
    internal bool ManualVertical { get; private set; }
    internal bool ManualSpeed { get; private set; }
    internal bool ManualAltitude { get; private set; }
    private bool AltitudeControl => Settings.Altitude && !ManualAltitude;
    private bool OtherOutputs => Settings.Heading || AltitudeControl;
    internal bool AltitudeCommandFailed(string reason)
    {
        if (Active && ManualAltitude) return true;
        if (!Active || !IsPmdg || !AltitudeControl || !Settings.Heading) return false;
        ManualAltitude=true;
        pending.Remove("altitude"); pending.Remove("vs");
        verticalModeRequested=null; ManualVertical=false;
        log.Write("follower_altitude_manual", new { reason });
        return true;
    }
    private bool SpeedControl => Settings.Speed && !ManualSpeed;
    internal bool SpeedCommandFailed(string reason)
    {
        if (Active && ManualSpeed) return true;
        if (!Active || !OtherOutputs || !SpeedControl) return false;
        ReleaseSpeed(reason);
        return true;
    }
    private void ReleaseSpeed(string reason)
    {
        if (ManualSpeed) return;
        brakes.Release(DateTimeOffset.UtcNow);
        ManualSpeed=true;
        pending.Remove("speed");
        openingAtCapSince=null;
        CatchUpWarning="";
        log.Write("follower_speed_manual", new { reason });
    }
    internal bool WaitingForVertical => verticalModeRequested.HasValue;
    private TargetEstimator? rememberedTarget;
    private bool rememberedCircle;
    public bool UsingRememberedData { get; private set; }
    public double RememberedAgeSeconds(DateTimeOffset now) => rememberedTarget?.Latest is { } t ? Math.Max(0, (now - t.SourceTime).TotalSeconds) : 0;
    private TargetEstimator GuidanceTarget(DateTimeOffset now)
    {
        var live = sim.Focus;
        var usable = live.Latest is { } t && (now - t.SourceTime).TotalSeconds is >= -1 and <= 2 && live.LastIssue == null
            && (live.GroundOrbitTarget != null || live.GroundSpeedKnots is > 40 && live.GroundTrackDegrees != null
                || Settings.CircleBelowFeet > 0 && t.AboveGroundFeet <= Settings.CircleBelowFeet);
        UsingRememberedData = Active && Settings.HoldLast && !Settings.Route && RememberedAgeSeconds(now)<=45 && !ResumeWhenTelemetryReturns && !usable && rememberedTarget != null
            && sim.OwnTitle == engagedAircraft && live.TargetId == engagedTarget && live.Name == engagedTargetName;
        return UsingRememberedData ? rememberedTarget!.ContinueAt(now, rememberedCircle) : live;
    }
    public FormationSettings Settings { get; set; } = new();
    public bool ApplySettings(FormationSettings settings)
    {
        if (!settings.Valid) return false;
        if (Active)
        {
            // Disabled axes must not leave readback timeouts behind. Still-enabled
            // axes keep their outstanding confirmations before issuing the new target.
            foreach (var axis in new[] { "speed", "heading", "altitude", "vs" })
            {
                var enabled = axis switch { "speed" => settings.Speed, "heading" => settings.Heading,
                    "altitude" => settings.Altitude, _ => settings.Altitude && settings.VerticalSpeed };
                if (!enabled) { pending.Remove(axis); initial.Remove(axis); }
            }
            if (!Settings.Altitude && settings.Altitude) initial["altitude"] = sim.Flight!.IndicatedAltitude;
            if ((!Settings.Altitude || !Settings.VerticalSpeed) && settings.Altitude && settings.VerticalSpeed)
                initial["vs"] = sim.Own!.VerticalSpeedFpm;
            if (!settings.Altitude || !settings.VerticalSpeed)
            { verticalModeRequested = null; ManualVertical = false; airspeedSample = null; climbCeiling = null; climbRecoverySince = null; lowSpeedClimbHold = false; }
        }
        if (Settings.Altitude != settings.Altitude) ManualAltitude=false;
        if (Settings.Speed != settings.Speed)
        {
            ManualSpeed=false;
            pending.Remove("speed");
            if (Readback is {} panel) engagedMach=panel.MachMode;
        }
        if (!settings.Speed || !settings.Assist) brakes.Release(DateTimeOffset.UtcNow);
        Settings = settings;
        sim.Focus.SampleLimit = settings.SmoothingSamples;
        sim.Focus.ReferencePosition = settings.AutoSmoothing ? sim.Own?.Position : null;
        if (!(settings.Speed || settings.Heading || settings.Altitude)) Stop("All autopilot outputs are off");
        log.Write("formation_settings_applied", new { Settings, Active });
        return true;
    }
    public GuidanceSolution? Preview { get; private set; }
    // The pilot can use geometry and flight data even if the vendor's
    // controls are unavailable. Keep both automatic entry points locked.
    public bool PilotOnly { get; private set; }
    public void SetPilotOnly(bool value)
    {
        if (PilotOnly == value) return;
        if (Active || WaitingForTelemetry) Stop("Read only");
        Preview = null;
        PilotOnly = value;
    }
    public bool Active { get; private set; }
    public string Status { get; private set; } = "Preview only — choose target and outputs, then ENGAGE";
    public bool IsPmdg => sim.Pmdg737Identified;
    public string Adapter => AircraftControls.Identify(sim.OwnTitle,IsPmdg) switch {
        AircraftPanel.Pmdg737=>"PMDG 737 SDK", AircraftPanel.Fenix=>"Fenix FCU · experimental", AircraftPanel.IniBuilds=>"iniBuilds FCU · experimental",
        AircraftPanel.UnsupportedPmdg=>"Unsupported PMDG", _=>"Standard SimConnect" };
    public AutopilotReadback? Readback => IsPmdg ? sim.PmdgState is { } p
        ? new(p.Speed >= 10 ? p.Speed : 0, p.Speed < 10 ? p.Speed : 0, p.Heading, p.Altitude, p.VerticalSpeed,
            p.Speed < 10, p.VerticalSelected, p.Powered, p.AtArmed, p.ReceivedAt) { AtArmSource = "PMDG 737 SDK", AltitudeHold=p.AltHold,MasterEngaged=p.Cmd } : null : sim.StandardState;
    internal bool Missing737Panel(DateTimeOffset now, int maxAgeSeconds = 2) => AircraftIdentification.CouldBe737(sim.OwnTitle) &&
        (Readback is not { Available: true } panel || now - panel.ReceivedAt > TimeSpan.FromSeconds(maxAgeSeconds));
    public string? BlockReason(DateTimeOffset now)
    {
        if (PilotOnly) return "Read only";
        var data = DataBlockReason(now);
        if (data != null) return data;
        if (sim.CameraActive) return "Stop the camera experiment before engaging";
        if (string.IsNullOrWhiteSpace(sim.OwnTitle)) return "Waiting for aircraft identification";
        if (Missing737Panel(now, 3)) return "No 737 MCP data";
        var read = Readback;
        if (read == null || now - read.ReceivedAt > TimeSpan.FromSeconds(3) || !read.Available) return "Autopilot readback unavailable";
        if (IsPmdg && sim.PmdgState is {} mcp)
        {
            if (mcp.DisengageBar || !mcp.Cmd) return "AP not confirmed. Check cockpit.";
            if (SpeedControl && !mcp.AtArmed) return "AT not confirmed. Check cockpit.";
            if (SpeedControl && mcp.SpeedBlank) return PilotAdvice.BlankSpeed;
            if (Settings.Heading && !mcp.HeadingSelected) return McpChecklist.Heading;
            if (!Settings.Assist && AltitudeControl && Settings.VerticalSpeed && mcp.Vnav) return McpChecklist.Vertical;
        }
        else if (Settings.Assist && (!read.MasterEngaged || SpeedControl && (!read.AtArmKnown || !read.AtArmed)))
            return "Confirm AP and autothrottle arm before continuing";
        if (Settings.VerticalSpeed && Settings.Altitude && !IsPmdg && !read.MasterEngaged) return "Automatic height matching requires the aircraft autopilot engaged";
        if (Settings.VerticalSpeed && Settings.Altitude && !IsPmdg && !read.VsMode && !read.AltitudeHold && verticalModeRequested == null)
            return "Select V/S or altitude hold in the aircraft, or uncheck automatic V/S";
        if (SpeedControl && ((read.MachMode && read.Mach is < 0.1 or > 1) || (!read.MachMode && read.Ias is < 30 or > 650))) return "Invalid speed selector readback";
        if (!new[] { read.Ias, read.Mach, read.Heading, read.Altitude, read.Vs }.All(double.IsFinite)) return "Invalid autopilot selector data";
        return null;
    }
    public string? DataBlockReason(DateTimeOffset now)
    {
        if (!PilotOnly)
        {
            if (AircraftControls.Identify(sim.OwnTitle,IsPmdg)==AircraftPanel.UnsupportedPmdg) return "Unsupported PMDG family. Select the 737 NG3 adapter aircraft.";
            if (sim is SimConnectManager native)
            {
                string? issue=native.AdapterBlock(ManualSpeed ? Settings with { Speed=false } : Settings);
                if (issue=="Select speed on the FCU" && Active && OtherOutputs)
                {
                    ReleaseSpeed(issue);
                    issue=native.AdapterBlock(Settings with { Speed=false });
                }
                if (issue!=null) return issue;
            }
        }
        var focus = GuidanceTarget(now);
        if (!sim.Connected || sim.Own == null || sim.Flight == null) return "Waiting for own-aircraft telemetry";
        if (sim.Paused || sim.Flight.SimRate != 1) return "Requires unpaused flight at 1× simulation rate";
        if (!Settings.Valid || !(Settings.Speed || Settings.Heading || Settings.Altitude)) return "Choose outputs and valid limits";
        if (now - sim.Own.ReceivedAt > TimeSpan.FromSeconds(2) || now - sim.Flight.ReceivedAt > TimeSpan.FromSeconds(2)) return "Own telemetry delayed";
        // A stationary aircraft is normal on the ground. Explain the flight requirement
        // before applying airspeed checks that are only meaningful once airborne.
        if (!double.IsFinite(sim.Flight.OnGround)) return "Waiting for valid on-ground status from MSFS";
        if (sim.Flight.OnGround != 0) return "Take off and climb to at least 500 ft above ground before following";
        if (!double.IsFinite(sim.Flight.AboveGround)) return "Waiting for valid height above ground from MSFS";
        if (sim.Flight.AboveGround < 500) return $"Climb to at least 500 ft above ground before following (currently {sim.Flight.AboveGround:F0} ft)";
        if (sim.Flight.ValidationIssue is { } flightIssue) return flightIssue;
        if (PilotOnly && sim.Flight.StallWarning) return "Stall warning. Flight suggestions paused.";
        if (!sim.Own.Position.IsValid) return "Waiting for valid own-aircraft position from MSFS";
        foreach (var (value, name) in new (double, string)[] {
            (sim.Own.GroundSpeedKnots, "ground speed"), (sim.Own.TrueTrack, "ground track"),
            (sim.Own.IndicatedSpeedKnots, "indicated airspeed"), (sim.Own.VerticalSpeedFpm, "vertical speed") })
            if (!double.IsFinite(value)) return $"Waiting for valid {name} from MSFS";
        if (sim.Own.IndicatedSpeedKnots < 20) return $"Following requires indicated airspeed of at least 20 kt (currently {sim.Own.IndicatedSpeedKnots:F0} kt)";
        if (focus.Latest == null || (now - focus.Latest.SourceTime).TotalSeconds is < -1 or > 2) return "Target data delayed or unavailable";
        if (focus.LastIssue != null) return "Filtering multiplayer position anomaly";
        if (Settings.CircleBelowFeet > 0 && !focus.TrustedGroundStatus)
            return "Altitude circling requires height data from a WingMan lead";
        if (Settings.CircleBelowFeet > 0 && !focus.Latest.IsOnGround && focus.Latest.AboveGroundFeet == null)
            return "Lead height unavailable: update the lead's WingMan or disable altitude circling";
        if (focus.GroundOrbitTarget != null || Settings.CircleBelowFeet > 0 && focus.Latest.AboveGroundFeet <= Settings.CircleBelowFeet + 100)
        {
            if (Settings.CircleBelowFeet == 0 && Settings.AboveNm <= 0) return "Lead is on the ground: set Above to a positive height to circle";
        }
        else if (focus.GroundSpeedKnots is not > 40 || focus.GroundTrackDegrees == null) return "Acquiring target flight motion";
        if (sim.Own.Position.DistanceNm(new(focus.Latest.Latitude, focus.Latest.Longitude, 0)) > 100) return "Target beyond 100 NM";
        if (!CanRebuildRoute && Settings.Route && Settings.BehindNm > focus.Trail.Length && focus.GroundOrbitTarget==null
            && !(Settings.CircleBelowFeet>0 && focus.Latest.AboveGroundFeet<=Settings.CircleBelowFeet))
            return $"Building route · {focus.Trail.Length:F2} / {Settings.BehindNm:F2} NM";
        return null;
    }
    public void Engage(DateTimeOffset now)
    {
        var reason = BlockReason(now);
        if (reason != null) { Status = reason; log.Write("follower_engage_blocked", new { reason }); return; }
        if (!WaitingForTelemetry) { ManualSpeed=ManualAltitude=false; brakes.Reset(now); }
        guidance.Reset(); pending.Clear(); verticalModeRequested = null; ManualVertical=false; lastTick = now.AddSeconds(-1);
        openingAtCapSince = null; CatchUpWarning = ""; airspeedSample = null; climbCeiling = null; climbRecoverySince = null;
        lowSpeedClimbHold = false; belowDesignSpeedSince = null; DesignSpeedAdvisory = "";
        rememberedTarget = null; UsingRememberedData = false;
        engagedAircraft = sim.OwnTitle; engagedMach = Readback!.MachMode;
        engagedTarget = sim.Focus.TargetId; engagedTargetName = sim.Focus.Name; WaitingForTelemetry = false;
        initial.Clear();
        initial["altitude"] = sim.Flight!.IndicatedAltitude;
        initial["vs"] = sim.Own!.VerticalSpeedFpm;
        Active = true; Status = "ENGAGED — updating selected outputs";
        log.Write("follower_engaged", new { target = sim.Focus.Name, sim.Focus.TargetId, Adapter, Settings });
    }
    public void Stop(string reason)
    {
        brakes.Release(DateTimeOffset.UtcNow);
        if (Active) log.Write("follower_stopped", new { reason, policy = "No further commands; last selected values and pilot modes retained" });
        Active = false; ManualSpeed=ManualAltitude=false; WaitingForTelemetry = false; pending.Clear(); initial.Clear(); verticalModeRequested = null; ManualVertical=false; Status = reason;
        Preview=null;
        rememberedTarget = null; UsingRememberedData = false;
        openingAtCapSince = null; CatchUpWarning = ""; belowDesignSpeedSince = null; DesignSpeedAdvisory = "";
    }
    public void TelemetryLost(string reason)
    {
        brakes.Release(DateTimeOffset.UtcNow);
        if (Active && Settings.HoldLast && !Settings.Route && !ResumeWhenTelemetryReturns && rememberedTarget != null && (reason.StartsWith("Lead ") || reason.StartsWith("WingMan ")))
        { UsingRememberedData = true; Status = "Continuing with last lead data: " + reason; return; }
        var resume = ResumeWhenTelemetryReturns && (Active || WaitingForTelemetry);
        var manual=ManualSpeed; var manualAlt=ManualAltitude;
        Stop(reason);
        if (!resume) return;
        ManualSpeed=manual; ManualAltitude=manualAlt;
        WaitingForTelemetry = true; Preview = null;
        Status = "Waiting to resume: " + reason;
        log.Write("follower_waiting_for_telemetry", new { reason, target = engagedTarget, name = engagedTargetName });
    }
    private bool TelemetryUnavailable(DateTimeOffset now) => !sim.Connected || sim.Own == null || sim.Flight == null
        || now - sim.Own.ReceivedAt > TimeSpan.FromSeconds(2) || now - sim.Flight.ReceivedAt > TimeSpan.FromSeconds(2)
        || sim.Focus.Latest == null || (now - sim.Focus.Latest.SourceTime).TotalSeconds is < -1 or > 2
        || sim.Focus.LastIssue != null || (sim.Focus.GroundOrbitTarget == null && !(Settings.CircleBelowFeet > 0 && sim.Focus.Latest.AboveGroundFeet <= Settings.CircleBelowFeet)
            && (sim.Focus.GroundSpeedKnots == null || sim.Focus.GroundTrackDegrees == null));
    private bool StopClimbForStall(DateTimeOffset now)
    {
        if (!sim.Connected || sim.Paused || sim.OwnTitle != engagedAircraft
            || sim.Flight is not { StallWarning: true, SimRate: 1, OnGround: 0 } flight
            || now - flight.ReceivedAt > TimeSpan.FromSeconds(2)) return false;
        lowSpeedClimbHold = true;
        climbCeiling = null;
        climbRecoverySince = null;
        if (Readback is not { VsMode: true, Available: true } read || now - read.ReceivedAt > TimeSpan.FromSeconds(3)
            || (IsPmdg ? sim.PmdgState?.Cmd != true : !read.MasterEngaged)) return true;
        var outstanding = pending.TryGetValue("vs", out var previous);
        if (outstanding && previous.Value == 0) return true;
        if (read.Vs > 0 || outstanding && previous.Value > 0)
        {
            initial["vs"] = 0;
            Command("vs", 0, now, () => sim.SendSelection("vs", 0, false, IsPmdg));
            log.Write("climb_stopped_on_stall_warning");
        }
        return true;
    }

    private (double Rate, string Notice) LimitVerticalSpeed(GuidanceSolution solution, OwnTelemetry air,
        FlightTelemetry flight, AutopilotReadback read, DateTimeOffset now)
    {
        var ias = air.IndicatedSpeedKnots;
        var initialSample = airspeedSample == null;
        var interval = initialSample ? 0 : (air.ReceivedAt - airspeedSample!.Value.At).TotalSeconds;
        var freshTrend = interval is >= 2 and <= 5;
        var trend = freshTrend ? (ias - airspeedSample!.Value.Ias) / interval : 0;
        if (initialSample || interval >= 2) airspeedSample = (air.ReceivedAt, ias);

        if (flight.StallWarning && solution.VerticalSpeedFpm >= 0)
            return (0, "Climb stopped: simulator stall warning");
        if (solution.VerticalSpeedFpm < 0 && (ias > solution.IasCap - 5 || flight.Mach > solution.MachCap))
            return (0, "Descent paused to protect the configured maximum speed");
        if (solution.VerticalSpeedFpm <= 0) return (solution.VerticalSpeedFpm, "");

        var climbFloor = solution.Mode == "CIRCLE" && Settings.CircleIas > 0
            ? Math.Min(Settings.MinIas + 5, solution.Ias - 5) : Settings.MinIas + 5;
        if (ias < climbFloor || lowSpeedClimbHold && ias < climbFloor + 3)
        {
            lowSpeedClimbHold = true; climbCeiling = null; climbRecoverySince = null;
            return (0, "Climb paused at the minimum airspeed margin");
        }
        lowSpeedClimbHold = false;

        var calibration = Math.Clamp(ias / GuidanceController.Cas(flight.Mach, flight.AmbientPressure), .8, 1.2);
        var selectedIas = read.MachMode && read.Mach is >= .1 and <= 1
            ? GuidanceController.Cas(read.Mach, flight.AmbientPressure) * calibration
            : !read.MachMode && read.Ias is >= 30 and <= 650 ? read.Ias : solution.Ias;
        var shortfall = Math.Min(selectedIas, solution.IasCap) - ias;
        // The NG3 can be at its climb thrust limit with levers around 88%.
        // Require an actual loss below the selected speed, not just lever position.
        var powerLimited=IsPmdg && flight.ThrottlePercent>=80 &&
            (climbCeiling!=null || freshTrend && trend<-.35 && shortfall>=5 && air.VerticalSpeedFpm>300);
        var highThrottle = powerLimited || flight.ThrottlePercent >= 95 || flight.ThrottlePercent >= 90 && !UsingRememberedData
            && solution.Mode != "CIRCLE" && sim.Focus.Latest?.ThrottlePercent >= 95 && solution.OpeningKnots <= 3;
        if (!highThrottle)
        {
            climbCeiling = null; climbRecoverySince = null;
            return (solution.VerticalSpeedFpm, "");
        }

        var losingSpeed = freshTrend && trend < -.35 && shortfall > -3;
        var lowOnPower = (freshTrend || initialSample) && shortfall > 5 && trend <= .25;
        if (losingSpeed || lowOnPower)
        {
            var currentClimb = read.VsMode ? read.Vs : air.VerticalSpeedFpm;
            var baseline = climbCeiling ?? Math.Min(solution.VerticalSpeedFpm, Math.Max(0, currentClimb));
            var reduction=powerLimited && losingSpeed && trend<=-.8 && baseline>1200 ? 600 : 200;
            climbCeiling = Math.Max(0, baseline - reduction);
            climbRecoverySince = null;
        }
        else if (climbCeiling is { } ceiling && freshTrend)
        {
            var recovered = shortfall <= 3 && trend >= -.15 && ias >= climbFloor + 3;
            climbRecoverySince = recovered ? climbRecoverySince ?? now : null;
            if (now - climbRecoverySince >= TimeSpan.FromSeconds(4))
                climbCeiling = ceiling + 100 >= solution.VerticalSpeedFpm ? null : ceiling + 100;
        }

        return climbCeiling is { } limit && limit < solution.VerticalSpeedFpm
            ? (limit, limit == 0 ? "Climb paused while airspeed recovers" : "Climb rate reduced while airspeed recovers")
            : (solution.VerticalSpeedFpm, "");
    }

    public void Tick(DateTimeOffset now)
    {
        brakes.Observe(now);
        if (brakes.Deployed && (!AutoBrake || !brakes.Eligible(now,Settings.MinIas) ||
            sim.Focus.LastIssue!=null || sim.Focus.Latest is not {} sample ||
            (now-sample.SourceTime).TotalSeconds is < -1 or >2))
            brakes.Release(now);
        // A stall warning concerns our aircraft. An interrupted lead feed must not leave
        // a positive V/S selected until the next formation update.
        var stallWarning = Active && AltitudeControl && Settings.VerticalSpeed && StopClimbForStall(now);
        if (now - lastTick < TimeSpan.FromSeconds(sim.Focus.FastTelemetry || WaitingForTelemetry ? 0.2 : 1)) return;
        var dt = Math.Clamp((now - lastTick).TotalSeconds, 0.1, 2); lastTick = now;
        sim.Focus.SampleLimit = Settings.SmoothingSamples;
        sim.Focus.ReferencePosition = Settings.AutoSmoothing ? sim.Own?.Position : null;
        if (WaitingForTelemetry)
        {
            // Identity/mode changes and explicit stops must never become an automatic restart.
            if ((sim.OwnTitle.Length > 0 && sim.OwnTitle != engagedAircraft)
                || sim.Focus.TargetId != engagedTarget || sim.Focus.Name != engagedTargetName
                || (SpeedControl && Readback is { } readback && now - readback.ReceivedAt < TimeSpan.FromSeconds(3) && readback.MachMode != engagedMach))
            { Stop("Aircraft, target or speed mode changed — enable Follow user again"); return; }
            var blocked = BlockReason(now);
            if (blocked != null) { Preview = null; Status = "Waiting to resume: " + blocked; return; }
            Engage(now);
            log.Write("follower_resumed_after_telemetry", new { target = engagedTarget, name = engagedTargetName });
        }
        // Brief server anomalies freeze outputs. No extrapolated commands, no abrupt slowdown from frozen coordinates.
        var guidanceTarget = GuidanceTarget(now);
        var targetAge = sim.Focus.Latest == null ? double.PositiveInfinity : (now - sim.Focus.Latest.SourceTime).TotalSeconds;
        if (!UsingRememberedData && Active && sim.Connected && !sim.Paused && sim.Own != null && sim.Flight is { SimRate: 1 }
            && now - sim.Own.ReceivedAt < TimeSpan.FromSeconds(2) && now - sim.Flight.ReceivedAt < TimeSpan.FromSeconds(2)
            && targetAge <= 5 && (targetAge > 2 || sim.Focus.LastIssue != null))
        {
            Preview = null; openingAtCapSince = null; CatchUpWarning = ""; belowDesignSpeedSince = null; DesignSpeedAdvisory = "";
            Status = stallWarning ? "DATA HOLD — climb stopped on simulator stall warning" : "DATA HOLD — MCP values frozen while target motion recovers";
            // Preserve outstanding readback checks. A traffic anomaly must not hide an unsupported selector write.
            return;
        }
        var reason = DataBlockReason(now);
        if (reason != null) { Preview = null; if (Active) { if (TelemetryUnavailable(now)||reason.StartsWith("Building route",StringComparison.Ordinal)) TelemetryLost(reason); else Stop(reason); } return; }
        // Preserve the requested route and keep collecting real track points.
        // On an already engaged flight only, steer to the formation slot while
        // a short trail rebuilds. All normal live data checks still apply.
        var effective=Settings;
        if (Settings.Route && CanRebuildRoute && Settings.BehindNm>guidanceTarget.Trail.Length)
            effective=Settings with { Route=false };
        var wasFallback=RouteFallback;
        try { Preview = guidance.Calculate(sim.Own!, sim.Flight!, guidanceTarget, effective, now,
            AutoBrake && brakes.CanCloseFaster(now,Settings.MinIas)); }
        catch (InvalidOperationException ex) { Preview = null; if (Active) Stop(ex.Message); else Status = ex.Message; return; }
        if (wasFallback!=RouteFallback)
            log.Write("route_rebuilding",new {formation=RouteFallback, guidanceTarget.Trail.Length, Settings.BehindNm});
        if (Active && !UsingRememberedData && sim.Focus.TrustedGroundStatus)
        { rememberedTarget = sim.Focus.Snapshot(); rememberedCircle = Preview.Mode == "CIRCLE"; }
        if (UsingRememberedData)
        {
            var memory = $"LAST KNOWN DATA · {RememberedAgeSeconds(now):F0}s old · " + (rememberedCircle ? "holding circle centre" : "projecting last course/speed; altitude held");
            Preview = Preview with { Limit = string.Join(" · ", new[] { memory, Preview.Limit }.Where(x => x.Length > 0)) };
        }
        var maxAltitude=AircraftControls.Ceiling(sim.OwnTitle,IsPmdg,Settings.AltitudeCeiling);
        if (Preview.AltitudeFeet > maxAltitude)
        {
            var error = maxAltitude - sim.Flight!.IndicatedAltitude;
            Preview = Preview with { AltitudeFeet = maxAltitude, VerticalErrorFeet = error,
                VerticalSpeedFpm = Math.Clamp(error * 1.5, -Settings.MaxVs, Settings.MaxVs),
                Limit = $"Altitude capped at {maxAltitude.ToString("N0",System.Globalization.CultureInfo.InvariantCulture)} ft; requested height is unreachable" };
        }
        if (!Active) return;
        // A mode change invalidates only the outstanding speed command. In
        // particular a pilot flying speed manually may switch freely to Mach.
        if (sim.OwnTitle==engagedAircraft && Readback is { Available:true } panel &&
            (now-panel.ReceivedAt).TotalSeconds is >=0 and <=3)
        {
            if (panel.MachMode!=engagedMach)
            {
                if (SpeedControl && OtherOutputs) ReleaseSpeed("IAS/Mach mode changed");
                if (!SpeedControl) engagedMach=panel.MachMode;
            }
            if (SpeedControl && OtherOutputs && !IsPmdg && Settings.Assist && panel.MasterEngaged &&
                (!panel.AtArmKnown || !panel.AtArmed)) ReleaseSpeed("A/T unavailable");
            if (SpeedControl && OtherOutputs && IsPmdg && sim.PmdgState is {Cmd:true,DisengageBar:false} mcp &&
                (!mcp.AtArmed || mcp.SpeedBlank))
                ReleaseSpeed("PMDG speed window or A/T unavailable");
        }
        reason = BlockReason(now);
        if (reason != null)
        {
            brakes.Release(now);
            if (IsPmdg && McpChecklist.WaitingForPilot(reason) && sim.OwnTitle==engagedAircraft &&
                sim.Focus.TargetId==engagedTarget && sim.Focus.Name==engagedTargetName)
            {
                // Manual mode selection can close an MCP window. Keep the pilot's
                // request, freeze writes and require a fresh panel before continuing.
                pending.Clear(); initial["vs"]=sim.Own!.VerticalSpeedFpm;
                Preview=null; Status=McpChecklist.Wait; return;
            }
            if (Readback == null || now - Readback.ReceivedAt > TimeSpan.FromSeconds(3)) TelemetryLost(reason);
            else Stop(reason);
            return;
        }
        if (sim.OwnTitle != engagedAircraft || Readback!.MachMode != engagedMach) { Stop("Aircraft or speed mode changed — review and re-engage"); return; }
        var (verticalSpeed, verticalNotice) = AltitudeControl && Settings.VerticalSpeed
            ? LimitVerticalSpeed(Preview, sim.Own!, sim.Flight!, Readback!, now) : (Preview.VerticalSpeedFpm, "");
        if (AutoBrake && verticalNotice.Length==0 && !ManualAltitude)
        {
            var panelSpeed=Readback!.MachMode ? GuidanceController.Cas(Readback.Mach,sim.Flight!.AmbientPressure) *
                Math.Clamp(sim.Own!.IndicatedSpeedKnots/GuidanceController.Cas(sim.Flight.Mach,sim.Flight.AmbientPressure),.8,1.2)
                : Readback.Ias;
            var limited=brakes.Update(now,Preview,panelSpeed,Settings.MinIas,
                AltitudeControl && Settings.VerticalSpeed && Readback.VsMode);
            if (brakes.SlowerDescent && limited>verticalSpeed)
            { verticalSpeed=limited; verticalNotice="Slowing descent"; }
        }
        else brakes.Release(now);
        var protectiveLimit = verticalNotice.Length > 0;
        if (protectiveLimit)
            Preview = Preview with { VerticalSpeedFpm = verticalSpeed,
                Limit = string.Join(" · ", new[] { Preview.Limit, verticalNotice }.Where(x => x.Length > 0)) };
        var read = Readback!; var solution = Preview;
        var flight = sim.Flight!;
        var reference = flight.StallSpeed * 1.3;
        var belowReference = flight.Flaps == 0 && (flight.EffectiveFlapIndex ?? 0) == 0 && flight.StallSpeed > 0
            && sim.Own!.IndicatedSpeedKnots < reference - 5;
        belowDesignSpeedSince = belowReference ? belowDesignSpeedSince ?? now : null;
        DesignSpeedAdvisory = now - belowDesignSpeedSince >= TimeSpan.FromSeconds(8)
            ? $"Measured IAS is below the clean design-speed reference ({reference:F0} kt)." : "";
        var openingAtCap = SpeedControl && !UsingRememberedData && solution.CatchUpCap.Length > 0
            && solution.AlongErrorNm > .15 && solution.RangeOpeningKnots > 3 && sim.Own!.IndicatedSpeedKnots >= solution.IasCap - 3;
        openingAtCapSince = openingAtCap ? openingAtCapSince ?? now : null;
        CatchUpWarning = now - openingAtCapSince >= TimeSpan.FromSeconds(5)
            ? $"{solution.CatchUpCap} reached. The lead is still pulling away." : "";
        // The 737 changes from V/S to altitude capture before it reaches the
        // selector. Leave it alone while it converges on the correct altitude.
        var followAltitude = IsPmdg && AltitudeControl && Settings.VerticalSpeed && Settings.Assist &&
            !UsingRememberedData && solution.Mode!="CIRCLE" && !protectiveLimit
            ? MovingAltitude(solution, flight, read.Altitude, guidanceTarget.VerticalSpeedFpm, maxAltitude)
            : solution.AltitudeFeet;
        bool movingAltitude = followAltitude!=solution.AltitudeFeet;
        bool capturing = !movingAltitude && IsPmdg && Settings.VerticalSpeed && !read.VsMode &&
            Math.Abs(read.Altitude-solution.AltitudeFeet)<=110 &&
            (Math.Abs(read.Altitude-flight.IndicatedAltitude)<=80 && Math.Abs(solution.VerticalErrorFeet)<=40 ||
            Math.Abs(sim.Own!.VerticalSpeedFpm)>150 &&
            Math.Sign(read.Altitude-flight.IndicatedAltitude)==Math.Sign(sim.Own.VerticalSpeedFpm) &&
            Math.Abs(read.Altitude-flight.IndicatedAltitude)<=Math.Max(200,Math.Abs(sim.Own.VerticalSpeedFpm)*.35));
        if (AltitudeControl && Settings.VerticalSpeed)
        {
            if (read.VsMode || capturing)
            {
                if (verticalModeRequested!=null) initial["vs"]=sim.Own!.VerticalSpeedFpm;
                verticalModeRequested = null; ManualVertical=false;
            }
            else if (verticalModeRequested.HasValue && now - verticalModeRequested > TimeSpan.FromSeconds(5))
            {
                if (!IsPmdg) { Stop($"{Adapter} did not confirm V/S mode"); return; }
                // Do not repeatedly press a toggle. Ask for manual confirmation
                // while leaving confirmed speed and heading axes available.
                if (!ManualVertical) log.Write("mcp_vs_manual",new {read.Altitude,flight.IndicatedAltitude});
                ManualVertical=true;
            }
            if (!read.VsMode)
            {
                // A blank V/S window can contain a signed sentinel, not a rejected command.
                pending.Remove("vs");
                if (Math.Abs(solution.VerticalErrorFeet)<=40)
                { verticalModeRequested=null; ManualVertical=false; }
            }
            // ALT HOLD/capture may legitimately replace V/S near the slot. Re-enter V/S only when a height correction is needed.
        }
        var current = new Dictionary<string, double> { ["speed"] = read.MachMode ? read.Mach : read.Ias,
            ["heading"] = read.Heading, ["altitude"] = read.Altitude, ["vs"] = read.Vs };
        bool altitudeConfirmed=false;
        foreach (var (axis, expected) in pending.ToArray())
        {
            if (read.ReceivedAt <= expected.Sent) continue;
            var error = axis == "heading" ? Math.Abs(FormationGeometry.Angle(current[axis] - expected.Value)) : Math.Abs(current[axis] - expected.Value);
            var tolerance = axis == "speed" && read.MachMode ? 0.004 : axis is "altitude" or "vs" ? 1 : 0.25;
            if (error <= tolerance)
            {
                if (axis=="altitude") altitudeConfirmed=true;
                pending.Remove(axis);
            }
            else if (now - expected.Sent > TimeSpan.FromSeconds(5))
            {
                if (axis is "altitude" or "vs" && ManualAltitude) continue;
                if (axis is "altitude" or "vs" && AltitudeCommandFailed($"{axis} not confirmed: expected {expected.Value}, read {current[axis]}")) continue;
                if (axis=="speed" && OtherOutputs)
                {
                    ReleaseSpeed("Speed selector not confirmed");
                    continue;
                }
                Stop($"{axis} command not confirmed — aircraft may require a custom interface or pilot changed the selector");
                return;
            }
        }
        if (SpeedControl && !pending.ContainsKey("speed") && now - lastSpeedWrite >= TimeSpan.FromSeconds(1))
        {
            var units = read.MachMode ? 100 : 1;
            var cap = Math.Floor((read.MachMode ? solution.MachCap : solution.IasCap) * units + 1e-4);
            var desired = Math.Min(cap, Math.Round((read.MachMode ? solution.Mach : solution.Ias) * units));
            var selected = Math.Round((read.MachMode ? read.Mach : read.Ias) * units);
            var fastCatchUp = solution.CatchUpCap.Length > 0 && solution.AlongErrorNm >= 2 && solution.OpeningKnots >= -3;
            var respondingToSpeedChange = Math.Abs(solution.OpeningKnots) >= 8;
            var step = (read.MachMode ? 1 : 3) * (respondingToSpeedChange ? 2 : 1);
            var value = Math.Min(cap, fastCatchUp ? desired : Slew(selected, desired, step));
            if (Math.Abs(value - selected) >= (read.MachMode || value == cap || Settings.BehindNm <= .3 ? 1 : 2) || selected > cap)
            {
                lastSpeedWrite = now;
                try { Command("speed", value / units, now, () => sim.SendSelection("speed", value / units, read.MachMode, IsPmdg)); }
                catch (InvalidOperationException ex) when (OtherOutputs)
                {
                    // A transport failure is an IOException and must still reach the reconnect handler.
                    ReleaseSpeed(ex.Message);
                }
            }
        }
        if (Settings.Heading && !pending.ContainsKey("heading") && now - lastHeadingWrite >= TimeSpan.FromSeconds(1))
        {
            var change = FormationGeometry.Angle(Math.Round(solution.MagneticHeading) - read.Heading);
            if (Math.Abs(change) >= 1)
            {
                var value = FormationGeometry.Normalize(Math.Round(read.Heading + Math.Clamp(change, -5, 5)));
                lastHeadingWrite = now;
                Command("heading", value, now, () => sim.SendSelection("heading", value, false, IsPmdg));
            }
        }
        // Give the confirmed selector a tick to start V/S even when the lead
        // keeps climbing. A new ALT write every tick would starve mode entry.
        bool readyForVs = IsPmdg && altitudeConfirmed && Settings.VerticalSpeed && !read.VsMode &&
            (read.Altitude-flight.IndicatedAltitude)*Math.Sign(solution.VerticalSpeedFpm)>=50;
        if (AltitudeControl && !capturing && !readyForVs && !pending.ContainsKey("altitude"))
        {
            var targetAltitude = followAltitude;
            var correctingHeight = Settings.VerticalSpeed && Math.Abs(solution.VerticalErrorFeet) > 40
                && Math.Abs(solution.VerticalSpeedFpm) >= 100 && Math.Sign(solution.VerticalSpeedFpm) == Math.Sign(solution.VerticalErrorFeet);
            if (correctingHeight && !movingAltitude)
            {
                // Leave room for V/S to reach the slot before a coarse ALT selector captures.
                targetAltitude = Math.Clamp(solution.VerticalErrorFeet > 0
                    ? Math.Ceiling(targetAltitude / 100) * 100 : Math.Floor(targetAltitude / 100) * 100, 0, maxAltitude);
                if (Settings.Assist && (targetAltitude-flight.IndicatedAltitude)*Math.Sign(solution.VerticalSpeedFpm)<100)
                    targetAltitude = Math.Clamp((Math.Round(flight.IndicatedAltitude/100)+Math.Sign(solution.VerticalSpeedFpm))*100,0,maxAltitude);
            }
            if (!(Settings.VerticalSpeed && read.VsMode && Math.Abs(solution.VerticalErrorFeet) <= 15
                && Math.Abs(read.Altitude - targetAltitude) <= 100))
            {
                // On a 737 a stepping ALT bug just 200 ft away immediately
                // captures ALT HOLD and knocks out V/S. Select the destination
                // first and limit the climb with V/S, not a moving ALT limit.
                var value = Math.Min(maxAltitude, IsPmdg && Settings.VerticalSpeed
                    ? Math.Round(targetAltitude/100)*100
                    : RampSelection("altitude", read.Altitude, targetAltitude, 200 * dt));
                if (Math.Abs(value - read.Altitude) >= 1)
                    Command("altitude", value, now, () => sim.SendSelection("altitude", value, false, IsPmdg));
            }
        }
        if (AltitudeControl && Settings.VerticalSpeed && read.VsMode && !pending.ContainsKey("vs"))
        {
            // The NG3 copies actual flight motion into its V/S window at entry.
            // Do not command several seconds of descent when a climb is needed
            // (or vice versa). Slew away from zero in the requested direction.
            if (IsPmdg && Math.Abs(solution.VerticalErrorFeet)>40 &&
                solution.VerticalErrorFeet*solution.VerticalSpeedFpm>0 &&
                initial.GetValueOrDefault("vs",read.Vs)*solution.VerticalSpeedFpm<0)
                initial["vs"]=0;
            var value = RampSelection("vs", read.Vs, solution.VerticalSpeedFpm, 200 * dt);
            if (protectiveLimit)
            {
                var ceiling = Math.Floor(solution.VerticalSpeedFpm / 100) * 100;
                value = solution.VerticalSpeedFpm == 0 ? 0 : solution.VerticalSpeedFpm<0
                    ? Math.Max(value,ceiling) : Math.Min(value, ceiling);
                initial["vs"] = value;
            }
            if (Math.Abs(value - read.Vs) >= 1)
                Command("vs", value, now, () => sim.SendSelection("vs", value, false, IsPmdg));
        }
        if (AltitudeControl && Settings.VerticalSpeed && !read.VsMode && !capturing && verticalModeRequested == null
            && (movingAltitude || Math.Abs(solution.VerticalErrorFeet) > 40) && Math.Abs(solution.VerticalSpeedFpm) >= 100
            && (!IsPmdg || !pending.ContainsKey("altitude"))
            && (read.Altitude - flight.IndicatedAltitude) * Math.Sign(solution.VerticalSpeedFpm) >= 50)
        {
            // Let normal ALT capture/hold settle. Once a new height is needed,
            // first move the altitude selector away from the aircraft, then enter V/S.
            // Re-seed the ramp from actual flight motion instead of the old climb rate.
            initial["vs"] = sim.Own!.VerticalSpeedFpm; pending.Remove("vs");
            if (IsPmdg) sim.RequestPmdgVs(); else sim.RequestStandardVs();
            verticalModeRequested = now;
            log.Write("vertical_mode_requested", new { mode = Adapter, solution.VerticalErrorFeet });
        }
        Status = $"ENGAGED · {solution.Mode} · {Adapter}" + (ManualVertical ? " · "+McpChecklist.Vertical : verticalModeRequested != null ? " · waiting for V/S" : "")
            + (solution.Limit.Length > 0 ? " · " + solution.Limit : "");
        log.Write("guidance_output", new { solution, pending = pending.Keys.ToArray() });
    }
    // Only extend the MCP window for a moving lead. The vertical speed loop
    // always aims at the real slot. Restore normal capture when the lead levels.
    internal static double MovingAltitude(GuidanceSolution solution, FlightTelemetry flight,
        double selected, double? leadVs, double ceiling)
    {
        var target=solution.AltitudeFeet;
        if (leadVs is not double vs || !double.IsFinite(vs) || Math.Abs(vs)<300 ||
            Math.Abs(solution.VerticalSpeedFpm)<200 || Math.Sign(vs)!=Math.Sign(solution.VerticalSpeedFpm))
            return target;
        var direction=Math.Sign(vs);
        var current=flight.IndicatedAltitude;
        var gap=(target-current)*direction;
        if (gap is < -40 or >= 2000) return target;
        // Never extend a descent into the last 2,000 ft AGL.
        if (direction<0 && flight.AboveGround<4000) return target;
        var room=(selected-current)*direction;
        if (room is >=1200 and <=2100 && room>=gap && selected<=ceiling) return selected;
        return Math.Clamp(Math.Round(current/100)*100+direction*2000,0,Math.Floor(ceiling/100)*100);
    }
    private void Command(string axis, double value, DateTimeOffset now, Action send)
    { send(); if (axis is not ("altitude" or "vs")) initial.Remove(axis); pending[axis] = (value, now); }
    private double RampSelection(string axis, double current, double desired, double step)
    {
        // Preserve sub-100-unit movement between 5 Hz updates. Restarting at the
        // rounded readback each time can round every 40-unit step back to zero.
        var continuous = Slew(initial.GetValueOrDefault(axis, current), desired, step);
        initial[axis] = continuous;
        return Math.Round(continuous / 100) * 100;
    }
    internal static double Slew(double current, double desired, double step) => current + Math.Clamp(desired - current, -step, step);
}
