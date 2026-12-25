using System.Runtime.InteropServices;
using System.Text.Json;
using Session = EscortPlane2024.FollowerTests.Session;

namespace EscortPlane2024;

internal static class FlightMotionTests
{
    internal static void Run(Diagnostics log, Action<bool, string> check, DateTimeOffset now)
    {
        var sim = new Session(now) { OwnTitle = "737-800 PAX BW HD" };
        sim.StandardState = sim.StandardState! with { Available = false };
        var follower = new FollowerController(sim, log) { Settings = new(Assist: true, Route: true, BehindNm: 5) };
        var prep = new ModePreparation();
        var actions = new List<string>();
        check(follower.Missing737Panel(now) && !follower.IsPmdg && follower.DataBlockReason(now)!.Contains("Building route"),
            "A missing 737 panel is visible during route recording without assuming a vendor");
        follower.Settings = follower.Settings with { Route = false };
        check(prep.Advance(sim, follower, now, actions.Add, out _) == "No 737 MCP data" && actions.Count == 0,
            "Empty 737 readback does not prompt for confirmation or issue a cockpit command");
        var report = new DevReport { Preparing = true };
        report.NoteInterruption(FlightObservation.LeadUnavailable);
        report.NoteInterruption(FlightObservation.PositionRejected);
        report.Record(now,sim,follower,4);
        report.Record(now.AddSeconds(1),sim,follower,4);
        var data = JsonSerializer.Deserialize<ReportEnvelope>(report.Json(), RelayClient.Json)!;
        var flags = data.Events.Where(r => r[2] == 5).Select(r => (FlightObservation)((int)r[16] & ~0x1ffff)).ToArray();
        var waiting = FlightObservation.Preparing | FlightObservation.Waiting737;
        check(flags.SequenceEqual([waiting | FlightObservation.LeadUnavailable | FlightObservation.PositionRejected, waiting]) &&
            data.Samples.All(r => r[3] == 0), "Pending follow records distinct transient problems without claiming control");
        var panel = new Pmdg737(log, () => throw new InvalidOperationException(), (_, _) => { });
        panel.AircraftChanged(sim.OwnTitle, _ => { });
        const int size = 40 + Pmdg737.DataSize;
        var packet = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.Copy(new byte[size],0,packet,size);
            panel.Receive(packet,size);
            check(panel.PacketIssue(DateTimeOffset.UtcNow) == FlightObservation.Empty737 && panel.State == null,
                "Empty vendor area is distinguishable from no PMDG packet");
            Marshal.WriteByte(packet,40,1);
            panel.Receive(packet,size);
            check(panel.PacketIssue(DateTimeOffset.UtcNow) == FlightObservation.Invalid737 && panel.State == null,
                "A nonempty invalid MCP packet cannot enable PMDG control");
            Marshal.WriteByte(packet,40+654,5);
            panel.Receive(packet,size);
            check(panel.PacketIssue(DateTimeOffset.UtcNow) == FlightObservation.None && panel.State?.Model==5,
                "A recognised panel packet clears the PMDG diagnostic");
        }
        finally { Marshal.FreeHGlobal(packet); }
        sim.StandardState = sim.StandardState with { Available = true };
        check(!follower.Missing737Panel(now), "A working standard 737 panel needs no vendor warning");

