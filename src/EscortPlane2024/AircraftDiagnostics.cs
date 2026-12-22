using System.Text.Json;

namespace EscortPlane2024;

// Report schema 2. Only numbers cross the diagnostic boundary. The source title,
// ATC fields, network ID and exception messages are never serialized here.
internal sealed partial class DevReport
{
    internal const double Missing = -99999;
    private const int MaxEventBytes = 10 * 1024 * 1024;
    private readonly Queue<(double[] Row, int Bytes)> events = new();
    private readonly Dictionary<int, (DateTimeOffset Time, double[] Data)> previous = new();
    private readonly Dictionary<int, (DateTimeOffset At, double Value, int Id)> commands = new();
    private int bytes, model, serial;
    private string? aircraft;
    private DateTimeOffset lastPanel;
    internal bool ReadOnly { get; set; }
    internal DiagnosticStream? Stream { get; set; }
    internal bool Rolling { get; private set; }
    internal int Events => events.Count;
    internal bool ProbeFenix => model is 4 or 5 or 9;
    // Independent of the control and guidance channels. Each position maps to
    // one bit in the numeric flight-context flags, in the order listed here.
    internal static readonly string[] BoeingTrace = [
        "AP_HEADING_SELECT_ACTIVE", "AP_HEADING_LOCK_ACTIVE", "XMLVAR_TRK_MODE_ACTIVE",
        "AP_LNAV_ARMED", "AP_VNAV_ARMED", "AP_FLCH_ACTIVE", "AP_VS_ACTIVE", "AP_ALT_HOLD_ACTIVE"
    ];
    private DateTimeOffset boeingAt;
    private int boeingBits, reportedBoeingBits;
    internal void ObserveBoeing(DateTimeOffset now, ReadOnlySpan<double> lamps)
    {
        boeingBits = 0;
        if (model is not (1 or 7) || lamps.Length != BoeingTrace.Length) return;
        int flags = 1 << 8; // A packet arrived. Zeros alone do not prove a mode is off.
        for (int i = 0; i < lamps.Length; i++)
        {
            if (lamps[i] is not (0 or 1)) return;
            if (lamps[i] == 1) flags |= 1 << (9 + i);
        }
        boeingBits = flags;
        boeingAt = now;
    }
    internal string AircraftName => model switch
    {
        1 => "Boeing 787-10",
        2 => "PMDG 737-800",
        3 => "PMDG 737 NG3",
        4 => "Fenix A321",
        5 => "Fenix Airbus",
        6 => "iniBuilds",
        7 => "Boeing 787",
        8 => "737 · awaiting identification",
        9 => "Airbus A321 · standard",
        _ => "Standard SimConnect"
    };
    internal bool FreshPanel(DateTimeOffset now) => lastPanel != default && now - lastPanel < TimeSpan.FromSeconds(3);
    private void ClearCockpit()
    {
        bytes = model = serial = 0; aircraft = null; lastPanel = default; Rolling = false;
        boeingBits = reportedBoeingBits = 0;
        nextMotion = default; lastLead = default; lastSource = default;
        Preparing = false; interruptions = FlightObservation.None;
        events.Clear(); previous.Clear(); commands.Clear();
    }
    internal void Identify(string title, bool pmdg, string? type = null)
    {
        var label = title.ToUpperInvariant();
        bool a321 = label.Contains("321") || label.Contains("A21N") || type?.ToUpperInvariant() is "A321" or "A21N";
        var code = AircraftControls.Identify(title, pmdg) switch
        {
            AircraftPanel.Pmdg737 => label.Contains("737-800") || label.Contains("738") || type == "B738" ? 2 : 3,
            AircraftPanel.Fenix => a321 ? 4 : 5,
            AircraftPanel.IniBuilds => 6,
            _ when label.Contains("787-10") || type == "B78X" => 1,
            _ when label.Contains("787") => 7,
            _ when label.Contains("737") => 8,
            _ when a321 => 9,
            _ => 0
        };
        if (aircraft == title && code == model) return;
        aircraft = title; model = code;
        boeingBits = reportedBoeingBits = 0;
        commands.Clear(); previous.Clear(); lastPanel = default;
    }
    private static double Clean(double value) => double.IsFinite(value) && Math.Abs(value) <= 1e10 ? Math.Round(value, 4) : Missing;
    private void Event(DateTimeOffset now, int kind, double[] data)
    {
        if (started == default) started = now;
        var elapsed = Math.Max(0, Math.Round((now - started).TotalMilliseconds));
        double[] row = [elapsed, model, kind, .. data.Select(Clean)];
        Stream?.Add(now, false, row);
        if (kind > 9) return; // Local snapshots retain the published schema 2 layout.
        // Bound both memory and the actual uncompressed upload. Keep the 1 Hz
        // flight series independent so a busy encoder cannot crowd it out.
        var length = JsonSerializer.SerializeToUtf8Bytes(row).Length + 1;
        events.Enqueue((row, length)); bytes += length;
        while (events.Count > 90000 || bytes > MaxEventBytes || events.Peek().Row[0] <= elapsed - 7200000)
        { Rolling = true; bytes -= events.Dequeue().Bytes; }
    }
    internal void Observe(DateTimeOffset now, int kind, double[] data)
    {
        if (kind == 3 || kind is 2 or 9 && data[3] is >= 100 and <= 60000 && (kind == 9 || data[0] == 1)
            || kind == 1 && model is not (2 or 3 or 4 or 5 or 6 or 8 or 9) && data[7] != 0) lastPanel = now;
        if (previous.TryGetValue(kind, out var old) && now - old.Time < TimeSpan.FromSeconds(5) &&
            data.AsSpan().SequenceEqual(old.Data)) return;
        previous[kind] = (now, (double[])data.Clone());
        Event(now, kind, data);
    }
    internal void ObserveMcp(PmdgState state)
    {
        if (state.McpIndicators.Length != 23) return;
        Observe(state.ReceivedAt, 3, [state.Speed,state.Heading,state.Altitude,state.VerticalSpeed,
            state.SpeedBlank?1:0,state.VsBlank?1:0,state.Model,state.PitchControl?1:0,state.RollControl?1:0,
            state.ThrottleControl?1:0,..state.McpIndicators]);
    }
    internal void Failure(DateTimeOffset now, uint code, bool output) => Event(now, 8, [code, output ? 1 : 0]);
    internal void Sent(DateTimeOffset now, string axis, double value, bool mach, bool failed = false)
    {
        int id = axis switch { "speed" => mach ? 2 : 1, "heading" => 3, "altitude" => 4, "vs" => 5, "ap" => 6, "at" => 7, "vertical" => 8, _ => 0 };
        if (id == 0) return;
        if (commands.Remove(id, out var prior)) Event(now, 7, [prior.Id, id, prior.Value, 4, Missing, (now - prior.At).TotalMilliseconds]);
        int seq = ++serial;
        Event(now, 7, [seq, id, value, failed ? 3 : 0, Missing, 0]);
        if (!failed) commands[id] = (now, value, seq);
    }
    internal void Feedback(DateTimeOffset now, AutopilotReadback? r)
    {
        if (r != null && now - r.ReceivedAt <= TimeSpan.FromSeconds(3))
            Observe(now, 6, [r.Ias,r.Mach,r.Heading,r.Altitude,r.Vs,r.MachMode?1:0,r.VsMode?1:0,r.Available?1:0,
                r.AtArmKnown?r.AtArmed?1:0:Missing,r.MasterEngaged?1:0,r.AltitudeHold?1:0]);
        if (commands.Count == 0) return;
        foreach (var (axis, request) in commands.ToArray())
        {
            double elapsed = (now - request.At).TotalMilliseconds;
            var fresh = r != null && r.Available && r.ReceivedAt > request.At && r.ReceivedAt <= now;
            double actual = !fresh ? Missing : axis switch
            {
                1 when !r!.MachMode => r.Ias,
                2 when r!.MachMode => r.Mach,
                3 => r!.Heading,
                4 => r!.Altitude,
                5 => r!.Vs,
                6 => r!.MasterEngaged ? 1 : 0,
                7 when r!.AtArmKnown => r.AtArmed ? 1 : 0,
                8 => r!.VsMode ? 1 : 0,
                _ => Missing
            };
            var error = actual - request.Value;
            bool matched = actual != Missing && Math.Abs(axis == 3 ? FormationGeometry.Angle(error) : error) <=
                (axis == 2 ? .004 : axis is 4 or 5 ? 1 : .25) && elapsed <= 5000;
            if (!matched && elapsed < 5000) continue;
            Event(now, 7, [request.Id, axis, request.Value, matched ? 1 : 2, actual, elapsed]);
            commands.Remove(axis);
        }
    }
}
