using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace EscortPlane2024;

internal sealed record FlightSummary(int Seconds, int InSlot, int Interruptions, int Stops, double MaxHorizontalFt,
    double MaxVerticalFt, int OrbitSeconds, int RouteSeconds, string LastStop, int[] Trend);

// Per-second aggregates never include names, location, tokens, route points or aircraft registrations.
internal sealed class FlightReview
{
    private DateTimeOffset previous;
    private double total, settled, orbit, route, maxDistance, maxHeight;
    private int interruptions, stops;
    private bool active, waiting;
    private string lastStop = "";
    private readonly Queue<int> trend = new();
    public void Observe(DateTimeOffset now, bool engaged, bool pending, GuidanceSolution? solution, string reason)
    {
        if (active && !engaged)
        {
            if (pending) interruptions++; else stops++;
            lastStop = reason;
        }
        else if (waiting && !pending && !engaged) { stops++; lastStop = reason; }
        var elapsed = active && engaged ? Math.Clamp((now - previous).TotalSeconds, 0, 2) : 0;
        var next = now.ToUnixTimeSeconds() != previous.ToUnixTimeSeconds();
        previous = now; active = engaged; waiting = pending;
        if (!engaged || solution == null) return;
        if (solution.Mode == "CIRCLE") { orbit += elapsed; return; }
        total += elapsed;
        if (solution.Route) route += elapsed;
        var h = Math.Sqrt(solution.AlongErrorNm * solution.AlongErrorNm + solution.CrossErrorNm * solution.CrossErrorNm)
            * FormationGeometry.FeetPerNm;
        var v = Math.Abs(solution.VerticalErrorFeet);
        if (!double.IsFinite(h + v)) return;
        if (h <= 150 && v <= 50) settled += elapsed;
        maxDistance = Math.Max(maxDistance, h); maxHeight = Math.Max(maxHeight, v);
        if (next) { trend.Enqueue((int)Math.Min(1000000, Math.Round(h))); if (trend.Count > 90) trend.Dequeue(); }
    }
    public FlightSummary Summary() => new((int)total, (int)settled, interruptions, stops, Math.Round(maxDistance),
        Math.Round(maxHeight), (int)orbit, (int)route, lastStop, trend.ToArray());
}

