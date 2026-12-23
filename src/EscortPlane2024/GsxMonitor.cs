using System.Net.WebSockets;
using System.Text.Json;

namespace EscortPlane2024;

// Local, read-only Couatl API v2. Never forward menus, names, icons, settings,
// flight plans or the raw state. A missing GSX installation is normal.
internal sealed class GsxMonitor : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    internal sealed record Status(string Airport, GroundFlags Services, string Stand="", Position? Spot=null);
    private volatile Status latest = new("",0);
    internal Status Current => latest;
    internal GsxMonitor() => worker = Task.Run(() => Monitor(stop.Token));

    internal static Status Parse(JsonElement message, Status previous)
    {
        string? kind = message.GetProperty("type").GetString();
        if (kind=="event" && message.TryGetProperty("gsxRunning",out var up) && up.ValueKind==JsonValueKind.False)
            return new("",0);
        bool full = kind=="snapshot";
        if (!full && kind!="patch") return previous;
        string? path = full ? null : message.GetProperty("path").GetString();
        JsonElement Get(string key) => full ? message.TryGetProperty(key, out var item) ? item : default :
            path=="/"+key ? message.GetProperty("value") : default;
        var state=full ? new Status("",0) : previous;
        if (full || path=="/airport")
        {
            var a=Get("airport");
            string? code=a.ValueKind==JsonValueKind.Object && a.TryGetProperty("icao",out var icao) ? icao.GetString() : null;
            string airport=code is {Length:4} && code.All(char.IsAsciiLetterOrDigit) ? code : "";
            // A refresh of airport metadata does not cancel the current services.
            if (full || airport.Length==0 || airport!=previous.Airport) state=new(airport,0);
        }
        if (full || path=="/parking")
        {
            var parking=Get("parking");
            string label=parking.ValueKind==JsonValueKind.String ? parking.GetString()!.Trim() : "";
            state=state with {Stand=GroundServices.SafeStand(label) && label.Any(char.IsAsciiDigit) ? label : ""};
        }
        if (full || path=="/handlerData")
        {
            Position? spot=null;
            var data=Get("handlerData");
            if (data.ValueKind==JsonValueKind.Object && data.TryGetProperty("gate",out var g) &&
                g.ValueKind==JsonValueKind.Object && g.TryGetProperty("lat",out var lat) &&
                g.TryGetProperty("lon",out var lon) && lat.ValueKind==JsonValueKind.Number &&
                lon.ValueKind==JsonValueKind.Number)
                spot=new(lat.GetDouble(),lon.GetDouble(),0);
            state=state with {Spot=spot is {IsValid:true} ? spot : null};
        }
        if (!full && path!="/services") return state;
        var services=Get("services");
        GroundFlags flags=0;
        if (services.ValueKind==JsonValueKind.Array)
            foreach (var s in services.EnumerateArray())
            {
                if (!s.TryGetProperty("state",out var value) || value.GetString()!="performing" ||
                    s.TryGetProperty("waiting",out var waiting) && waiting.ValueKind==JsonValueKind.True) continue;
                string? id=s.GetProperty("id").GetString();
                if (id is "Boarding" or "Deboarding" && s.TryGetProperty("progress",out var progress) &&
                    progress.ValueKind==JsonValueKind.Object && progress.TryGetProperty("unit",out var unit) &&
                    unit.GetString() is "bags" or "ULDs")
                {
                    if (progress.TryGetProperty("current",out var current) && progress.TryGetProperty("total",out var total)
                        && current.TryGetInt32(out int done) && total.TryGetInt32(out int count) && done<count)
                        flags|=id=="Boarding" ? GroundFlags.Loading : GroundFlags.Unloading;
                    continue;
                }
                flags |= id switch
                {
                    "Boarding"=>GroundFlags.Boarding, "Deboarding"=>GroundFlags.Deboarding,
                    "Refueling"=>GroundFlags.Fuel, "Departure"=>GroundFlags.Pushback,
                    "OperateStairs"=>GroundFlags.Stairs, "OperateJetways"=>GroundFlags.JetwayMoving,
                    "GPU"=>GroundFlags.GpuService, "Catering"=>GroundFlags.Catering, "DeIce"=>GroundFlags.DeIce,
                    "Lavatory"=>GroundFlags.Lavatory, "Water"=>GroundFlags.Water, "Cleaning"=>GroundFlags.Cleaning, _=>0
                };
            }
        return state with {Services=flags};
    }

    internal sealed record Reading(string State, int? Milliseconds = null);
    private volatile Reading last = new("checking");
    internal Reading Last => last;

    internal static int Port(IEnumerable<string> lines)
    {
        bool gsx=false;
        foreach (var raw in lines)
        {
            string line=raw.Split(';','#')[0].Trim();
            if (line.StartsWith('[')) { gsx=line.Equals("[gsx]",StringComparison.OrdinalIgnoreCase); continue; }
            int i=line.IndexOf('=');
            if (gsx && i>0 &&
                line[..i].Trim().Equals("remote_server_port", StringComparison.OrdinalIgnoreCase) &&
                ushort.TryParse(line[(i+1)..].Trim(),out ushort port) && port!=0) return port;
        }
        return 8744;
    }

    private static int DiscoverPort()
    {
        try
        {
            var file=new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Virtuali","CouatlAddons.ini"));
            if (file.Exists && file.Length<=1024*1024) return Port(File.ReadLines(file.FullName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return 8744;
    }

    internal static bool Compatible(JsonElement root) =>
        root.ValueKind==JsonValueKind.Object &&
        root.TryGetProperty("type",out var type) && type.GetString()=="hello" &&
        root.TryGetProperty("engine",out var engine) && engine.GetString()=="couatl" &&
        root.TryGetProperty("sim",out var sim) && sim.GetString()=="MSFS" &&
        root.TryGetProperty("protocol",out var protocol) && protocol.TryGetInt32(out int version) && version==1 &&
        root.TryGetProperty("gsxRunning",out var running) && running.ValueKind is JsonValueKind.True or JsonValueKind.False &&
        root.TryGetProperty("capabilities",out var caps) && caps.ValueKind==JsonValueKind.Array &&
        caps.EnumerateArray().Any(k=>k.GetString()=="state");

    private static async Task<JsonDocument> Receive(ClientWebSocket ws, byte[] buffer, CancellationToken token)
    {
        int length=0;
        ValueWebSocketReceiveResult result;
        do
        {
            if (length==buffer.Length) throw new InvalidDataException();
            result=await ws.ReceiveAsync(buffer.AsMemory(length),token);
            if (result.MessageType!=WebSocketMessageType.Text) throw new IOException();
            length+=result.Count;
        } while (!result.EndOfMessage);
        return JsonDocument.Parse(buffer.AsMemory(0,length));
    }

    // One short local check after startup. On the apron reuse the same protocol
    // and stay subscribed. Never forward a diagnostic, a port or the raw snapshot.
    internal static async Task<Reading> Read(CancellationToken token, GsxMonitor? monitor=null, int? testPort=null)
    {
        bool connected=false;
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var ws=new ClientWebSocket();
            ws.Options.Proxy=null;
            ws.Options.KeepAliveInterval=TimeSpan.FromSeconds(5);
            ws.Options.KeepAliveTimeout=TimeSpan.FromSeconds(5);
            int port=testPort??DiscoverPort();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"),timeout.Token);
            connected=true;
            var buffer=new byte[2*1024*1024];
            using (var hello=await Receive(ws,buffer,timeout.Token))
            {
                if (!Compatible(hello.RootElement)) return new("incompatible");
                if (!hello.RootElement.GetProperty("gsxRunning").GetBoolean()) return new("idle");
            }
            await ws.SendAsync("""{"type":"subscribe","channels":["state"]}"""u8.ToArray(),WebSocketMessageType.Text,true,timeout.Token);
            bool ready=false;
            while (true)
            {
                using var doc=await Receive(ws,buffer,ready ? token : timeout.Token);
                var root=doc.RootElement;
                var kind=root.GetProperty("type").GetString();
                if (kind=="event" && root.TryGetProperty("gsxRunning",out var up) && up.ValueKind==JsonValueKind.False)
                    return new("idle");
                if (kind=="result" && root.TryGetProperty("ok",out var ok) && ok.ValueKind==JsonValueKind.False)
                    return new("incompatible");
                if (!ready && kind!="snapshot") continue;
                if (kind=="snapshot" && (!root.TryGetProperty("services",out var services) ||
                    services.ValueKind!=JsonValueKind.Array)) return new("incompatible");
                var status=Parse(root,monitor?.latest??new("",0));
                if (!ready)
                {
                    var reading=new Reading("ready",(int)timer.ElapsedMilliseconds);
                    if (monitor==null) return reading;
                    monitor.last=reading;
                    ready=true;
                    timeout.CancelAfter(Timeout.Infinite);
                }
                monitor!.latest=status;
            }
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or InvalidOperationException or
            InvalidDataException or OperationCanceledException or JsonException or KeyNotFoundException or FormatException)
        { return new(connected ? "incomplete" : "unreachable"); }
    }

    private async Task Monitor(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            last=await Read(token,this);
            latest=new("",0);
            try { await Task.Delay(TimeSpan.FromSeconds(last.State=="idle" ? 3 : 15),token); }
            catch(OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        _ = worker.ContinueWith(_=>stop.Dispose(),TaskScheduler.Default);
    }
}