        var lead = new TargetEstimator("Test aircraft") { TrustedGroundStatus = true, FastTelemetry = true };
        CoherentAircraft Fix(int tick, double reported = 250, double offsetSeconds = 0) =>
            Session.Sample(now.AddMilliseconds(tick * 100), 0) with
            {
                Longitude = (tick / 10.0 + offsetSeconds) * 250 / 3600 / 60.04046,
                ReportedGroundSpeedKnots = reported
            };
        for (int i = 0; i <= 45; i++) lead.Observe(Fix(i, i is >= 30 and <= 37 ? 408 : 250));
        check(!lead.SpeedDisagreement, "A brief lead speed spike cannot disturb ETA");
        for (int i = 46; i <= 65; i++) lead.Observe(Fix(i, 210));
        check(!lead.SpeedDisagreement, "Two full seconds of accepted samples required before warning");
        lead.Observe(Fix(66, 210));
        check(lead.SpeedDisagreement, "Sustained disagreement between two speeds of the same lead");
        for (int i = 67; i <= 80; i++) lead.Observe(Fix(i, 238));
        for (int i = 81; i <= 90; i++) lead.Observe(Fix(i));
        check(lead.SpeedDisagreement, "Borderline speeds and brief agreement do not repeatedly clear the warning");
        lead.Observe(Fix(91));
        check(!lead.SpeedDisagreement, "A full second of consistent measurements restores ETA");
        for (int i = 92; i <= 114; i++) lead.Observe(Fix(i, 290));
        lead.LockIdentity(123);
        check(!lead.SpeedDisagreement && lead.ComparisonSpeed == null && lead.Trail.Length == 0,
            "Reacquisition does not inherit a speed conflict or route");
        for (int i = 0; i <= 40; i++) lead.Observe(Fix(i));
        for (int i = 41; i <= 44; i++) lead.Observe(Fix(i, offsetSeconds: -.08 * (i - 40)));
        var guidance = new GuidanceController().Calculate(sim.Own!,sim.Flight!,lead,
            new FormationSettings(AutoSmoothing:true), now.AddSeconds(4.4));
        check(lead.CheckedSpeed < 230 && guidance.LeadSpeed is > 245 and < 255 && !lead.SpeedDisagreement,
            "A brief slowdown in position updates uses a corroborated speed instead of a large throttle change");
        var length = lead.Trail.Length;
        check(lead.Observe(Fix(45, offsetSeconds: -.55)) != null && lead.Trail.Length == length,
            "A backwards jump does not add route distance");
        lead.Observe(Fix(46));
        check(lead.Trail.Length > length && lead.LastIssue == null, "A good fix after a brief glitch keeps the route");
        length=lead.Trail.Length;
        lead.Observe(Fix(70));
        check(lead.LastIssue!=null && lead.Trail.Length==length && lead.ComparisonSpeed==null,
            "A short relay gap freezes the route and discards speed evidence");
        foreach (var tick in new[]{71,72,73}) lead.Observe(Fix(tick));
        check(lead.LastIssue==null && lead.Trail.Length>length && lead.GroundSpeedKnots is >249 and <251,
            "Four fresh consistent fixes rejoin the same route without reconstructing guidance from old positions");
        length=lead.Trail.Length;
        lead.InterruptRelay();
        foreach (var tick in new[]{80,81,82}) lead.Observe(Fix(tick));
        check(lead.LastIssue!=null && lead.Trail.Length==length,"Socket loss blocks the old leg until fresh motion is confirmed");
        lead.Observe(Fix(83));
        check(lead.LastIssue==null && lead.Trail.Length>length,"A reconnect on the same verified leg preserves route distance");
        lead.InterruptRelay();
        lead.Observe(Fix(140));
        check(lead.Trail.Length==0 && lead.GroundSpeedKnots==null,"Long socket loss discards the old route and speed");
        lead.ResetMotion();
        for(int i=65;i<=73;i++) lead.Observe(Fix(i));
        lead.Observe(Fix(130));
        check(lead.Trail.Length==0 && lead.ComparisonSpeed==null,"A gap outside the hold window clears the route");
        lead.ResetMotion();
        for(int tick=0;tick<=40;tick++) lead.Observe(Fix(tick));
        foreach(var tick in new[]{70,71,72,73}) lead.Observe(Fix(tick,offsetSeconds:20));
        check(lead.Trail.Length<.03,"After a relay gap, a different trajectory cannot extend the old route");
        lead.ResetMotion();
        for (int i = 0; i <= 40; i++) lead.Observe(Fix(i));
        length = lead.Trail.Length;
        foreach (var i in new[]{44,47,50,53}) lead.Observe(Fix(i) with { RawAltitude = 10160 * .3048 });
        check(lead.LastIssue == null && lead.Trail.Length > length && lead.GroundSpeedKnots is > 249 and < 251,
            "Four coherent updates can validate a short correction along the same leg");
        for (int i = 54; i <= 57; i++) lead.Observe(Fix(i, offsetSeconds: 30) with { RawAltitude = 10160 * .3048 });
        check(lead.Trail.Length < .03 && lead.LastIssue == null, "A new trajectory cannot bridge a teleport");

