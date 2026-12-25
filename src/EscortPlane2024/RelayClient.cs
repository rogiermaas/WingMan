using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace EscortPlane2024;

internal sealed record RelayOptions(string Server = "https://wingman.rogiermaas.nl/", string Room = "", string Name = "", string Id = "", string Token = "",
    bool Share = true, bool Reconnect = false, string Lead = "", bool AutomaticUpdates = true);
internal sealed record RelayMember(string Id, string Name, bool Share, string Lead, bool Online, string? PilotId = null,
    bool GroundSync = false, string? ClientVersion = null, bool GroundDeltas = false)
{
    internal string? OlderVersion(Version current)
    {
        if (!Online || ClientVersion is not {Length: >=5 and <=23} s ||
            !Version.TryParse(s,out var v) || v.Build<0 || v.ToString()!=s) return null;
        // A missing fourth component denotes zero on the relay as well.
        return (v.Major,v.Minor,v.Build,Math.Max(0,v.Revision)).CompareTo(
            (current.Major,current.Minor,current.Build,Math.Max(0,current.Revision)))<0 ? s : null;
    }
}
internal sealed record RelayTelemetry(long Sequence, long SampleTimeMs, double SampleAgeMs, double Latitude, double Longitude,
    double AltitudeFeet, double GroundSpeedKnots, double GroundTrackDegrees, double HeadingDegrees, double VerticalSpeedFpm,
    string Model, bool Paused, bool OnGround, double SimRate,
    string AircraftType = "", string AircraftModel = "", string Registration = "", string Livery = "")
{
    public double? AboveGroundFeet { get; init; }
    public double? ThrottlePercent { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Exterior {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int LightPanel {get;init;}
    public bool Valid => Sequence > 0 && SampleTimeMs > 0 && new[] { SampleAgeMs, Latitude, Longitude, AltitudeFeet,
        GroundSpeedKnots, GroundTrackDegrees, HeadingDegrees, VerticalSpeedFpm, SimRate }.All(double.IsFinite)
        && (AboveGroundFeet == null || double.IsFinite(AboveGroundFeet.Value) && AboveGroundFeet is >= -1000 and <= 100000)
        && (ThrottlePercent == null || ThrottlePercent is >= 0 and <= 100)
        && SampleAgeMs is >= 0 and <= 2000 && Math.Abs(Latitude) <= 90 && Math.Abs(Longitude) <= 180
        && AltitudeFeet is >= -2000 and <= 100000 && GroundSpeedKnots is >= 0 and <= 1500
        && GroundTrackDegrees is >= 0 and < 360 && HeadingDegrees is >= 0 and < 360
        && Math.Abs(VerticalSpeedFpm) <= 20000 && new[] { Model, AircraftType, AircraftModel, Registration, Livery }.All(s => s != null && Encoding.UTF8.GetByteCount(s) <= 160) && SimRate is > 0 and <= 128;
}
internal sealed class RelayClient : IDisposable
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private CancellationTokenSource? lifetime;
    private Task? runner;
    private volatile bool shareOnJoin;
    public void ShareOnReconnect(bool value) => shareOnJoin=value;
    private volatile Channel<byte[]>? outgoing;
    internal readonly LivePriority Priority = new();
    private long fastPingUntil;
    internal void MonitorUpload() => Interlocked.Exchange(ref fastPingUntil, Environment.TickCount64 + 2000);
    internal bool Backlogged => incoming.Count > 8 || (outgoing?.Reader.Count ?? 0) > 2;
    private bool compact;
    private RelayTelemetry? identity;
    private long nextIdentity;
    private readonly ConcurrentQueue<(string Json, DateTimeOffset At)> incoming = new();
    public string Status { get; private set; } = "Offline";
    public bool Running => lifetime != null;
    public bool Connected { get; private set; }
    public string Room { get; private set; } = "";
    public double ServerOffsetMs { get; private set; }
    public double RoundTripMs { get; private set; }
    public bool ClockReady { get; private set; }
    private double bestRtt = double.PositiveInfinity;
    private DateTimeOffset clockSample;
    public static Uri ServerUri(string text)
    {
        if (!Uri.TryCreate(text.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri)
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback))
            throw new ArgumentException("Enter an HTTPS server address, such as https://wingman.rogiermaas.nl (HTTP is allowed only on localhost).");
        return uri;
    }
    public void Start(RelayOptions options, bool create)
    {
        if (Running) throw new InvalidOperationException("Disconnect before changing server or pilot.");
        var server = ServerUri(options.Server);
        lifetime = new(); var token = lifetime.Token; Room = options.Room; shareOnJoin=options.Share;
        runner = RunAsync(server, options, create, token);
    }
    private async Task RunAsync(Uri server, RelayOptions options, bool create, CancellationToken token)
    {
        int failures=0;
        while (!token.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
            var channel = Channel.CreateBounded<byte[]>(64);
            long joinedAt=0;
            string reason="transport";
            try
            {
                Status = "Going online...";
                var uri = new UriBuilder(new Uri(server, "v1/session")) { Scheme = server.Scheme == "https" ? "wss" : "ws" };
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                { timeout.CancelAfter(TimeSpan.FromSeconds(8)); await ws.ConnectAsync(uri.Uri, timeout.Token).ConfigureAwait(false); }
                await Send(ws, new
                {
                    type = "join",
                    protocol = 1,
                    clientVersion = ApplicationUpdates.Version,
                    groundSync = true,
                    groundDeltas = true,
                    create,
                    publicRoom = !create && Room == "PUBLIC",
                    room = Room,
                    id = options.Id,
                    token = options.Token,
                    name = options.Name,
                    share = shareOnJoin,
                    echo = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                }, token).ConfigureAwait(false);
                var write = Task.Run(async () =>
                {
                    try
                    {
                        await foreach (var json in channel.Reader.ReadAllAsync(connection.Token))
                            await ws.SendAsync(json, WebSocketMessageType.Text, true, connection.Token);
                    }
                    finally { connection.Cancel(); }
                }, connection.Token);
                long lastPong=Environment.TickCount64;
                var heartbeat = Task.Run(async () =>
                {
                    while (!connection.IsCancellationRequested)
                    {
                        // Other pilots may still be sending while our upstream is broken.
                        if (Environment.TickCount64-Interlocked.Read(ref lastPong)>10000)
                        { connection.Cancel(); break; }
                        await channel.Writer.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new { type = "ping", echo = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, Json), connection.Token);
                        await Task.Delay(Environment.TickCount64 < Interlocked.Read(ref fastPingUntil) ? 350 : 1000, connection.Token);
                    }
                }, connection.Token);
                try
                {
                    var buffer = new byte[65536];
                    int clockErrors=0;
                    long lastClockError=0;
                    while (!token.IsCancellationRequested)
                    {
                        int length = 0; WebSocketReceiveResult frame;
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(connection.Token); timeout.CancelAfter(12000);
                        do
                        {
                            if (length == buffer.Length) throw new InvalidDataException("Relay message too large");
                            frame = await ws.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), timeout.Token);
                            if (frame.MessageType == WebSocketMessageType.Close) throw new IOException(frame.CloseStatusDescription ?? "Relay closed the connection");
                            if (frame.MessageType != WebSocketMessageType.Text) throw new InvalidDataException("Expected relay JSON");
                            length += frame.Count;
                        } while (!frame.EndOfMessage);
                        var json = Encoding.UTF8.GetString(buffer, 0, length);
                        using var parsed = JsonDocument.Parse(json);
                        string? type=parsed.RootElement.GetProperty("type").GetString();
                        if (type=="welcome")
                        {
                            Room = parsed.RootElement.GetProperty("room").GetString()!;
                            create=false; joinedAt=Environment.TickCount64; outgoing=channel;
                        }
                        if (type=="pong") Interlocked.Exchange(ref lastPong,Environment.TickCount64);
                        if (type=="error" && parsed.RootElement.GetProperty("message").GetString()=="Telemetry expired or clock changed; reconnect")
                        {
                            if (Environment.TickCount64-lastClockError>3000) clockErrors=0;
                            lastClockError=Environment.TickCount64;
                            if (++clockErrors>=3) { reason="clock"; throw new IOException("Relay clock changed"); }
                        }
                        if (type=="ground" && incoming.Count>=64) continue;
                        if (incoming.Count >= 256) { reason="backlog"; throw new IOException("Relay receiver fell behind; reconnecting"); }
                        incoming.Enqueue((json, DateTimeOffset.UtcNow));
                    }
                }
                finally
                {
                    connection.Cancel(); channel.Writer.TryComplete();
                    try { await Task.WhenAll(write, heartbeat).ConfigureAwait(false); } catch (Exception) { }
                }
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
            { Status = token.IsCancellationRequested ? "Disconnected" : "Connection lost: " + ex.Message; }
            finally
            {
                connection.Cancel(); outgoing = null;
                incoming.Enqueue((JsonSerializer.Serialize(new {type="disconnected",reason}), DateTimeOffset.UtcNow));
            }
            if (token.IsCancellationRequested) break;
            if (joinedAt!=0 && Environment.TickCount64-joinedAt>=10000) failures=0;
            int delay=Math.Min(15000,500<<Math.Min(failures++,5)) + Random.Shared.Next(250);
            try { await Task.Delay(delay,token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
    }
    private static Task Send(ClientWebSocket ws, object data, CancellationToken token) => ws.SendAsync(
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, Json)), WebSocketMessageType.Text, true, token);
    public bool Send(object data) => outgoing?.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(data, Json)) == true;
    // Stand data is disposable. Oversize or congested traffic must never close
    // the shared socket or queue ahead of fresh pilot positions.
    internal bool SendGround(GroundFrame frame,out bool included)
    {
        included=true;
        if (outgoing is not {} channel || Backlogged) return false;
        var payload=JsonSerializer.SerializeToUtf8Bytes(new { type="ground",ground=frame },Json);
        // Preserve the complete vehicle baseline even in a dense boarding queue.
        if (payload.Length>8192 && frame.Actors!=null)
        {
            included=false;
            payload=JsonSerializer.SerializeToUtf8Bytes(new {type="ground",ground=frame with {Actors=null}},Json);
        }
        return payload.Length<=8192 && channel.Writer.TryWrite(payload);
    }
    internal static bool SameAircraft(RelayTelemetry a, RelayTelemetry b) =>
        a.Model == b.Model && a.AircraftType == b.AircraftType && a.AircraftModel == b.AircraftModel &&
        a.Registration == b.Registration && a.Livery == b.Livery;
    internal static object Motion(RelayTelemetry t) => new
    {
        t.Sequence,
        t.SampleTimeMs,
        t.SampleAgeMs,
        t.Latitude,
        t.Longitude,
        t.AltitudeFeet,
        t.GroundSpeedKnots,
        t.GroundTrackDegrees,
        t.HeadingDegrees,
        t.VerticalSpeedFpm,
        t.Paused,
        t.OnGround,
        t.SimRate,
        t.AboveGroundFeet,
        t.ThrottlePercent,
        t.Exterior, t.LightPanel
    };
    internal bool Publish(RelayTelemetry t, bool share)
    {
        // Never put stale position frames ahead of current controls or pings.
        if (outgoing is not {} channel || channel.Reader.Count > 2) return false;
        if (!share) return Send(new { type = "observer", telemetry = Motion(t with {Exterior=null,LightPanel=0}) });
        if (compact && identity != null && t.SampleTimeMs < nextIdentity && SameAircraft(t, identity))
            return Send(new { type = "telemetry", sameAircraft = true, telemetry = Motion(t) });
        if (!Send(new { type = "telemetry", telemetry = t })) return false;
        identity = t; nextIdentity = t.SampleTimeMs + 5000;
        return true;
    }
    public void Drain(Action<JsonElement, DateTimeOffset> accept)
    {
        while (incoming.TryDequeue(out var item))
        {
            using var doc = JsonDocument.Parse(item.Json); var root = doc.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "welcome":
                    Priority.Reset(); identity = null;
                    compact = root.TryGetProperty("repeatAircraft", out var flag) && flag.ValueKind == JsonValueKind.True;
                    Connected = true; ClockReady = false; bestRtt = double.PositiveInfinity; Status = "Connected"; break;
                case "disconnected": Connected = false; ClockReady = false; Priority.Reset(); identity = null; compact = false; break;
                case "pong":
                    Pong(item.At,root.GetProperty("echo").GetInt64(),root.GetProperty("serverTimeMs").GetInt64());
                    break;
            }
            accept(root, item.At);
        }
    }
    internal void Pong(DateTimeOffset at,long echo,long serverTime)
    {
        var rtt=at.ToUnixTimeMilliseconds()-echo;
        Priority.Pong(at,rtt);
        if (rtt is <0 or >=2000) { ClockReady=false; bestRtt=double.PositiveInfinity; return; }
        RoundTripMs=rtt;
        // A single bad ping must not leave the clock waiting for an all-time record.
        if (!ClockReady || rtt<=bestRtt || at-clockSample>=TimeSpan.FromSeconds(30))
        {
            bestRtt=rtt; clockSample=at;
            ServerOffsetMs=serverTime+rtt/2.0-at.ToUnixTimeMilliseconds();
            ClockReady=true;
        }
    }
    public void Stop()
    {
        lifetime?.Cancel(); lifetime?.Dispose(); lifetime = null; Connected = false; ClockReady = false; Status = "Disconnected";
    }
    public async Task StopAsync() { Stop(); if (runner != null) await runner; while (incoming.TryDequeue(out _)) { } }
    public void Dispose() => Stop();
}

