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
            state = new(code is {Length:4} && code.All(char.IsAsciiLetterOrDigit) ? code : "",0);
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

    private async Task Monitor(CancellationToken token)
    {
        var buffer = new byte[2*1024*1024];
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var ws=new ClientWebSocket();
                ws.Options.Proxy=null;
                ws.Options.KeepAliveInterval=TimeSpan.FromSeconds(5);
                ws.Options.KeepAliveTimeout=TimeSpan.FromSeconds(5);
                await ws.ConnectAsync(new Uri("ws://127.0.0.1:8744/"),token);
                await ws.SendAsync("""{"type":"subscribe","channels":["state"]}"""u8.ToArray(),WebSocketMessageType.Text,true,token);
                while (!token.IsCancellationRequested)
                {
                    int length=0;
                    ValueWebSocketReceiveResult result;
                    do
                    {
                        if (length==buffer.Length) throw new InvalidDataException();
                        result=await ws.ReceiveAsync(buffer.AsMemory(length),token);
                        if (result.MessageType!=WebSocketMessageType.Text) throw new InvalidDataException();
                        length+=result.Count;
                    } while (!result.EndOfMessage);
                    using var doc=JsonDocument.Parse(buffer.AsMemory(0,length));
                    latest=Parse(doc.RootElement,latest);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or InvalidOperationException or
                InvalidDataException or OperationCanceledException or JsonException or KeyNotFoundException) { }
            finally { latest=new("",0); }
            try { await Task.Delay(TimeSpan.FromSeconds(15),token); }
            catch(OperationCanceledException) { break; }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        _ = worker.ContinueWith(_=>stop.Dispose(),TaskScheduler.Default);
    }
}
