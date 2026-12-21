namespace EscortPlane2024;

internal static class VerticalModeTests
{
    public static void Run(Diagnostics log, Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var s = new FormationSettings(MinIas: 150, MaxIas: 350, VerticalSpeed: true);
        var session = new FollowerTests.Session(now);
        session.StandardState = session.StandardState! with { VsMode = false, AltitudeHold = true };
        var controller = new FollowerController(session, log) { Settings = s };
        controller.Engage(now); controller.Tick(now);
        check(controller.Active && session.ModeRequests == 0 && session.Outputs.All(o => o.Axis != "vs"),
            "Stock altitude hold remains active at the requested height without reselecting V/S");
        controller.ApplySettings(s with { AboveNm = 0.2 });
        session.Refresh(now.AddSeconds(1), 1); controller.Tick(now.AddSeconds(1));
        check(session.ModeRequests == 0 && session.StandardState.Altitude > 10000,
            "Stock climb first sets a new altitude before requesting V/S");
        session.Refresh(now.AddSeconds(2), 2); controller.Tick(now.AddSeconds(2));
        check(controller.Active && session.ModeRequests == 1,
            "Stock climb reselects V/S after the new altitude selector is observed");
        session.Refresh(now.AddSeconds(3), 3); controller.Tick(now.AddSeconds(3));
        check(session.Outputs.Any(o => o.Axis == "vs" && o.Value > 0) && session.ModeRequests == 1,
            "Stock V/S commands begin after mode confirmation and do not toggle repeatedly");
        controller.ApplySettings(s); session.StandardState = session.StandardState! with { VsMode = false, AltitudeHold = true };
        session.Refresh(now.AddSeconds(4), 4); controller.Tick(now.AddSeconds(4));
        check(controller.Active && session.ModeRequests == 1, "Returning to altitude hold does not stop following");
        controller.ApplySettings(s with { AboveNm = -0.2 });
        for (var i = 5; i <= 12; i++) { session.Refresh(now.AddSeconds(i), i); controller.Tick(now.AddSeconds(i)); }
        check(controller.Active && session.ModeRequests == 2 && session.Outputs.Any(o => o.Axis == "vs" && o.Value < 0),
            "A later descent can reselect V/S after another normal altitude capture");
        session.StandardState = session.StandardState! with { MasterEngaged = false };
        session.Refresh(now.AddSeconds(13), 13); controller.Tick(now.AddSeconds(13));
        check(!controller.Active && !controller.WaitingForTelemetry && session.ModeRequests == 2,
            "Disconnecting stock AP master stops automatic height matching without reengaging it");

        session = new(now);
        session.Own = session.Own! with { Position = session.Own.Position with { AltitudeFeet = 9850 } };
        session.Flight = session.Flight! with { IndicatedAltitude = 9850 };
        session.StandardState = session.StandardState! with { Altitude = 9850, VsMode = false, AltitudeHold = true };
        controller = new(session, log) { Settings = s };
        controller.Engage(now);
        for (var i = 0; i <= 4; i++) { session.Refresh(now.AddSeconds(i), i); controller.Tick(now.AddSeconds(i)); }
        check(controller.Active && session.ModeRequests == 1 && session.StandardState.Altitude == 10000
            && session.Outputs.Any(o => o.Axis == "vs" && o.Value > 0),
            "A stock aircraft held 150 ft below a zero-offset lead starts climbing towards the correct altitude");

        session = new(now) { Accept = false };
        session.StandardState = session.StandardState! with { VsMode = false, AltitudeHold = true, Altitude = 11200 };
        controller = new(session, log) { Settings = s with { AboveNm = 0.2 }, ResumeWhenTelemetryReturns = true };
        controller.Engage(now);
        for (var i = 0; i <= 8; i++) { session.Refresh(now.AddSeconds(i), i); controller.Tick(now.AddSeconds(i)); }
        check(!controller.Active && !controller.WaitingForTelemetry && session.ModeRequests == 1 && controller.Status.Contains("V/S mode"),
            "An unsupported stock V/S event times out once and cannot trigger automatic restart");

        session = new(now); session.StandardState = session.StandardState! with { VsMode = false, AltitudeHold = true };
        controller = new(session, log) { Settings = s with { AboveNm = 0.2, VerticalSpeed = false } };
        controller.Engage(now);
        for (var i = 0; i <= 3; i++) { session.Refresh(now.AddSeconds(i), i); controller.Tick(now.AddSeconds(i)); }
        check(controller.Active && session.ModeRequests == 0 && session.Outputs.All(o => o.Axis != "vs"),
            "Disabling Automatic V/S leaves vertical modes with the pilot");

        session = new(now);
        session.Flight = session.Flight! with { AmbientPressure = 23800, Mach = 0.77, TrueAirspeed = 450, AmbientTemperature = 230 };
        session.Own = session.Own! with { Position = new(0, -20.0 / 60, 10000), GroundSpeedKnots = 250, IndicatedSpeedKnots = 260 };
        var guide = new GuidanceController();
        var lower = guide.Calculate(session.Own, session.Flight, session.Focus, s with { MaxMach = 0.78 }, now);
        var higher = guide.Calculate(session.Own, session.Flight, session.Focus, s with { MaxMach = 0.84 }, now);
        check(lower.CatchUpCap == "Max Mach 0.78" && higher.Ias > lower.Ias + 10,
            "Raising Max Mach allows a higher IAS ceiling at altitude while retaining spacing guidance");

        session = new(now);
        session.Own = session.Own! with { IndicatedSpeedKnots = 158, VerticalSpeedFpm = 1200 };
        session.Flight = session.Flight! with { ThrottlePercent = 99 };
        session.StandardState = session.StandardState! with { Vs = 1200 };
        controller = new(session, log) { Settings = s with { MinIas = 150, AboveNm = .2 } };
        controller.Engage(now); controller.Tick(now);
        check(controller.Active && controller.Preview?.VerticalSpeedFpm == 1000 && session.Outputs.Contains(("vs", 1000)),
            "A slow climb at full throttle first reduces V/S from 1200 to 1000 instead of leveling off");
        session.Own = session.Own with { IndicatedSpeedKnots = 156 };
        session.Refresh(now.AddSeconds(2), 2); controller.Tick(now.AddSeconds(2));
        check(controller.Active && session.Outputs.Last(o => o.Axis == "vs").Value == 800,
            "Continued loss in the following airspeed interval steps the climb rate down again");
        session.Own = session.Own with { IndicatedSpeedKnots = 160 };
        session.Refresh(now.AddSeconds(4), 4); controller.Tick(now.AddSeconds(4));
        check(session.StandardState!.Vs == 800, "A recovering but still low airspeed holds the reduced climb rate");
        for (int i = 6; i <= 10; i += 2)
        {
            session.Own = session.Own with { IndicatedSpeedKnots = 249 };
            session.Refresh(now.AddSeconds(i), i); controller.Tick(now.AddSeconds(i));
        }
        check(session.StandardState!.Vs == 900, "Sustained speed recovery near the selected speed gradually restores climb rate");
        session.Flight = session.Flight! with { ThrottlePercent = 57 };
        session.Own = session.Own with { IndicatedSpeedKnots = 260 };
        session.Refresh(now.AddSeconds(12), 12); controller.Tick(now.AddSeconds(12));
        check(controller.Preview is { VerticalSpeedFpm: > 900 } && !controller.Preview.Limit.Contains("while airspeed recovers"),
            "A previous power-related climb restriction clears when throttle returns to 57 percent");

        foreach (var throttle in new[] { 57.0, 49.0 })
        {
            session = new(now);
            session.Own = session.Own! with { IndicatedSpeedKnots = 260, VerticalSpeedFpm = 600 };
            session.Flight = session.Flight! with { ThrottlePercent = throttle };
            session.StandardState = session.StandardState! with { Ias = 285, Vs = 600 };
            controller = new(session, log) { Settings = s with { Speed = false, AboveNm = .2 } };
            controller.Engage(now); controller.Tick(now);
            session.Own = session.Own with { IndicatedSpeedKnots = 250 };
            session.Refresh(now.AddSeconds(2), 2); controller.Tick(now.AddSeconds(2));
            check(controller.Active && controller.Preview is { VerticalSpeedFpm: > 0 } && !controller.Preview.Limit.Contains("while airspeed recovers"),
                $"Flying 250 to 260 kt at {throttle:F0} percent throttle does not pause a climb for power recovery");
        }

        session = new(now);
        session.Own = session.Own! with { VerticalSpeedFpm = 1200 };
        session.StandardState = session.StandardState! with { Vs = 1200 };
        controller = new(session, log) { Settings = s with { AboveNm = .4 } };
        controller.Engage(now); controller.Tick(now);
        session.Refresh(now.AddMilliseconds(100), 0, false);
        session.Flight = session.Flight! with { StallWarning = true };
        controller.Tick(now.AddMilliseconds(100));
        check(session.Outputs.Last(o => o.Axis == "vs").Value == 0,
            "A stall warning overrides a pending climb command without waiting for the normal guidance interval");
        session.StandardState = session.StandardState! with { Vs = 300 };
        session.Refresh(now.AddSeconds(3), 0, false);
        controller.Tick(now.AddSeconds(3));
        check(controller.Status.Contains("stall warning") && session.Outputs.Last(o => o.Axis == "vs").Value == 0,
            "A live stall warning keeps climb protection active in a lead telemetry hold");

        session = new(now);
        session.Own = session.Own! with { IndicatedSpeedKnots = 158, VerticalSpeedFpm = 1200 };
        session.StandardState = session.StandardState! with { Vs = 1200 };
        session.Focus.TrustedGroundStatus = true;
        session.Flight = session.Flight! with { ThrottlePercent = 92 };
        session.Focus.Observe(FollowerTests.Session.Sample(now.AddSeconds(1), 1) with { ThrottlePercent = 100 });
        session.Refresh(now.AddSeconds(1), 1, false);
        controller = new(session, log) { Settings = s with { MinIas = 150, AboveNm = .2 } };
        controller.Engage(now.AddSeconds(1)); controller.Tick(now.AddSeconds(1));
        check(controller.Active && session.Outputs.Contains(("vs", 1000)),
            "A slow WingMan lead reporting full throttle also restrains the follower's climb when it is low on speed");
    }
}
