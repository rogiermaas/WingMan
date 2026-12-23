namespace EscortPlane2024;

internal static class CatchUpTests
{
    public static void Run(Diagnostics log, Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new FollowerTests.Session(now);
        var settings = new FormationSettings(BehindNm: 4, MinIas: 150, MaxIas: 350);
        GuidanceSolution AtDistance(double separation)
        {
            session.Own = session.Own! with { Position = new(0, -separation / 60.04046, 10000) };
            return new GuidanceController().Calculate(session.Own, session.Flight!, session.Focus, settings, now);
        }
        var far = AtDistance(100);
        check(Math.Abs(far.AlongErrorNm - 96) < .05 && Math.Abs(far.Ias - settings.MaxIas) < .01
            && far.DesiredGroundSpeed > 500,
            "100 NM separation with a 4 NM slot uses the available maximum, not a lead plus 40 kt cap");
        var middle = AtDistance(6); var near = AtDistance(4.5); var settled = AtDistance(4);
        check(middle.Ias > near.Ias && near.Ias > settled.Ias && Math.Abs(settled.Ias - 250) < .1,
            "Catch-up speed progressively reduces to lead speed at the requested 4 NM spacing");
        check(GuidanceController.CatchUpCorrection(2, 100) < GuidanceController.CatchUpCorrection(2, 0)
            && GuidanceController.CatchUpCorrection(.2, 100) < 0,
            "High closing speed starts braking before crossing the formation slot");
        check(GuidanceController.CatchUpCorrection(-.1, -40) > 0,
            "An approaching slot starts acceleration early when recovering from being ahead");
        check(GuidanceController.CatchUpCorrection(-20, 0) == -40,
            "Being far ahead retains bounded slowdown rather than commanding a reversal");

        var shortSpacing = settings with { BehindNm = .1 };
        session = new(now);
        var guide = new GuidanceController();
        var ownSpeed = 250.0; var gap = .2;
        var greatestError = 0.0;
        for (var i = 0; i < 180; i++)
        {
            var leadSpeed = i is >= 75 and < 115 ? 257.0 : 250.0;
            var at = now.AddSeconds(i);
            session.Own = session.Own! with
            {
                Position = FormationGeometry.Offset(new(0, 0, 10000), 0, -gap),
                GroundSpeedKnots = ownSpeed, IndicatedSpeedKnots = ownSpeed, ReceivedAt = at
            };
            session.Flight = session.Flight! with
            {
                TrueAirspeed = ownSpeed, Mach = GuidanceController.MachFromCas(ownSpeed, session.Flight.AmbientPressure), ReceivedAt = at
            };
            // Reconstruct recent measured positions to isolate the spacing regulator.
            session.Focus.ResetMotion();
            for (var j = -4; j <= 0; j++)
                session.Focus.Observe(FollowerTests.Session.Sample(at.AddSeconds(j), j) with { Longitude = j * leadSpeed / 3600 / 60.04046 });
            var command = guide.Calculate(session.Own, session.Flight, session.Focus, shortSpacing, at).Ias;
            ownSpeed += Math.Clamp((command - ownSpeed) / 20, -.5, .5);
            gap += (leadSpeed - ownSpeed) / 3600;
            if (i >= 74) greatestError = Math.Max(greatestError, Math.Abs(gap - .1));
        }
        check(Math.Abs(gap - .1) < .02 && greatestError < .05,
            "A 0.1 NM slot converges from 0.2 NM and recovers after a lead speed change in the lagged response model");

        session = new(now);
        var formation = new GuidanceController();
        session.Own = session.Own! with { Position = FormationGeometry.Offset(new(0, 0, 10000), 0, .1) };
        var recovery = formation.Calculate(session.Own, session.Flight!, session.Focus, shortSpacing, now);
        check(recovery.Mode == "AHEAD HOLD" && recovery.Ias < 250 && Math.Abs(recovery.MagneticHeading - 80) < 1,
            "After passing the lead, guidance holds the follower's track and reduces speed");
        session.Focus.ResetMotion();
        for (var i = -4; i <= 0; i++)
            session.Focus.Observe(FollowerTests.Session.Sample(now.AddSeconds(i), -i));
        var turning = formation.Calculate(session.Own, session.Flight!, session.Focus, shortSpacing, now);
        check(turning.Mode == "AHEAD HOLD" && Math.Abs(turning.MagneticHeading - 80) < 1 && turning.Limit.Contains("changed course sharply"),
            "A lead that reverses direction nearby does not pull the follower into the turn");
        session.Focus.ResetMotion();
        for (var i = -4; i <= 0; i++) session.Focus.Observe(FollowerTests.Session.Sample(now.AddSeconds(i), i));
        session.Own = session.Own with { Position = FormationGeometry.Offset(new(0, 0, 10000), 0, -.12) };
        check(formation.Calculate(session.Own, session.Flight!, session.Focus, shortSpacing, now).Mode != "AHEAD HOLD",
            "Usable forward separation releases overtake recovery automatically");

        // Validate IAS/Mach clipping with pressure, calibration and a significant crosswind.
        session = new(now);
        session.Own = session.Own! with { Position = new(0, -100.0 / 60.04046, 10000), GroundSpeedKnots = 250, IndicatedSpeedKnots = 260 };
        session.Flight = session.Flight! with { AmbientPressure = 23800, AmbientTemperature = 230, Mach = .77, TrueAirspeed = 450, TrueHeading = 80, MagneticHeading = 70 };
        var limited = new GuidanceController().Calculate(session.Own, session.Flight, session.Focus, settings with { MaxMach = .78 }, now);
        check(limited.Mach <= .7800001 && limited.Ias <= settings.MaxIas && limited.CatchUpCap == "Max Mach 0.78",
            "Long-range catch-up still obeys the pilot's Mach ceiling at altitude");
        var sound = Math.Sqrt(1.4 * 287.05287 * session.Flight.AmbientTemperature) / (1852.0 / 3600);
        var windNorth = -450 * Math.Cos(80 * Math.PI / 180);
        var commandedHeading = (limited.MagneticHeading + 10) * Math.PI / 180;
        check(Math.Abs(limited.Mach * sound * Math.Cos(commandedHeading) + windNorth) < .05,
            "Speed-limited catch-up corrects crosswind using the commanded airspeed");
        var ribbon = session.Flight with { BarberPoleIas = 280, BarberPoleMach = .90 };
        var freighter = AircraftSpeedLimits.TypeKey("ATCCOM.AC_MODEL B738.0.text", AircraftPanel.Pmdg737);
        check(freighter=="ICAO|B738|Pmdg737" &&
            AircraftSpeedLimits.TypeKey(" b738 ", AircraftPanel.Pmdg737)==freighter &&
            AircraftSpeedLimits.TypeKey("B738")!=freighter &&
            AircraftSpeedLimits.TypeKey("B78X")!=freighter && AircraftSpeedLimits.TypeKey("ZZZZ")=="" &&
            AircraftSpeedLimits.TypeKey(null)=="","Type profiles accept native MSFS model tokens and isolate unrelated aircraft");
        var fl390 = ribbon with {BarberPoleIas=253.724, BarberPoleMach=.821, AmbientPressure=19683, Mach=.7787, ReceivedAt=now};
        var pole = AircraftSpeedLimits.Redline(fl390, session.Own with {IndicatedSpeedKnots=240,ReceivedAt=now}, now);
        check(pole.Ias==253.724 && pole.Mach==.821, "PMDG 737 FL390 shows both live redlines before the guidance margin");
        var fixedIas = fl390 with {BarberPoleIas=340};
        var high = AircraftSpeedLimits.Redline(fixedIas,null,now);
        var low = AircraftSpeedLimits.Redline(fixedIas with {AmbientPressure=101325},null,now);
        check(low.Ias==340 && high.Ias is >250 and <260 && high.Mach==low.Mach,
            "The same Mach limit reduces the displayed IAS limit at low pressure");
        check(AircraftSpeedLimits.Redline(fl390 with {BarberPoleMach=null},null,now)==(253.724,null) &&
            AircraftSpeedLimits.Redline(fl390 with {BarberPoleIas=null},null,now).Ias is >250 and <260 &&
            AircraftSpeedLimits.Redline(fl390,null,now.AddSeconds(3))==(null,null),
            "Partial and expired redline readings are never substituted with saved manual limits");
        var ribbonLimit = AircraftSpeedLimits.Ceiling(settings, ribbon, 1);
        check(ribbonLimit.FromSimulator && Math.Abs(ribbonLimit.Ias - Math.Min(277, GuidanceController.Cas(.89, ribbon.AmbientPressure))) < .01,
            "The live MSFS ceiling uses the lower of the IAS and Mach redlines with a small buffer");
        check(AircraftSpeedLimits.Ceiling(settings, ribbon with { BarberPoleMach = null }, 1).Ias == 277,
            "A valid IAS redline can be used without a Mach value");
        check(AircraftSpeedLimits.Ceiling(settings with { OverrideMaxSpeed = true }, ribbon, 1)
            == AircraftSpeedLimits.Ceiling(settings, session.Flight, 1),
            "Explicit manual max replaces MSFS while missing MSFS data keeps the configured fallback");

        session = new(now);
        session.Own = session.Own! with { Position = new(0, -20.0 / 60, 10000), GroundSpeedKnots = 210, IndicatedSpeedKnots = 300 };
        var follower = new FollowerController(session, log) { Settings = settings };
        follower.Engage(now); follower.Tick(now);
        check(follower.CatchUpWarning == "" && session.Outputs.Any(x => x == ("speed", 350)),
            "Distant catch-up may select the speed ceiling immediately without warning before the aircraft reaches it");
        session.Own = session.Own with { IndicatedSpeedKnots = 350 };
        for (var i = 1; i <= 5; i++) { session.Refresh(now.AddSeconds(i), i); follower.Tick(now.AddSeconds(i)); }
        check(follower.CatchUpWarning == "", "A brief opening gap at the cap does not raise an alert");
        session.Refresh(now.AddSeconds(6), 6); follower.Tick(now.AddSeconds(6));
        check(follower.CatchUpWarning.Contains("still pulling away"), "A sustained opening gap at the actual speed ceiling raises an alert");
        session.Own = session.Own with { GroundSpeedKnots = 255 };
        session.Refresh(now.AddSeconds(7), 7); follower.Tick(now.AddSeconds(7));
        check(follower.CatchUpWarning == "", "The warning clears when ground closure returns");

        // Response model: 20-second speed lag, acceleration/deceleration limited
        // to 0.5 kt/s, and no speedbrake assistance. Exercise the evolving gap,
        // rather than simply comparing the controller against its own formula.
        foreach (var scenario in new[] { (Gap: 20.0, Own: 250.0), (Gap: 2.0, Own: 300.0) })
        {
            var error = scenario.Gap; var own = scenario.Own; var minError = error; var peak = own;
            for (var second = 0; second < 3600; second++)
            {
                var command = Math.Clamp(250 + GuidanceController.CatchUpCorrection(error, own - 250), 150, 350);
                own += Math.Clamp((command - own) / 20, -.5, .5);
                error += (250 - own) / 3600;
                minError = Math.Min(minError, error); peak = Math.Max(peak, own);
            }
            check(Math.Abs(error) < .03 && Math.Abs(own - 250) < .2 && minError > -.1,
                $"Catch-up from {scenario.Gap} NM slot error settles with less than 0.1 NM overshoot in the lagged response model");
            if (scenario.Gap == 20) check(peak > 345, "Long-range response model uses the available speed headroom");
        }
    }
}