internal sealed record ReportEnvelope(int Schema, string Version, double[][] Samples, double[][] Events);
internal sealed partial class DevReport
{
    private readonly Queue<double[]> samples = new();
    private DateTimeOffset started, next;
    public int Count => samples.Count;
    public void Clear() { samples.Clear(); ClearCockpit(); started = next = default; }
    public void Record(DateTimeOffset now, IFollowerSession sim, FollowerController follower, double roundTrip)
    {
        if (!sim.Connected || sim.Own == null || sim.Flight == null) return;
        var native = sim as SimConnectManager;
        Identify(sim.OwnTitle, sim.Pmdg737Identified, native?.OwnDetails[1]);
        Feedback(now, follower.Readback);
        if (Stream != null) RecordContext(now, sim, follower);
        int lamps = now >= boeingAt && now - boeingAt <= TimeSpan.FromSeconds(2) ? boeingBits : 0;
        if (now < next && lamps == reportedBoeingBits) return;
        reportedBoeingBits = lamps;
        if (started == default) started = now;
        var own = sim.Own; var f = sim.Flight; var t = sim.Focus; var g = follower.Preview; var r = follower.Readback;
        var settings = follower.Settings;
        int flags = (settings.Speed ? 1 : 0) | (settings.Heading ? 2 : 0) | (settings.Altitude ? 4 : 0) | (settings.VerticalSpeed ? 8 : 0) |
            (settings.Route ? 16 : 0) | (settings.Assist ? 32 : 0) | (settings.AutoSmoothing ? 64 : 0) | (ReadOnly ? 128 : 0);
        Event(now, 5, [f.IndicatedAltitude,f.MagneticHeading,f.Mach,f.TrueAirspeed,f.AboveGround,f.OnGround,
            f.Flaps,f.Gear,f.BarberPoleIas??Missing,f.BarberPoleMach??Missing,g?.MagneticHeading??Missing,
            g?.AltitudeFeet??Missing,g?.Mach??Missing,flags | lamps | FlightObservations(sim, follower, now),(now-own.ReceivedAt).TotalMilliseconds,
            (now-f.ReceivedAt).TotalMilliseconds,r==null?Missing:(now-r.ReceivedAt).TotalMilliseconds,sim.Paused?1:0]);
        // A mode change may emit an extra context event, never an extra flight sample.
        if (now < next) return;
        next = now.AddSeconds(1);
        const double unknown = -99999;
        double[] row = [
            (now-started).TotalSeconds, f.SimRate, sim.Paused ? 1 : 0,
            follower.Active ? 1 : follower.WaitingForTelemetry ? 2 : 0,
            g?.Mode switch { "CAPTURE"=>1, "FOLLOW"=>2, "AHEAD HOLD"=>3, "CIRCLE"=>4, _=>0 },
            own.GroundSpeedKnots, own.IndicatedSpeedKnots, own.VerticalSpeedFpm, f.ThrottlePercent ?? unknown,
            g?.AlongErrorNm*FormationGeometry.FeetPerNm ?? unknown, g?.CrossErrorNm*FormationGeometry.FeetPerNm ?? unknown,
            g?.VerticalErrorFeet ?? unknown, t.Latest?.ReportedGroundSpeedKnots ?? unknown, t.CheckedSpeed ?? unknown,
            t.SamplesUsed,t.SpanSeconds,t.RejectedSamples,roundTrip,
            g?.Ias ?? unknown,r?.Ias ?? unknown,g?.VerticalSpeedFpm ?? unknown,r?.Vs ?? unknown,
            r?.MasterEngaged == true || sim.PmdgState?.Cmd == true ? 1:0, f.StallWarning ? 1:0
        ];
        for (int i = 0; i < row.Length; i++) row[i] = double.IsFinite(row[i]) ? Math.Round(row[i], 3) : unknown;
        samples.Enqueue(row);
        Stream?.Add(now, true, row);
        while (samples.Count > 7200 || samples.Peek()[0] <= row[0] - 7200) { Rolling = true; samples.Dequeue(); }
    }
    public byte[] Json() => JsonSerializer.SerializeToUtf8Bytes(new ReportEnvelope(2, ApplicationUpdates.Version, samples.ToArray(),
        events.Select(e => e.Row).ToArray()), RelayClient.Json);
    internal static (byte[] Body, string Type) Pack(byte[] json)
    {
        try
        {
            using var buffer = new MemoryStream();
            using (var z = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            using (var file = z.CreateEntry("flight.json", CompressionLevel.Fastest).Open()) file.Write(json);
            return (buffer.ToArray(), "application/zip");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        { return (json, "application/json"); }
    }
    public async Task SendAsync(Uri server, string? key, CancellationToken token)
    {
        if (string.IsNullOrEmpty(key) || !server.IsLoopback && (server.Scheme != "https" ||
            !server.Host.Equals("wingman.rogiermaas.nl", StringComparison.OrdinalIgnoreCase) || !server.IsDefaultPort))
            throw new InvalidOperationException("The connected relay does not accept diagnostics.");
        if (Count == 0) throw new InvalidOperationException("No diagnostic data available.");
        var payload = Pack(Json());
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        using var content = new ByteArrayContent(payload.Body);
        content.Headers.ContentType = new MediaTypeHeaderValue(payload.Type);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await client.PostAsync(new Uri(server, "/v1/diagnostics"), content, token);
        if (response.StatusCode != HttpStatusCode.Created) throw new IOException("Report not accepted (" + (int)response.StatusCode + ").");
        Clear();
    }
}
