using System.IO.Compression;
using System.Text.Json;
using Session = EscortPlane2024.FollowerTests.Session;

namespace EscortPlane2024;

internal static class FlightFeatureTests
{
    internal static void Run(Diagnostics log, Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        FlightMotionTests.Run(log, check, now);
        var darkCaption = MainForm.CaptionColors("dark", false, false);
        var lightCaption = MainForm.CaptionColors("light", true, false);
        check(darkCaption == (0x352417, 0xf7ece0) && lightCaption == (0xffffff, 0x402a17),
            "Explicit themes keep caption and text colours in sync with the panel, independent of the OS theme");
        check(MainForm.CaptionColors("system", true, false) == darkCaption &&
            MainForm.CaptionColors("system", false, false) == lightCaption &&
            MainForm.CaptionColors("dark", false, true) == (-1,-1),
            "System follows the WebView's active colour scheme and high contrast restores Windows colours");
        var savedLayout = new WindowLayout("DISPLAY2", 140, 80, 96, 922, true, true, true);
        check(savedLayout.Position(new Rectangle(-1920, 40, 1920, 1040), new Size(526, 240), 96) == new Point(-1780,120),
            "A monitor left of the primary display keeps its work-area offset");
        check(savedLayout.Position(new Rectangle(0, 0, 1600, 900), new Size(860, 670), 144) == new Point(210,120),
            "Restored window position follows the current display scale");
        check((savedLayout with { X = int.MaxValue, Y = -100 }).Position(new Rectangle(0,0,1200,850),
            new Size(930, 810), 96) == new Point(270,0), "Out-of-bounds window positions keep the title bar on screen");
        check(WindowLayout.Fit(new Rectangle(20,40,480,330), new Size(820,550), new Point(900,900)) == new Point(20,40),
            "On smaller displays a restored oversized window remains reachable");
        check(JsonSerializer.Deserialize<WindowLayout>(JsonSerializer.Serialize(savedLayout)) == savedLayout,
            "Compact mode preserves the expanded settings and hidden list independently");
        var narrow = savedLayout with { Narrow = true, Compact = false, NarrowWidth = 636, CompactWidth = 590, NarrowGrowth = 94 };
        check(JsonSerializer.Deserialize<WindowLayout>(JsonSerializer.Serialize(narrow)) == narrow,
            "Each view retains its own size and narrow mode remembers the full-view list preference");
        var old = JsonSerializer.Deserialize<WindowLayout>("""{"Monitor":"DISPLAY2","NormalWidth":922,"Compact":true}""");
        check(old is { Compact: true, Narrow: false, CompactWidth: 518, NarrowWidth: 564 },
            "Existing layout records retain their mode and receive usable defaults for new widths");
        var room = new Size(1904, 1016);
        var fit = WindowFit.Measure(room, 120, 800, 896, 517, 48);
        check(fit.Zoom == 1 && fit.Minimum == new Size(1000, 647) && fit.Client == new Size(1120, 707),
            "Minimum client height includes every row, rounded up at fractional DPI");
        check(WindowFit.Measure(room, 96, 800, 620, 517, 0).Client == new Size(800, 517),
            "Dragging below the layout minimum cannot remove controls");
        var shortDisplay = WindowFit.Measure(new Size(1350, 678), 144, 800, 1000, 834, 200);
        check(shortDisplay.Zoom is > 0 and < 1 && shortDisplay.Minimum.Height <= 678 &&
            shortDisplay.Client.Height == 678 && shortDisplay.Client.Width <= 1350,
            "An oversized layout fits a short high-DPI work area without hiding its status row");
        var portrait = WindowFit.Measure(new Size(730, 1240), 120, 800, 896, 517, 0);
        check(portrait.Zoom is > 0 and < 1 && portrait.Minimum.Width <= 730 && portrait.Client.Width == 730,
            "A portrait screen limits the window width including minimum size");
        var sim = new Session(now);
        var testPanel = sim.StandardState! with { Available = true, MasterEngaged = true, VsMode = false, Vs = 1200, ReceivedAt = now };
        check(AutopilotReadback.DisplayModes(testPanel, true, now) == (true, false),
            "An altitude hold with a nonzero selected rate does not light the V/S lamp");
        check(AutopilotReadback.DisplayModes(testPanel with { VsMode = true, Vs = 0 }, true, now) == (true, true),
            "V/S can be engaged at zero feet per minute");
        check(AutopilotReadback.DisplayModes(testPanel with { MasterEngaged = false, VsMode = true }, true, now) == (false, true),
            "The two mode indicators are independent");
        check(AutopilotReadback.DisplayModes(testPanel with { VsModeKnown = false }, true, now) == (true, (bool?)null)
            && AutopilotReadback.DisplayModes(testPanel with { MasterKnown = false }, true, now) == ((bool?)null, false),
            "An unknown switch does not turn the other switch grey");
        (bool? Master, bool? Vertical) unknown = (null, null);
        check(AutopilotReadback.DisplayModes(null, true, now) == unknown &&
            AutopilotReadback.DisplayModes(testPanel, false, now) == unknown &&
            AutopilotReadback.DisplayModes(testPanel with { Available = false }, true, now) == unknown &&
            AutopilotReadback.DisplayModes(testPanel, true, now.AddMilliseconds(3001)) == unknown,
            "Disconnected, unavailable and stale panels do not claim either state");
        var lamps = new BoeingHeadingFeedback();
        lamps.Observe(0, 1, 0, now);
        check(lamps.Action(now.AddSeconds(1)) == null, "One heading sample cannot trigger a cockpit step");
        lamps.Observe(0, 1, 0, now.AddSeconds(1));
        check(lamps.Action(now.AddSeconds(1))?.Contains("HDG SEL") == true, "Confirmed heading hold prompts the pilot for HDG SEL");
        lamps.Observe(1, 0, 0, now.AddSeconds(2));
        check(lamps.Action(now.AddSeconds(2)) == null, "Heading select clears the step immediately");
        lamps.Observe(1, 0, 1, now.AddSeconds(3));
        lamps.Observe(1, 0, 1, now.AddSeconds(4));
        check(lamps.Action(now.AddSeconds(4))?.Contains("TRK") == true && lamps.Action(now.AddSeconds(7)) == null,
            "Track select and heading select differ and stale data cannot trigger a prompt");
        foreach (var value in new[] { 0d, 1d, double.NaN })
        {
            lamps.Observe(value, value, 0, now);
            lamps.Observe(value, value, 0, now.AddSeconds(1));
            check(lamps.Action(now.AddSeconds(1)) == null, "Missing or inconsistent lamp data is silent " + value);
        }
        check(PilotAdvice.CockpitStep("Waiting for AP") == null && PilotAdvice.CockpitStep("Waiting for fresh lead data") == null &&
            PilotAdvice.CockpitStep("AP not confirmed. Check cockpit.") != null, "An automatic request gets time to complete before prompting");
        check(PilotAdvice.CockpitStep("AP not confirmed. Check cockpit.", testPanel) == null &&
            PilotAdvice.CockpitStep("VERTICAL not confirmed. Check cockpit.", testPanel) != null &&
            PilotAdvice.CockpitStep("VERTICAL not confirmed. Check cockpit.", testPanel with { VsMode = true }) == null,
            "Confirmed AP and V/S clear only their own prompt");
        check(PilotAdvice.CockpitStep("Waiting to resume: Select heading on the FCU")?.Contains("FCU") == true &&
            PilotAdvice.CockpitStep("PMDG speed window is blank — select a speed mode first")?.Contains("PMDG") == true,
            "Manual cockpit steps cover Airbus and PMDG");
        var previewOnly = new FollowerController(sim, log) { Settings = new(Assist: true) };
        previewOnly.SetPilotOnly(true);
        previewOnly.Tick(now);
        check(PilotAdvice.Usable(previewOnly.Preview, previewOnly.DataBlockReason(now)) && sim.Outputs.Count == 0 &&
            sim.ModeRequests == 0, "Manual suggestions can be computed without touching the aircraft");
        check(!PilotAdvice.Usable(previewOnly.Preview, previewOnly.DataBlockReason(now.AddSeconds(4))) &&
            !PilotAdvice.Usable(null, null), "A stale or missing solution clears the pilot targets");
        previewOnly.Engage(now);
        var requested = new List<string>();
        new ModePreparation().Advance(sim, previewOnly, now, requested.Add, out _);
        check(!previewOnly.Active && requested.Count == 0 && previewOnly.BlockReason(now) == "Read only",
            "Read only blocks engagement and cockpit assistance independently of the UI");
        var manualSession = new Session(now) { OwnTitle = "PMDG 777", StandardState = null };
        var manual = new FollowerController(manualSession, log);
        manual.SetPilotOnly(true);
        manual.Tick(now);
        check(PilotAdvice.Usable(manual.Preview, manual.DataBlockReason(now)) && manualSession.Outputs.Count == 0,
            "Pilot targets only require flight data, even with no control adapter");
        manualSession.Flight = manualSession.Flight! with { StallWarning = true };
        check(!PilotAdvice.Usable(manual.Preview, manual.DataBlockReason(now)), "Do not show formation targets during a stall warning");
        manual.SetPilotOnly(false);
        check(manual.Preview == null && manual.BlockReason(now)?.StartsWith("Unsupported PMDG") == true,
            "Leaving Read only clears suggestions and restores cockpit checks");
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
        check(AutopilotReadback.DisplayModes(fcu.Resolve(testPanel with { MasterEngaged = false, VsMode = true }), true, now)
            == (true, (bool?)null), "Fenix AP1 can be active while track/FPA leaves V/S unavailable");
        fields.Clear(); fcu.Select("iniBuilds A350", Define);
        check(fcu.Resolve(sim.StandardState) == null, "No stale FCU data on aircraft change");
        Feed(new() { { "INI_ALTITUDE_DIAL", 19000 }, { "INI_AIRSPEED_DIAL", 78 }, { "INI_AIRSPEED_IS_MACH", 1 }, { "INI_VVI_DIAL", 800 } });
        check(fcu.Resolve(sim.StandardState) is { Mach: .78, MachMode: true, Vs: 800, Altitude: 19000 } && fcu.Block(new()) == null,
            "iniBuilds FCU normalizes Mach and reads vertical speed");
        check(AutopilotReadback.DisplayModes(fcu.Resolve(testPanel), true, now) == (true, false),
            "An iniBuilds dial value alone cannot indicate V/S mode");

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
        var jet = new Session(now) { OwnTitle = "787-10" };
        var idle = new FollowerController(jet, log);
        var lampsReport = new DevReport { ReadOnly = true };
        lampsReport.Identify(jet.OwnTitle, false);
        lampsReport.ObserveBoeing(now, [0,1,0,1,1,0,0,0]);
        lampsReport.Record(now, jet, idle, 0);
        lampsReport.ObserveBoeing(now.AddMilliseconds(120), [1,0,1,0,0,1,1,1]);
        lampsReport.Record(now.AddMilliseconds(120), jet, idle, 0);
        lampsReport.Record(now.AddMilliseconds(160), jet, idle, 0);
        int[] LampFlags() => JsonSerializer.Deserialize<ReportEnvelope>(lampsReport.Json(), RelayClient.Json)!
            .Events.Where(row => row[2] == 5 && row.Length == 21).Select(row => (int)row[16]).ToArray();
        var observed = LampFlags();
        check(observed.Length == 2 && observed[0] >> 8 == 53 && observed[1] >> 8 == 459 &&
            (observed[1] & 128) != 0 && lampsReport.Count == 1 && jet.Outputs.Count == 0 && jet.ModeRequests == 0,
            "787 lamp changes preserve settings without extra flight samples, a lead or autopilot commands");
        lampsReport.Record(now.AddSeconds(3), jet, idle, 0);
        check((LampFlags()[^1] >> 8) == 0, "Expired 787 indications do not persist");
        lampsReport.ObserveBoeing(now.AddSeconds(4), [0,0,double.NaN,0,0,0,0,0]);
        lampsReport.Record(now.AddSeconds(4), jet, idle, 0);
        check((LampFlags()[^1] >> 8) == 0, "Incomplete 787 data does not claim a panel reading");
        lampsReport.ObserveBoeing(now.AddSeconds(5), [1,0,0,0,0,0,0,0]);
        jet.OwnTitle = "Fenix A321";
        lampsReport.Record(now.AddSeconds(5), jet, idle, 0);
        check((LampFlags()[^1] >> 8) == 0, "Aircraft change clears 787 diagnostic flags");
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
        Task.Run(() => TestStreaming(check, log)).GetAwaiter().GetResult();
    }

