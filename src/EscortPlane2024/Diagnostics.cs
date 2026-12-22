using System.Text.Json;

namespace EscortPlane2024;

internal sealed class Diagnostics : IDisposable
{
    private readonly StreamWriter writer;
    internal bool Compact {get;set;}
    public string FilePath { get; }
    public Diagnostics()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "logs");
        try { Directory.CreateDirectory(folder); }
        catch (UnauthorizedAccessException)
        {
            folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WingMan", "logs");
            Directory.CreateDirectory(folder);
        }
        FilePath = Path.Combine(folder, $"WingMan-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Environment.ProcessId}.jsonl");
        writer = new StreamWriter(FilePath, false) { AutoFlush = true };
    }
    private static readonly JsonSerializerOptions Options = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
    public void Write(string kind, object? data = null)
    {
        if(Compact && kind is "own_telemetry" or "flight_telemetry" or "standard_ap_telemetry" or "pmdg_telemetry"
            or "coherent_traffic" or "focus_motion" or "focus_native_motion" or "coherent_bridge_message"
            or "nameplate_snapshot" or "direct_position_requested" or "direct_position_result"
            or "scan_requested" or "traffic_discovered" or "traffic_identity" or "object_added" or "object_removed"
            or "autopilot_command" or "guidance_output" or "smart_camera_count" or "smart_camera_target") return;
        lock(writer)writer.WriteLine(JsonSerializer.Serialize(new { timestamp = DateTimeOffset.UtcNow, kind, data }, Options));
    }
    public void Dispose() => writer.Dispose();
}
