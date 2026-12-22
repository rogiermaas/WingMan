using System.IO.Compression;
using System.Text.Json;
using Session = EscortPlane2024.FollowerTests.Session;

namespace EscortPlane2024;

internal static class FlightFeatureTests
{
    internal static void Run(Diagnostics log, Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var sim = new Session(now);
        var follower = new FollowerController(sim, log) { Settings = new(BehindNm: 1, Route: true) };
        follower.Engage(now);
        follower.Tick(now);
        check(!follower.Active && sim.Outputs.Count == 0 && follower.DataBlockReason(now)!.Contains("Building route"),
            "No commands before sufficient path length");
        follower.Settings = follower.Settings with { BehindNm = .2, RightNm = .05, AboveNm = .1 };
        follower.Tick(now.AddSeconds(1));
        check(!follower.Active && follower.Preview is { Route: true } && sim.Outputs.Count == 0 && sim.ModeRequests == 0,
            "Route preview without simulator commands");
        var trail = sim.Focus.Trail;
        trail.Clear();
        for (int i = 0; i <= 20; i++)
        {
            var p = FormationGeometry.Offset(new(0, 0, 8000), Math.Min(i, 10) * .1, Math.Max(i - 10, 0) * .1, 0);
            trail.Add(Session.Sample(now.AddSeconds(i - 20), i) with { Latitude = p.Latitude, Longitude = p.Longitude, RawAltitude = 8000 * .3048 });
        }
        var corner = trail.Behind(1.5)!.Value;
        check(Math.Abs(corner.Track) < .1 && Math.Abs(corner.Position.Longitude) < .00001 && Math.Abs(corner.Position.Latitude * 60 - .5) < .01,
            "Route interpolation follows the old leg around a right turn");
        check(Math.Abs(trail.Behind(.5)!.Value.Track - 90) < .1 && trail.Behind(2.1) == null,
            "Right turn tangent and no extrapolation beyond track");
        var solution = new GuidanceController().Calculate(sim.Own!, sim.Flight!, sim.Focus, follower.Settings with { BehindNm = 1.5 }, now);
        check(Math.Abs(solution.Track) < .1 && Math.Abs(solution.Slot.Longitude * 60 - .05) < .002 &&
              Math.Abs(solution.Slot.AltitudeFeet - 10000 - .1 * FormationGeometry.FeetPerNm) < 1,
              "Route lateral offset uses historical tangent and live lead height");
        trail.Add(Session.Sample(now.AddSeconds(4), 1));
        check(trail.Length == 0 && trail.Behind(.1) == null, "A telemetry gap cuts the recorded path");
        trail.Add(Session.Sample(now.AddSeconds(5), 2) with { Longitude = 170 });
        check(trail.Length == 0, "A teleport cuts the recorded path");
        trail.Clear();
        trail.Add(Session.Sample(now, 0) with { Longitude = 179.999 });
        trail.Add(Session.Sample(now.AddSeconds(1), 0) with { Longitude = -179.999 });
        check(trail.Length is > .119 and < .121 && Math.Abs(trail.Behind(.06)!.Value.Position.Longitude) > 179.99,
            "Route interpolation across the date line");
        var bands = new AdaptiveWindow();
        check(bands.Samples(.4) == 3 && bands.Samples(.52) == 3 && bands.Samples(.56) == 5 && bands.Samples(3) == 8 &&
            bands.Samples(11.5) == 12 && bands.Samples(9.5) == 12 && bands.Samples(.1) == 3, "Auto sampling hysteresis in both directions");

        sim = new Session(now);
        follower = new(sim, log) { Settings = new(BehindNm: .1, Assist: true, VerticalSpeed: true) };
        sim.StandardState = sim.StandardState! with { MasterEngaged = false, AtArmed = false, VsMode = false };
        follower.Tick(now);
        var prep = new ModePreparation();
        var actions = new List<string>();
        string? Prepare(DateTimeOffset t) => prep.Advance(sim, follower, t, actions.Add, out _);
        Prepare(now); Prepare(now);
        check(actions.SequenceEqual(["ap"]) && sim.Outputs.Count == 0, "AP requested only once before confirmation");
        sim.Refresh(now.AddSeconds(1), 1);
        sim.StandardState = sim.StandardState! with { MasterEngaged = true };
        Prepare(now.AddSeconds(1));
        check(actions.SequenceEqual(["ap", "at"]), "A/T request only after confirmed AP");
        sim.Refresh(now.AddSeconds(2), 2);
        sim.StandardState = sim.StandardState! with { AtArmed = true };
        Prepare(now.AddSeconds(2));
        check(actions.SequenceEqual(["ap", "at", "vertical"]), "V/S request only after independent arm confirmation");
        sim.Refresh(now.AddSeconds(3), 3);
        sim.StandardState = sim.StandardState! with { VsMode = true };
        check(Prepare(now.AddSeconds(3)) == null && actions.Count == 3, "Completed requests do not repeat");
        sim.StandardState = sim.StandardState! with { MasterEngaged = false };
        prep.Advance(sim, follower, now.AddSeconds(3), actions.Add, out var failed);
        check(failed && actions.Count == 3, "No automatic rearm after manual mode change");
        prep.Reset(); sim.Paused = true; Prepare(now.AddSeconds(3));
        sim.Paused = false; sim.Flight = sim.Flight! with { SimRate = 2 }; Prepare(now.AddSeconds(3));
        sim.Flight = sim.Flight! with { SimRate = 1 }; sim.StandardState = sim.StandardState! with { AtArmKnown = false }; Prepare(now.AddSeconds(3));
        check(actions.Count == 3, "No mode switching while paused, accelerated or missing arm state");
        sim = new Session(now);
        follower = new(sim, log) { Settings = new(AboveNm: .15, VerticalSpeed: true, AltitudeCeiling: 10000) };
        follower.Engage(now); follower.Tick(now);
        check(follower.Preview is { AltitudeFeet: 10000, VerticalSpeedFpm: 0 } && !sim.Outputs.Any(v => v.Axis == "altitude" && v.Value > 10000),
            "No climb command above the pilot ceiling");
        follower.TelemetryLost("Lead unavailable");
        check(!follower.Active && !follower.UsingRememberedData, "Last-course continuation requires an explicit opt-in");
        check(AircraftControls.Identify("PMDG 777", false) == AircraftPanel.UnsupportedPmdg &&
            AircraftControls.Identify("Fenix A320", false) == AircraftPanel.Fenix &&
            AircraftControls.Identify("iniBuilds A350", false) == AircraftPanel.IniBuilds &&
            AircraftControls.Ceiling("737", true, 45000) == 41000 && AircraftControls.Ceiling("Fenix", false, 32000) == 32000,
            "Vendor selection and lower pilot ceiling prevail");
        var fcu = new AirbusPanel();
        fcu.Select("Plain aircraft", 0, (_, _) => throw new Exception("Unexpected definition"));
        check(fcu.Resolve(sim.StandardState) == sim.StandardState, "Stock aircraft do not request Airbus FCU variables");
        var fields = new List<string>();
        void Define(uint id, string name) { if (id == fcu.Definition) fields.Add(name); }
        void Feed(Dictionary<string, double> data) => fcu.Receive(fcu.Definition, (uint)(40 + 8 * fields.Count),
            offset => data.GetValueOrDefault(fields[(offset - 40) / 8]), now);
        fcu.Select("Fenix A320", Define);
        Feed([]);
        check(fcu.Resolve(sim.StandardState) == null, "Empty FCU variables do not enable a custom adapter");
        var panel = new Dictionary<string, double>{{"B_FCU_POWER",1},{"N_FCU_ALTITUDE",12500},{"N_FCU_SPEED",242},{"N_FCU_HEADING",359},
            {"N_FCU_VS",-700},{"I_FCU_ATHR",1},{"I_FCU_AP1",1},{"I_FCU_HEADING_MANAGED",1}};
        Feed(panel);
        check(fcu.Resolve(sim.StandardState) is { Altitude: 12500, Ias: 242, Heading: 359, Vs: -700, AtArmed: true }
            && fcu.Block(new()) != null, "Fenix selector readback and managed heading guard");
        panel["I_FCU_HEADING_MANAGED"] = 0; panel["B_FCU_TRACK_FPA_MODE"] = 1;
        Feed(panel); check(fcu.Block(new()) != null, "Do not interpret flight path angle as V/S");
        fields.Clear(); fcu.Select("iniBuilds A350", Define);
        check(fcu.Resolve(sim.StandardState) == null, "No stale FCU data on aircraft change");
        Feed(new() { { "INI_ALTITUDE_DIAL", 19000 }, { "INI_AIRSPEED_DIAL", 78 }, { "INI_AIRSPEED_IS_MACH", 1 }, { "INI_VVI_DIAL", 800 } });
        check(fcu.Resolve(sim.StandardState) is { Mach: .78, MachMode: true, Vs: 800, Altitude: 19000 } && fcu.Block(new()) == null,
            "iniBuilds FCU normalizes Mach and reads vertical speed");

        var review = new FlightReview();
        var on = solution with { AlongErrorNm = .01, CrossErrorNm = 0, VerticalErrorFeet = -40, Mode = "FOLLOW" };
        review.Observe(now, true, false, on, "");
        for (int i = 1; i <= 95; i++) review.Observe(now.AddSeconds(i), true, false, on, "");
        review.Observe(now.AddSeconds(96), true, false, on with { VerticalErrorFeet = 75 }, "");
        review.Observe(now.AddSeconds(97), true, false, on with { Mode = "CIRCLE" }, "");
        review.Observe(now.AddSeconds(98), false, true, null, "waiting");
        review.Observe(now.AddSeconds(99), false, false, null, "cancelled");
        check(review.Summary() is { Seconds: 96, RouteSeconds: 96, OrbitSeconds: 1, InSlot: 95, Interruptions: 1, Stops: 1, Trend.Length: 90, MaxVerticalFt: 75 },
            "Flight review counts elapsed seconds and excludes orbit time");
        var report = new DevReport();
        report.Record(now, sim, follower, 42); report.Record(now.AddMilliseconds(10), sim, follower, 42);
        var json = report.Json();
        var envelope = JsonSerializer.Deserialize<ReportEnvelope>(json, RelayClient.Json)!;
        check(envelope.Version == ApplicationUpdates.Version && envelope.Samples.Length == 1 && envelope.Samples[0].Length == 24 &&
              !System.Text.Encoding.UTF8.GetString(json).Contains(sim.Focus.Name), "Versioned, numeric, rate-limited diagnostic schema");
        var zipped = DevReport.Pack(json);
        using var archive = new ZipArchive(new MemoryStream(zipped.Body));
        using var file = archive.Entries.Single().Open();
        using var copy = new MemoryStream(); file.CopyTo(copy);
        check(zipped.Type == "application/zip" && archive.Entries.Single().FullName == "flight.json" && json.SequenceEqual(copy.ToArray()),
            "Diagnostic ZIP contains only the curated report");
        report.Record(now.AddHours(3), sim, follower, double.NaN);
        check(report.Count == 1, "Session samples older than two hours expire");
        report.Clear(); check(report.Count == 0 && report.Events == 0, "Disabling Dev mode clears samples and events");
        var noWrites = sim.Outputs.Count;
        report.Identify("Asobo Boeing 787-10 PRIVATE", false);
        report.Observe(now, 1, new double[12]);
        report.Observe(now, 4, new double[8]);
        check(report.AircraftName == "Boeing 787-10", "787-10 recording profile");
        report.Identify("PMDG 737-800 PRIVATE", true);
        var raw = new byte[Pmdg737.DataSize]; raw[654] = 3; raw[453] = 1;
        report.ObserveMcp(Pmdg737.Decode(raw, now)!);
        check(report.FreshPanel(now) && report.AircraftName == "PMDG 737-800", "NG3 MCP profile and CMD A indicator");
        report.Identify("FNX_321 PRIVATE", false);
        check(!report.FreshPanel(now) && report.AircraftName == "Fenix A321", "Fenix starts with no stale MCP");
        fields.Clear(); fields.AddRange(AirbusPanel.FenixTrace);
        void Button(int ms, int position, bool powered = true)
        {
            panel["B_FCU_POWER"] = powered ? 1 : 0;
            panel["S_FCU_HEADING"] = position;
            AirbusPanel.RecordFenix((uint)(40 + 8 * fields.Count),
                offset => panel.GetValueOrDefault(fields[(offset - 40) / 8]), now.AddMilliseconds(ms), report);
        }
        Button(0, 0, false);
        check(!report.FreshPanel(now), "An unpowered FCU is recorded without claiming valid readback");
        Button(100, 0); Button(200, 1); Button(300, 0); Button(400, 0);
        check(report.FreshPanel(now.AddSeconds(1)) && !report.FreshPanel(now.AddSeconds(4)), "FCU data ages out");
        report.Sent(now.AddSeconds(1), "heading", 0, false);
        var read = new AutopilotReadback(250, 0, 360, 12000, 500, false, true, true, true, now);
        report.Feedback(now.AddMilliseconds(1100), read);
        var before = report.Events;
        report.Feedback(now.AddMilliseconds(1200), read with { ReceivedAt = now.AddMilliseconds(1150) });
        check(report.Events == before + 1, "Only a new post-command selector reading confirms heading across north");
        report.Sent(now.AddSeconds(2), "vs", 800, false);
        report.Feedback(now.AddSeconds(8), null);
        var snapshot = report.Json();
        var trace = JsonSerializer.Deserialize<ReportEnvelope>(snapshot, RelayClient.Json)!;
        var changes = trace.Events.Where(e => e[2] == 2).ToArray();
        check(trace.Schema == 2 && changes.Length == 4 && changes.All(e => e.Length == 33 && e[1] == 4)
              && changes.Select(e => e[27]).SequenceEqual([0d, 0d, 1d, 0d]), "Capture subsecond FCU changes and deduplicate steady state");
        check(trace.Events.Any(e => e[2] == 3 && e[1] == 2 && e.Length == 36 && e[31] == 1)
              && trace.Events.Any(e => e[2] == 1 && e[1] == 1 && e.Length == 15), "737 and 787 raw channel layouts");
        check(trace.Events.Any(e => e[2] == 7 && e[6] == 1 && e[8] == 200)
              && trace.Events.Any(e => e[2] == 7 && e[6] == 2 && e[7] == DevReport.Missing), "Readback timing and missing V/S feedback");
        check(!System.Text.Encoding.UTF8.GetString(snapshot).Contains("PRIVATE") && noWrites == sim.Outputs.Count,
              "Passive diagnostics omit aircraft titles and never dispatch controls");
        report.Identify("Airbus livery", false, "A21N");
        check(report.ProbeFenix && AircraftControls.Identify("Airbus livery", false) == AircraftPanel.Standard,
            "A321 model can probe the FCU without enabling a custom command path");
    }
}
