using System.Security.Cryptography;
using System.Text.Json;
using System.IO.Compression;

namespace EscortPlane2024;

internal static class NetworkTests
{
    public static void Run(Action<bool, string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var id = Guid.NewGuid().ToString("N"); var tracks = new RelayTracks();
        var sample = new RelayTelemetry(1, now.ToUnixTimeMilliseconds(), 0, 52, 5, 10000, 250, 90, 95, 0, "Boeing 787", false, false, 1,
            "Boeing", "B78X", "PH-TEST", "Test livery");
        check(tracks.Accept(id, "Lead", sample, now, now), "Relay accepts fresh GPS telemetry with aircraft details");
        double[] actual=[577,100,100,100,0,0,0,0,0,0,-12.1,10.2,-2.74,double.NaN];
        var exterior=AircraftExterior.Encode(i=>actual[i]);
        check(AircraftExterior.Valid(exterior) && exterior.SequenceEqual(new[]{65,100,100,100,0,0,0,0,0,0,-121,102,-27,9999}),
            "Share only external lights, measured gear, flaps, slats, spoilers and signed control angles");
        double[] switches=[1,1,1,1,0,0,0,0];
        var fenixLights=ExteriorPanel.Fenix(i=>switches[i]);
        var dark=exterior.ToArray(); dark[0]=0;
        check(ExteriorPanel.Apply(dark,fenixLights,false)[0]==11 && dark[0]==0,
            "Fenix beacon, navigation and nose taxi switches override a dark MSFS mask without mutating it");
        check(ExteriorPanel.Apply(dark,fenixLights,true)[0]==27, "Fenix AUTO strobe follows airborne state");
        switches=[1,2,2,2,1,1,1,2];
        check(ExteriorPanel.Apply(dark,ExteriorPanel.Fenix(i=>switches[i]),false)[0]==159,
            "Fenix takeoff lights, one landing switch ON, wing and manual strobe");
        check(ExteriorPanel.Fenix(i=>0)==0 && ExteriorPanel.Fenix(i=>double.NaN)==0 &&
            ExteriorPanel.Fenix(i=>i==4?2:1)==0 && ExteriorPanel.Apply(exterior,0,false)==exterior,
            "Missing or illegal switches retain standard lights");
        var panelBytes=new byte[Pmdg737.DataSize];
        panelBytes[376]=panelBytes[377]=panelBytes[491]=1;
        BitConverter.GetBytes(5f).CopyTo(panelBytes,492); BitConverter.GetBytes(5f).CopyTo(panelBytes,496);
        int panel=ExteriorPanel.Pmdg(panelBytes);
        var indicated=ExteriorPanel.Apply(exterior,panel,false);
        check(panel==(0x20000|11|5<<4|5<<10) && indicated[6]==9999 && indicated[7]==9999 && exterior[6]==0,
            "PMDG Flaps 5 with LE EXT does not advertise an incorrect zero slat reading");
        panelBytes[491]=0; panelBytes[490]=1;
        check((ExteriorPanel.Pmdg(panelBytes)&12)==4 && ExteriorPanel.Pmdg([])==0,
            "PMDG LE transit is distinct from extended, missing packet has no panel");
        check(JsonSerializer.SerializeToElement(RelayClient.Motion(sample with {Exterior=indicated,LightPanel=panel}),
            RelayClient.Json).GetProperty("lightPanel").GetInt32()==panel,"Preserve panel in compact telemetry");
        var wireMotion=JsonSerializer.SerializeToElement(RelayClient.Motion(sample with {Exterior=exterior}),RelayClient.Json);
        check(wireMotion.GetProperty("exterior").Deserialize<int[]>()!.SequenceEqual(exterior) &&
            !AircraftExterior.Valid([1,2]) && !AircraftExterior.Valid([512,..exterior.Skip(1)]),
            "Compact flight telemetry preserves valid visual data and rejects invalid light bits");
        var full = JsonSerializer.SerializeToUtf8Bytes(new { type = "telemetry", telemetry = sample }, RelayClient.Json);
        var compactBytes = JsonSerializer.SerializeToUtf8Bytes(new { type = "telemetry", sameAircraft = true, telemetry = RelayClient.Motion(sample) }, RelayClient.Json);
        check(compactBytes.Length < full.Length && RelayClient.SameAircraft(sample, sample with { GroundSpeedKnots = 222 }) &&
            !RelayClient.SameAircraft(sample, sample with { Livery = "Different" }), "Compact telemetry omits only stable aircraft details");
        var priority = new LivePriority();
        check(priority.Evaluate(now, true, false, false) == UploadPolicy.Paused, "Wait for a live ping baseline");
        for (int i = 0; i < 4; i++) priority.Pong(now.AddSeconds(i), 22 + i);
        check(priority.Evaluate(now.AddSeconds(3), true, false, false) == UploadPolicy.Parked, "Faster uploads after three seconds parked");
        check(priority.Evaluate(now.AddSeconds(3), false, true, false) == UploadPolicy.Flying, "Taxi or flight immediately lowers upload rate");
        priority.Pong(now.AddSeconds(4), 91);
        check(priority.Evaluate(now.AddSeconds(4), false, true, false) == UploadPolicy.Paused && priority.Pauses == 1, "Ping jump during upload suspends diagnostics");
        for (int i = 5; i <= 19; i++) priority.Pong(now.AddSeconds(i), 24);
        check(priority.Evaluate(now.AddSeconds(19), false, false, false) == UploadPolicy.Flying, "Good pings resume delivery after a quiet period");
        check(priority.Evaluate(now.AddSeconds(22), false, false, false) == UploadPolicy.Paused, "Missing heartbeat protects live traffic");
        priority.Reset(); priority.Pong(now, 210);
        check(priority.Evaluate(now, false, false, false) == UploadPolicy.Paused, "High absolute latency holds uploads");
        var agl = sample with { AboveGroundFeet = 800 };
        check(JsonSerializer.Deserialize<RelayTelemetry>(JsonSerializer.Serialize(agl, RelayClient.Json), RelayClient.Json)?.AboveGroundFeet == 800
            && sample.AboveGroundFeet == null && sample.Valid, "Optional AGL round trips while older telemetry remains compatible");
        check(!(sample with { AboveGroundFeet = double.NaN }).Valid && !(sample with { AboveGroundFeet = -2000 }).Valid,
            "Invalid lead height cannot enter circling guidance");
        check(!tracks.Accept(id, "Lead", sample, now, now), "Relay rejects duplicate sequences");
        check(!tracks.Accept(id, "Lead", sample with { Sequence = 2, SampleTimeMs = sample.SampleTimeMs + 1 }, now.AddSeconds(-3), now), "Delayed network positions cannot become fresh");
        check(!tracks.Accept(id, "Lead", sample with { Sequence = 2, SampleTimeMs = sample.SampleTimeMs + 1, Paused = true }, now.AddMilliseconds(1), now), "Paused leads cannot update a live track");
        check(!tracks.Accept(id, "Lead", sample with { Sequence = 2, SampleTimeMs = sample.SampleTimeMs + 1, SimRate = 2 }, now.AddMilliseconds(1), now), "Accelerated simulator data is rejected");
        check(!(sample with { Latitude = double.NaN }).Valid && !(sample with { Livery = new string('x', 161) }).Valid, "Telemetry rejects invalid numbers and oversized metadata");
        check(RelayTracks.Contact(id).TrackingId != new ContactId(false, RelayTracks.Contact(id).Value).TrackingId
            && RelayTracks.Contact(id).TrackingId != new ContactId(true, RelayTracks.Contact(id).Value).TrackingId, "Relay IDs do not overlap native traffic IDs");
        check(tracks.Contacts(now)[0].Position!.AltitudeFeet == 10000, "Relay altitude uses feet consistently");
        check(RelayClient.ServerUri("https://wingman.rogiermaas.nl").AbsoluteUri == "https://wingman.rogiermaas.nl/", "Default server URL resolves endpoint paths");
        check(Throws(() => RelayClient.ServerUri("http://example.com")) && Throws(() => RelayClient.ServerUri("https://user:pass@example.com")), "External relay URLs require HTTPS and no embedded credentials");
        var motion = new TargetEstimator("Lead") { FastTelemetry = true };
        var origin = new Position(52, 5, 10000);
        for (int i = 0; i < 10; i++)
        {
            var at = now.AddMilliseconds(i * 100); var position = FormationGeometry.Offset(origin, 0, 250 * (i * .1) / 3600, 0);
            motion.Observe(new(123, "Lead", "787", position.Latitude, position.Longitude, 10000 * .3048, 95, false, at, at));
        }
        check(motion.GroundSpeedKnots is > 249 and < 251 && motion.GroundTrackDegrees is > 89 and < 91, "Ten-Hz telemetry acquires real ground motion in under a second");
        check(motion.Observe(new(123, "Lead", "787", 55, 5, 3048, 95, false, now.AddSeconds(1), now.AddSeconds(1))) != null, "Fast telemetry still rejects teleports");
        using var rsa = RSA.Create(2048); var publicKey = rsa.ExportSubjectPublicKeyInfoPem();
        var manifest = new ReleaseManifest("1.2.0", 1, "WingMan-1.2.0-win-x64.zip", new string('a', 64), 1234, now.ToString("O"));
        SignedRelease Sign(ReleaseManifest m)
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(m, RelayClient.Json);
            return new(Convert.ToBase64String(payload), Convert.ToBase64String(rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
        }
        var valid = Sign(manifest);
        check(ApplicationUpdates.Verify(valid, publicKey).Manifest.Version == "1.2.0", "Publisher signature accepted");
        check(Throws(() => ApplicationUpdates.Verify(valid with { Payload = Convert.ToBase64String("tampered"u8.ToArray()) }, publicKey)), "Modified update metadata rejected");
        check(Throws(() => ApplicationUpdates.Verify(Sign(manifest with { File = "../../evil.zip" }), publicKey)), "Signed filename cannot traverse directories");
        using var stranger = RSA.Create(2048);
        check(Throws(() => ApplicationUpdates.Verify(valid, stranger.ExportSubjectPublicKeyInfoPem())), "Unknown publishers rejected");
        var dir = Path.Combine(Path.GetTempPath(), "WingMan-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        try
        {
            var zip = Path.Combine(dir, "test.zip"); using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create)) { using var writer = new StreamWriter(archive.CreateEntry("../WingMan.exe").Open()); writer.Write("unsafe"); }
            check(Throws(() => ApplicationUpdates.ExtractExecutable(zip, Path.Combine(dir, "out.exe"))), "Update archive rejects traversal entries");
        }
        finally { Directory.Delete(dir, true); }
        CheckUpdateCleanup(check);
    }
    private static bool Throws(Action action) { try { action(); return false; } catch { return true; } }