    private static async Task TestStreaming(Action<bool, string> check, Diagnostics log)
    {
        var folder = Directory.CreateTempSubdirectory("WingMan-stream-").FullName;
        try
        {
            var now = DateTimeOffset.UtcNow;
            var host = new Uri("https://wingman.rogiermaas.nl/");
            var bad = new Uri("https://example.net/");
            var ids = new List<string>();
            bool allowed = false;
            Task<bool> Send(Uri server, string token, string id, byte[] data, CancellationToken cancel)
            {
                ids.Add(id);
                return Task.FromResult(allowed);
            }
            var sim = new Session(now);
            var controller = new FollowerController(sim, log);
            controller.Engage(now); controller.Tick(now);
            var report = new DevReport();
            report.Record(now, sim, controller, 1);
            check(report.Stream == null && Directory.GetFiles(folder).Length == 0, "No queue or network activity without an attached stream");
            var oldOptions = JsonSerializer.Deserialize<MainForm.Options>(
                """{"Dev":true,"Route":true,"Auto":true,"Hold":false,"Assist":false,"Ceiling":37000,"Theme":"dark","Circle":900}""")!;
            check(!oldOptions.DevAutoSend && oldOptions.Route && oldOptions.Theme == "dark" && oldOptions.Ceiling == 37000,
                "The old local-only preference never opts a pilot into automatic uploads");
            var enabled = oldOptions with { DevAutoSend = true };
            check(JsonSerializer.Deserialize<MainForm.Options>(JsonSerializer.Serialize(enabled)) == enabled,
                "A single Dev mode setting persists with flight options on restart");
            var stream = report.Stream = new DiagnosticStream(folder, sender: Send);
            now = now.AddSeconds(1); sim.Refresh(now, 1);
            sim.OwnTitle = "787-10";
            report.Identify(sim.OwnTitle, false);
            report.Observe(now,14,new double[24]);
            report.ObserveBoeing(now, [1,0,0,0,1,0,0,0]);
            report.Record(now, sim, controller, 2);
            stream.Tick(now.AddSeconds(11), bad, "token"); await stream.Idle;
            var first = Directory.GetFiles(folder).Single();
            check(stream.Count == 1 && ids.Count == 0 && stream.Used > 0, "Untrusted relay cannot receive queued diagnostics");
            DiagnosticPart part;
            using (var file = File.OpenRead(first))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
                part = JsonSerializer.Deserialize<DiagnosticPart>(gzip, RelayClient.Json)!;
            check(part.Events.Any(r=>r[2]==14 && r.Length==27),"Ground trace included in the compressed stream");
            check(part.Events.Any(r => r[1] == 1 && r[2] == 5 && r.Length == 21 && (int)r[16] >> 8 == 35),
                "Compressed auto-send parts contain 787 HDG SEL and VNAV lamp observations");
            check(part.Samples.Length == 1 && part.Samples[0][17] == 2 && part.Events.Any(r => r[2] == 10 && r.Length == 21)
                && part.Events.Any(r => r[2] == 11 && r.Length == 22) && part.Events.Any(r => r[2] == 12 && r.Length == 12),
                "Only new rows after consent, with settings, motion and lead timing");
            stream.Tick(now.AddSeconds(12), host, "key"); await stream.Idle;
            check(ids.SequenceEqual([part.Receipt]) && File.Exists(first), "Missing receipt retains the exact part");
            stream.Tick(now.AddSeconds(13), host, "key"); await stream.Idle;
            check(ids.Count == 1, "Retry delay avoids upload loops");
            stream.Tick(now.AddSeconds(14), null, null); await stream.Idle;
            await stream.FinishAsync();
            check(Directory.GetFiles(folder).Length == 2, "Offline update keeps the unconfirmed part and final marker");
            allowed = true;
            stream = new DiagnosticStream(folder, sender: Send);
            for (int i = 0; i < 2; i++) { stream.Tick(now.AddSeconds(15 + i), host, "new-key"); await stream.Idle; }
            check(ids.Count == 3 && ids[0] == ids[1] && ids[1] != ids[2] && stream.Count == 0 && Directory.GetFiles(folder).Length == 0,
                "Restart retries with a new connection and removes only confirmed parts");
            await stream.FinishAsync();
            stream = new DiagnosticStream(folder, 16384, Send);
            for (int i = 0; i < 3; i++)
            {
                stream.Add(now, false, [0, 4, 8, 2, 1]);
                now = now.AddSeconds(11); stream.Tick(now, null, null); await stream.Idle;
            }
            stream.Add(now, false, [1, 4, 8, 2, 1]);
            check(stream.Blocked && stream.Skipped == 1 && stream.Count == 3, "Full queue preserves old data and records dropped rows");
            await stream.FinishAsync();
            check(Directory.GetFiles(folder).Length == 4, "Queue headroom preserves the final marker at capacity");
            stream = new DiagnosticStream(folder, sender: Send);
            await stream.FinishAsync(discard: true);
            check(!Directory.EnumerateFiles(folder).Any(), "Withdrawing consent clears queued parts");
            check(DiagnosticStream.Limit == 128 * 1024 * 1024, "Dev mode reserves a 128 MiB queue");
            stream = new DiagnosticStream(folder, sender: Send, compressor: _ => throw new InvalidDataException());
            stream.Add(now, false, [0,4,8,2,1]);
            stream.Tick(now.AddSeconds(11), null, null); await stream.Idle;
            var rawPath = Directory.GetFiles(folder, "*.json").Single();
            var raw = JsonSerializer.Deserialize<DiagnosticPart>(File.ReadAllBytes(rawPath), RelayClient.Json)!;
            check(!stream.Blocked && stream.Count == 1 && raw.Events.Single().SequenceEqual(new double[] {0,4,8,2,1}),
                "Compression failure silently preserves every value as plain JSON");
            await stream.FinishAsync();
            File.Move(rawPath, rawPath + ".writing");
            stream = new DiagnosticStream(folder, sender: Send);
            allowed = false;
            stream.Tick(now.AddSeconds(15), host, "key"); await stream.Idle;
            check(File.Exists(rawPath) && stream.Count == 2 && ids.Last() == raw.Receipt && stream.Sent == 0,
                "Plain JSON survives an interrupted rename, restart and missing receipt");
            allowed = true;
            for (int i = 0; i < 2; i++) { stream.Tick(now.AddSeconds(18 + i), host, "key"); await stream.Idle; }
            check(stream.Count == 0 && stream.Sent == 2 && stream.Used == 0 && !Directory.EnumerateFiles(folder).Any(),
                "Plain JSON is cleared only after matching receipts");
            await stream.FinishAsync();
            var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string? interrupted = null;
            stream = new DiagnosticStream(folder, sender: async (uri, key, id, data, ct) =>
            {
                if (interrupted != null) return interrupted == id;
                interrupted = id;
                began.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return true;
            });
            stream.Add(now, false, [1, 4, 8, 2, 1]);
            stream.Tick(now.AddSeconds(11), host, "key", UploadPolicy.Flying);
            await began.Task.WaitAsync(TimeSpan.FromSeconds(3));
            stream.Tick(now.AddMilliseconds(11100), host, "key", UploadPolicy.Paused);
            await stream.Idle;
            check(stream.Count == 1 && stream.Sent == 0 && !stream.Uploading, "Latency pause cancels in-flight POST and retains the part");
            stream.Tick(now.AddSeconds(28), host, "key", UploadPolicy.Flying);
            await stream.Idle;
            check(stream.Sent == 1 && stream.Count == 0, "Identical interrupted part is acknowledged on retry");
            await stream.FinishAsync(true);
            stream = new DiagnosticStream(folder, sender: Send);
            var series = new DevReport { Stream = stream };
            for (int i = 0; i < 90020; i++)
            {
                series.Failure(now.AddMilliseconds(i * 100), 2, false);
                if (i % 100 == 99) { stream.Tick(now.AddMilliseconds(i * 100), null, null); await stream.Idle; }
            }
            await stream.FinishAsync();
            var total = 0; var parts = 0;
            foreach (var path in Directory.GetFiles(folder).Order())
            {
                using var f = File.OpenRead(path);
                using var gz = new GZipStream(f, CompressionMode.Decompress);
                var batch = JsonSerializer.Deserialize<DiagnosticPart>(gz, RelayClient.Json)!;
                total += batch.Events.Length;
                if (batch.Part != parts++) throw new Exception("Sequence gap");
            }
            check(total == 90020 && series.Rolling && series.Events < 90020 && stream.Skipped == 0,
                "Long recording survives the two-hour and 90000-event local snapshot limits");
        }
        finally { Directory.Delete(folder, true); }
    }
}