internal sealed class RelayTracks
{
    internal sealed record Track(string Id, string Name, RelayTelemetry Telemetry, DateTimeOffset At);
    private readonly Dictionary<string, Track> tracks = [];
    public IEnumerable<Track> All => tracks.Values;
    public void Clear() => tracks.Clear();
    public void Remove(string id) => tracks.Remove(id);
    public Track? Get(string id) => tracks.GetValueOrDefault(id);
    public static ContactId Contact(string id)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(id));
        return new(false, BitConverter.ToUInt64(bytes) & 0x3fffffffffffffffUL, true);
    }
    public bool Accept(string id, string name, RelayTelemetry t, DateTimeOffset at, DateTimeOffset now)
    {
        if (!Guid.TryParseExact(id, "N", out _) || !t.Valid || t.Paused || t.SimRate != 1 || (now - at).TotalSeconds is < -0.25 or > 2) return false;
        if (tracks.TryGetValue(id, out var old) && (t.Sequence <= old.Telemetry.Sequence || t.SampleTimeMs <= old.Telemetry.SampleTimeMs || at <= old.At)) return false;
        tracks[id] = new(id, name, t, at); return true;
    }
    public IReadOnlyList<TrafficContact> Contacts(DateTimeOffset now) => tracks.Values.Where(t => now - t.At < TimeSpan.FromSeconds(20)).Select(t =>
        new TrafficContact(Contact(t.Id), t.Name, t.Telemetry.Model, new Position(t.Telemetry.Latitude, t.Telemetry.Longitude, t.Telemetry.AltitudeFeet), t.At, "Shared by pilot through formation relay")).ToArray();
}