    private static void CheckUpdateCleanup(Action<bool, string> check)
    {
        var fixture = Directory.CreateTempSubdirectory("WingMan-cleanup-").FullName;
        var updates = Directory.CreateDirectory(Path.Combine(fixture, "updates")).FullName;
        string Job(string marker)
        {
            var directory = Directory.CreateDirectory(Path.Combine(updates, Guid.NewGuid().ToString("N"))).FullName;
            File.WriteAllText(Path.Combine(directory, "update.zip"), "archive");
            if (marker.Length > 0) File.WriteAllText(Path.Combine(directory, marker), "result");
            return directory;
        }
        try
        {
            var completed = Job("result.txt");
            var failed = Job("update-error.txt");
            var abandoned = Job("");
            Directory.SetLastWriteTimeUtc(abandoned, DateTime.UtcNow.AddHours(-1));
            var active = Job("");
            var preserved = Job("update-error.txt");
            var unknown = Directory.CreateDirectory(Path.Combine(updates, "other-files")).FullName;
            var manual = Path.Combine(fixture, "manual.txt");
            File.WriteAllText(manual, "settings");
            var exe = Path.Combine(fixture, "WingMan.exe");
            File.WriteAllText(exe + ".previous", "rollback");
            File.WriteAllText(exe + ".new", "staging");
            using (var held = ApplicationUpdates.OpenCleanupLock(updates)!)
                check(ApplicationUpdates.OpenCleanupLock(updates) == null, "Update cleanup cannot acquire an updater's active lock");

            var now = DateTimeOffset.UtcNow;
            ApplicationUpdates.SweepFiles(updates, exe, preserved, confirmed: false, now);
            check(!Directory.Exists(completed) && !Directory.Exists(failed) && !Directory.Exists(abandoned),
                "Cleanup removes old completed, failed and abandoned update files");
            check(Directory.Exists(active) && Directory.Exists(preserved) && Directory.Exists(unknown) && File.Exists(manual),
                "Cleanup respects fresh work, the current job and unrelated paths");
            check(!File.Exists(exe + ".new") && File.Exists(exe + ".previous"), "Cleanup keeps the rollback executable until startup is confirmed");
            ApplicationUpdates.SweepFiles(updates, exe, null, confirmed: true, now);
            check(!File.Exists(exe + ".previous") && !Directory.Exists(preserved), "Confirmed startup releases the rollback executable and old job");
        }
        finally { Directory.Delete(fixture, true); }
    }