        var fixPosition = new Position(0,0,10000);
        var earlier = FormationGeometry.Offset(fixPosition,0,-.05);
        var aligned = FormationGeometry.DisplayPosition(earlier,90,360,.6);
        var current = FormationGeometry.DisplayPosition(fixPosition,90,360,.1);
        check(aligned.DistanceNm(current) < .00001 && aligned.AltitudeFeet == earlier.AltitudeFeet &&
            FormationGeometry.DisplayPosition(earlier,90,360,3).DistanceNm(earlier) < .076,
            "The instrument aligns independent timestamps and limits projection to 750 ms");
        Turns(check, now);
    }

    private static void Turns(Action<bool, string> check, DateTimeOffset now)
    {
        foreach (int side in new[] { -1, 1 })
        {
            var sim = new Session(now);
            sim.Focus.ResetMotion();
            var p = new Position(0,0,10000);
            for (int i = -20; i <= 0; i++)
            {
                var heading = Math.Max(0, i+7) * side * 2 * Math.PI / 180;
                p = FormationGeometry.Offset(p, 250.0/3600 * Math.Cos(heading), 250.0/3600 * Math.Sin(heading));
                sim.Focus.Observe(Session.Sample(now.AddSeconds(i), i) with { Latitude = p.Latitude, Longitude = p.Longitude });
            }
            var route = new FormationSettings(Route:true, BehindNm: .55);
            var fix = sim.Focus.Trail.Behind(route.BehindNm)!.Value;
            var own = sim.Own! with { Position = fix.Position, TrueTrack = fix.Track };
            var flight = sim.Flight! with { TrueHeading = fix.Track, MagneticHeading = fix.Track };
            var g = new GuidanceController().Calculate(own, flight, sim.Focus, route, now);
            check(side * FormationGeometry.Angle(g.MagneticHeading - fix.Track) is > 3 and <= 10 &&
                g.Slot.DistanceNm(fix.Position) < .001 && Math.Abs(g.DesiredGroundSpeed - 250) < 1,
                $"Route anticipates a bend ({side}) through north without moving the slot or accelerating");
            var formation = route with { Route = false, BehindNm = .2 };
            double track = sim.Focus.GroundTrackDegrees!.Value;
            own = own with { TrueTrack = track, Position = FormationGeometry.Slot(sim.Focus.SmoothedPosition!, track, formation) };
            flight = flight with { TrueHeading = track, MagneticHeading = track };
            g = new GuidanceController().Calculate(own, flight, sim.Focus, formation, now);
            check(side * FormationGeometry.Angle(g.MagneticHeading - track) is > 5 and <= 12,
                $"Formation anticipates a confirmed turn ({side}) across north");
            var deviation = FlyBend(now, side);
            check(deviation < .15, $"Route keeps a lagged model near the slot through a 90 degree bend ({side}), peak {deviation:F3} NM");
        }
        var crossing = new Session(now);
        var guide = new GuidanceController();
        var settings = new FormationSettings(BehindNm: .1);
        var ahead = crossing.Own! with { Position = FormationGeometry.Offset(new(0, 0, 10000), 0, .1) };
        guide.Calculate(ahead, crossing.Flight!, crossing.Focus, settings, now);
        crossing.Focus.ResetMotion();
        for (var i = -5; i <= 0; i++)
            crossing.Focus.Observe(Session.Sample(now.AddSeconds(i), i) with { Latitude = i*250.0/3600/60.04046, Longitude = 0 });
        var near = guide.Calculate(ahead, crossing.Flight!, crossing.Focus, settings, now);
        var clear = guide.Calculate(ahead with { Position = FormationGeometry.Offset(new(0,0,10000), -2, .1) },
            crossing.Flight!, crossing.Focus, settings, now);
        check(near.Mode == "AHEAD HOLD" && clear.Mode == "CAPTURE" && clear.Limit == "",
            "A close crossing stays protected and a clear 90 degree turn can rejoin");
    }
    // At 250 kt, follow one mile behind with a four-second heading response,
    // one selector write per second and a maximum three-degree turn per second.
    private static double FlyBend(DateTimeOffset now, int side)
    {
        var sim = new Session(now);
        sim.Focus.ResetMotion();
        var guide = new GuidanceController();
        var route = new FormationSettings(Route:true, BehindNm:1);
        var p = new Position(0,0,10000);
        var own = p;
        double track = 0, selected = 0, peak = 0;
        for (int i = -30; i <= 105; i++)
        {
            double course = Math.Clamp(2*i,0,90) * side * Math.PI / 180;
            var at = now.AddSeconds(i);
            p = FormationGeometry.Offset(p,250.0/3600 * Math.Cos(course),250.0/3600 * Math.Sin(course));
            sim.Focus.Observe(Session.Sample(at,i) with { Latitude=p.Latitude, Longitude=p.Longitude });
            if (i < 0) continue;
            if (i == 0) own = FormationGeometry.Offset(p,-1,0);
            var g = guide.Calculate(sim.Own! with { Position=own, TrueTrack=track, ReceivedAt=at },
                sim.Flight! with { TrueHeading=track, MagneticHeading=track, ReceivedAt=at }, sim.Focus, route, at);
            peak = Math.Max(peak, own.DistanceNm(g.Slot));
            selected += Math.Clamp(FormationGeometry.Angle(Math.Round(g.MagneticHeading)-selected), -5, 5);
            track += Math.Clamp(FormationGeometry.Angle(selected-track)/4,-3,3);
            own = FormationGeometry.Offset(own,250.0/3600 * Math.Cos(track*Math.PI/180),250.0/3600 * Math.Sin(track*Math.PI/180));
        }
        return peak;
    }
}