    public static async Task<int> Integration(string server, Diagnostics log, bool publicDiscovery = false)
    {
        using var lead = new RelayClient(); using var follower = new RelayClient();
        var leadId = Guid.NewGuid().ToString("N"); var followerId = Guid.NewGuid().ToString("N"); var tracks = new RelayTracks();
        lead.Start(new(Server: server, Room: publicDiscovery ? "PUBLIC" : "", Name: "Lead test", Id: leadId, Token: new string('a', 32)), !publicDiscovery);
        var until = DateTimeOffset.UtcNow.AddSeconds(15); var joined = false; var configured = false; long sequence = 0; int received = 0; double maxAge = 0;
        var next = DateTimeOffset.MinValue; var began = DateTimeOffset.UtcNow;
        string? reportKey = null;
        bool diagnosticParts = false, presence = false;
        try
        {
            while (DateTimeOffset.UtcNow < until && received < 20)
            {
                lead.Drain((m, at) => { if (m.GetProperty("type").GetString() == "error") throw new Exception(m.ToString()); });
                if (lead.Connected && !joined) { follower.Start(new(Server: server, Room: lead.Room, Name: "Follower test", Id: followerId, Token: new string('b', 32), Share: false), false); joined = true; }
                follower.Drain((m, at) =>
                {
                    var type = m.GetProperty("type").GetString();
                    if (type == "roster" && !presence)
                    {
                        var roster = m.GetProperty("members").Deserialize<RelayMember[]>(RelayClient.Json)!;
                        presence = NearbyAircraft.Build(roster, tracks, [], [], null, DateTimeOffset.UtcNow, followerId, "", true, false)
                            .Any(r => r.RelayId == leadId && r.Name == "Lead test" && r.AppOnly && !r.CanFollow);
                    }
                    if (type == "welcome" && m.TryGetProperty("reportKey", out var key)) reportKey = key.GetString();
                    if (type == "welcome" && m.TryGetProperty("diagnosticParts", out var capability)) diagnosticParts = capability.GetBoolean();
                    if (type == "error") throw new Exception(m.ToString());
                    if (type == "telemetry" && follower.ClockReady)
                    {
                        var sample = m.GetProperty("telemetry").Deserialize<RelayTelemetry>(RelayClient.Json)!;
                        if (sample.Model != "787") throw new IOException("Missing compact aircraft metadata");
                        var time = DateTimeOffset.FromUnixTimeMilliseconds((long)(m.GetProperty("serverTimeMs").GetInt64() - follower.ServerOffsetMs));
                        if (!tracks.Accept(leadId, "Lead test", sample, time, DateTimeOffset.UtcNow)) throw new Exception("Client rejected fresh sample");
                        maxAge = Math.Max(maxAge, (DateTimeOffset.UtcNow - time).TotalMilliseconds); received++;
                    }
                });
                if (presence && follower.Connected && !configured) { follower.Send(new { type = "configure", share = false, lead = leadId }); configured = true; }
                var now = DateTimeOffset.UtcNow;
                if (presence && lead.Connected && follower.ClockReady && now >= next)
                {
                    next = now.AddMilliseconds(100); var p = FormationGeometry.Offset(new(52, 5, 10000), 0, 250 * (now - began).TotalSeconds / 3600, 0);
                    lead.Publish(new RelayTelemetry(++sequence, now.ToUnixTimeMilliseconds(), 0, p.Latitude, p.Longitude, 10000, 250, 90, 95, 0, "787", false, false, 1), true);
                }
                await Task.Delay(10);
            }
            bool localReport = false;
            if (Program.DemoMode && RelayClient.ServerUri(server).IsLoopback && !string.IsNullOrEmpty(reportKey))
            {
                var test = new FollowerTests.Session(began);
                var report = new DevReport();
                var testFolder = Path.Combine(UserPreferences.DataRoot, "probe-" + Guid.NewGuid().ToString("N"));
                // Force the first batch through the plain JSON fallback. The final
                // one uses gzip. Both go through the real loopback HTTP client.
                int attempts = 0;
                if (diagnosticParts) report.Stream = new DiagnosticStream(testFolder, compressor: bytes =>
                    ++attempts == 1 ? throw new IOException("Synthetic compression failure") : DiagnosticStream.Gzip(bytes));
                var controller = new FollowerController(test, log);
                report.Record(began, test, controller, 42);
                report.Identify("FNX_321", false);
                report.Observe(began, 2, new double[AirbusPanel.FenixTrace.Length]);
                report.Sent(began, "heading", 90, false);
                report.Feedback(began.AddMilliseconds(150), new(245, 0, 90, 12000, 0, false, false, true, true, began.AddMilliseconds(120)));
                if (report.Stream is { } stream)
                {
                    stream.Tick(began.AddSeconds(12), RelayClient.ServerUri(server), reportKey);
                    await stream.Idle;
                    if (stream.Sent != 1 || stream.Count != 0) throw new IOException("Missing first diagnostic receipt");
                    report.Record(began.AddSeconds(13), test, controller, 42);
                    await Task.Delay(550);
                    await stream.FinishAsync();
                    if (stream.Sent != 2 || stream.Count != 0) throw new IOException("Closing receipt missing");
                    Directory.Delete(testFolder);
                }
                await report.SendAsync(RelayClient.ServerUri(server), reportKey, CancellationToken.None);
                localReport = report.Count == 0 && report.Events == 0;
                if (!localReport) throw new IOException("Sent local test report retained");
            }
            log.Write("relay_integration_summary", new { passed = presence && received == 20, presence, publicDiscovery, received, maxAge, follower.RoundTripMs, localReport, diagnosticParts });
            return presence && received == 20 ? 0 : 2;
        }
        finally { await lead.StopAsync(); await follower.StopAsync(); }
    }
}
