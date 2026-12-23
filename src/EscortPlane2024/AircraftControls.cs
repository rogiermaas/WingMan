using static EscortPlane2024.NativeSimConnect;
namespace EscortPlane2024;

internal enum AircraftPanel { Standard, Pmdg737, Fenix, IniBuilds, UnsupportedPmdg }
internal static class AircraftControls
{
    internal static AircraftPanel Identify(string title, bool pmdg737)
    {
        if (pmdg737) return AircraftPanel.Pmdg737;
        var name = title.ToUpperInvariant();
        if (name.Contains("PMDG")) return AircraftPanel.UnsupportedPmdg;
        if (name.Contains("FENIX") || name.StartsWith("FNX") || name.Contains(" FNX_")) return AircraftPanel.Fenix;
        if (name.Contains("INIBUILDS") || name.StartsWith("INI ") || name.StartsWith("INI_") || name.StartsWith("INIA")) return AircraftPanel.IniBuilds;
        return AircraftPanel.Standard;
    }
    public static int Ceiling(string title, bool pmdg, int configured)
    {
        var family = Identify(title, pmdg);
        return Math.Min(configured, family switch
        {
            AircraftPanel.Pmdg737 => 41000,
            AircraftPanel.Fenix => 39000,
            AircraftPanel.IniBuilds when title.Contains("350") => 43000,
            AircraftPanel.IniBuilds => 39000,
            _ => 45000
        });
    }
}

// Read the installed FCU before enabling a custom command path. No vendor
// variables participate in the standard SimConnect or NG3 definitions.
internal sealed class AirbusPanel
{
    private static readonly string[] Fenix = ["B_FCU_POWER","N_FCU_SPEED","N_FCU_HEADING","N_FCU_ALTITUDE","B_FCU_SPEED_MACH",
        "I_FCU_AP1","I_FCU_AP2","I_FCU_ATHR","B_FCU_SPEED_DASHED","B_FCU_HEADING_DASHED","N_FCU_VS","B_FCU_VERTICALSPEED_DASHED",
        "E_FCU_SPEED","E_FCU_HEADING","E_FCU_ALTITUDE","E_FCU_VS","S_FCU_AP1","S_FCU_ATHR","S_FCU_VERTICAL_SPEED","S_FCU_ALTITUDE_SCALE",
        "B_FCU_TRACK_FPA_MODE","I_FCU_SPEED_MANAGED","I_FCU_HEADING_MANAGED"];
    internal static readonly string[] FenixTrace = [..Fenix, "S_FCU_SPEED","S_FCU_HEADING","S_FCU_ALTITUDE",
        "I_FCU_ALTITUDE_MANAGED","S_FCU_SPD_MACH","S_FCU_HDGVS_TRKFPA","S_FCU_AP2"];
    private static readonly string[] Ini = ["INI_ANNLT_SWITCH","INI_AIRSPEED_DIAL","INI_HEADING_DIAL","INI_ALTITUDE_DIAL","INI_AIRSPEED_IS_MACH",
        "INI_AP1_ON","INI_AP2_ON","INI_ATHR_LIGHT","INI_FCU_SPD_DASHED","INI_FCU_HDG_DOT","INI_VVI_DIAL","INI_FCU_VS_DASHED",
        "INI_AP1_BUTTON","AP8_BUTTON","AP9_BUTTON","INI_TRACK_FPA_STATE","INI_FCU_SPD_DOT","INI_FCU_HDG_DASHED"];
    internal AircraftPanel Kind { get; private set; }
    private double[] values = [];
    private DateTimeOffset received;
    private bool ini350;
    private readonly HashSet<AircraftPanel> defined = [];
    internal uint Definition => Kind == AircraftPanel.Fenix ? 3100u : 3200u;
    private string[] Fields => Kind == AircraftPanel.Fenix ? Fenix : Ini;
    public void Reset() { defined.Clear(); Kind = AircraftPanel.Standard; values = []; received = default; release = null; }
    public void Select(string title, nint handle, Action<int, string> check)
        => Select(title, (id, name) => check(SimConnect_AddToDataDefinition(handle, id, "L:" + name, "number", 4, 0, uint.MaxValue), "FCU definition"));
    internal void Select(string title, Action<uint, string> define)
    {
        Kind = AircraftControls.Identify(title, false); values = []; received = default; release = null;
        ini350 = Kind == AircraftPanel.IniBuilds && title.Contains("350");
        if (Kind is not (AircraftPanel.Fenix or AircraftPanel.IniBuilds) || !defined.Add(Kind)) return;
        for (var i = 0; i < Fields.Length; i++)
        {
            define(Definition, Fields[i]);
            if (i >= 12 && i <= (Kind == AircraftPanel.Fenix ? 18 : 14)) define(Definition + (uint)i, Fields[i]);
        }
    }
    public void Request(nint handle, Action<int, string> check)
    {
        if (Kind is AircraftPanel.Fenix or AircraftPanel.IniBuilds)
            check(SimConnect_RequestDataOnSimObject(handle, Definition, Definition, 0, 1, 0, 0, 0, 0), "FCU readback");
    }
    public void Receive(uint id, uint size, Func<int, double> field, DateTimeOffset now, DevReport? recording = null)
    {
        if (Kind is not (AircraftPanel.Fenix or AircraftPanel.IniBuilds) || id != Definition || size < 40 + 8 * Fields.Length) return;
        values = Enumerable.Range(0, Fields.Length).Select(i => field(40 + 8 * i)).ToArray();
        received = now;
        // Keep the raw values even when FCU power or a dashed selector blocks guidance.
        if (Kind == AircraftPanel.IniBuilds) recording?.Observe(now, 9, values);
    }
    // Independent read-only channel. Also useful for A321 liveries without a
    // vendor in TITLE. Detection here never changes the active control adapter.
    internal static void RecordFenix(uint size, Func<int, double> field, DateTimeOffset now, DevReport? recording)
    {
        if (recording?.ProbeFenix != true || size < 40 + 8 * FenixTrace.Length) return;
        recording.Observe(now, 2, Enumerable.Range(0, FenixTrace.Length).Select(i => field(40 + 8 * i)).ToArray());
    }
    public AutopilotReadback? Resolve(AutopilotReadback? standard)
    {
        if (Kind is not (AircraftPanel.Fenix or AircraftPanel.IniBuilds)) return standard;
        if (standard == null || values.Length != Fields.Length || !values.All(double.IsFinite)
            || values[3] is < 100 or > 60000 || values[2] is < 0 or > 360
            || Kind == AircraftPanel.Fenix && values[0] != 1) return null;
        bool mach = values[4] == 1;
        double target = values[1]; if (mach && target >= 10) target /= 100;
        return standard with
        {
            Ias = mach ? 0 : target,
            Mach = mach ? target : 0,
            MachMode = mach,
            Heading = values[2],
            Altitude = values[3],
            MasterEngaged = values[5] == 1 || values[6] == 1 || standard.MasterEngaged,
            AtArmed = values[7] == 1,
            AtArmKnown = values[7] is 0 or 1,
            AtArmSource = Kind + " FCU",
            Available = true,
            Vs = values[10],
            VsMode = values[11] == 0 && standard.VsMode,
            MasterKnown = values[5] == 1 || values[6] == 1 ||
                (standard.MasterKnown && values[5] == 0 && values[6] == 0),
            VsModeKnown = standard.VsModeKnown && values[11] is 0 or 1 &&
                values[Kind == AircraftPanel.Fenix ? 20 : 15] == 0,
            ReceivedAt = received < standard.ReceivedAt ? received : standard.ReceivedAt
        };
    }
    public string? Block(FormationSettings s)
    {
        if (Kind is not (AircraftPanel.Fenix or AircraftPanel.IniBuilds)) return null;
        if (values.Length != Fields.Length) return "FCU data unavailable";
        bool fenix = Kind == AircraftPanel.Fenix;
        if ((s.Heading || s.VerticalSpeed && s.Altitude) && values[fenix ? 20 : 15] != 0) return "Select HDG / V/S instead of TRK / FPA";
        if (s.Speed && (values[8] != 0 || values[fenix ? 21 : 16] != 0)) return "Select speed on the FCU";
        if (s.Heading && (values[9] != 0 || values[fenix ? 22 : 17] != 0)) return "Select heading on the FCU";
        if (s.Altitude && Kind == AircraftPanel.Fenix && values[19] != 0) return "Choose 100 ft increments on the FCU";
        return null;
    }
    public bool TryWrite(nint handle, string axis, double value, AutopilotReadback? read, Action<int, string> check)
    {
        if (Kind is not (AircraftPanel.Fenix or AircraftPanel.IniBuilds)) return false;
        if (read == null || DateTimeOffset.UtcNow - received > TimeSpan.FromSeconds(2)) throw new InvalidOperationException("FCU readback expired");
        int field;
        double command;
        if (Kind == AircraftPanel.IniBuilds)
        {
            // Use the documented A350 button mapping only. Dial events require FCU confirmation.
            if (!ini350) return false;
            field = axis switch { "ap" => 12, "at" => 13, "vertical" => 14, _ => -1 };
            if (field < 0) return false;
            command = 1;
        }
        else
        {
            (field, double delta) = axis switch
            {
                "speed" => (12, read.MachMode ? (value - read.Mach) * 100 : value - read.Ias),
                "heading" => (13, FormationGeometry.Angle(value - read.Heading)),
                "altitude" => (14, (value - read.Altitude) / 100),
                "vs" => (15, (value - read.Vs) / 100),
                "ap" => (16, 1d),
                "at" => (17, 1d),
                "vertical" => (18, 1d),
                _ => throw new InvalidOperationException("Unsupported FCU control")
            };
            if (field is 16 or 17 && values[field] % 2 != 0) throw new InvalidOperationException("Release the FCU button first");
            command = values[field] + Math.Round(delta);
        }
        check(SimConnect_SetDataOnSimObject(handle, Definition + (uint)field, 0, 0, 1, 8, ref command), "Follower " + Kind + " " + axis);
        if (Kind == AircraftPanel.Fenix && field is 16 or 17)
        {
            release = (field, command, DateTimeOffset.UtcNow);
        }
        return true;
    }
    private (int Field, double Value, DateTimeOffset At)? release;
    public void ReleaseButton(nint handle, Action<int, string> check)
    {
        if (release is not { } press || DateTimeOffset.UtcNow - press.At < TimeSpan.FromMilliseconds(100)) return;
        release = null;
        // The Fenix push and release are consecutive counter values, not two toggles.
        if (Kind != AircraftPanel.Fenix || values.Length != Fields.Length ||
            values[press.Field] != press.Value && values[press.Field] != press.Value - 1) return;
        var next = press.Value + 1;
        check(SimConnect_SetDataOnSimObject(handle, Definition + (uint)press.Field, 0, 0, 1, 8, ref next), "Release FCU button");
    }
}

internal sealed class ModePreparation
{
    private readonly HashSet<string> sent = [];
    private string? pending;
    private DateTimeOffset issued;
    private string? title;
    internal string? ManualAxis { get; private set; }
    public void Reset() { sent.Clear(); pending = null; ManualAxis=null; issued = default; title = null; }
    public string? Advance(IFollowerSession sim, FollowerController follower, DateTimeOffset now, Action<string> request, out bool failed)
    {
        failed = false;
        if (follower.PilotOnly) return "Read only";
        if (!follower.Settings.Assist) return null;
        if (title != null && title != sim.OwnTitle) { failed = true; return "Aircraft changed. Start again."; }
        if (follower.DataBlockReason(now) is { } block) { failed = sent.Count != 0; return block; }
        var read = follower.Readback;
        if (!follower.IsPmdg && pending != null && now - issued > TimeSpan.FromSeconds(5)) { failed = true; return pending.ToUpperInvariant() + " not confirmed. Check cockpit."; }
        if (follower.Missing737Panel(now)) return "No 737 MCP data";
        if (read is not { Available: true } || now - read.ReceivedAt > TimeSpan.FromSeconds(2) || sim.OwnTitle.Length == 0 || sim.CameraActive)
            return "Waiting for AP data";
        if (sim.Flight!.StallWarning || sim.PmdgState is { DisengageBar: true } && follower.IsPmdg)
        { failed = true; return "Check stall warning, AP controls and selector readback."; }
        if (follower.IsPmdg && sim.PmdgState is {} panel)
        {
            if (follower.Settings.Speed && panel.SpeedBlank) return PilotAdvice.BlankSpeed;
            if (follower.Settings.Heading && !panel.HeadingSelected) return McpChecklist.Heading;
        }
        if (follower.Settings.Speed && (!read.AtArmKnown ||
                !(read.MachMode ? read.Mach is >= .1 and <= 1 : read.Ias is >= 30 and <= 650)) ||
            !double.IsFinite(read.Heading + read.Vs + read.Altitude))
        { failed = true; return "Check stall warning, AP controls and selector readback."; }
        if (follower.Preview == null) return "Waiting for a valid guidance solution";
        title = sim.OwnTitle;
        bool Need(string axis) => axis switch
        {
            "ap" => follower.IsPmdg ? sim.PmdgState?.Cmd != true : !read.MasterEngaged,
            "at" => follower.Settings.Speed && read.AtArmKnown && !read.AtArmed,
            // The NG3 needs a confirmed altitude on the correct side before V/S.
            // FollowerController requests it once after the new ALT is read back.
            "vertical" => !follower.IsPmdg && follower.Settings.Altitude && follower.Settings.VerticalSpeed && !read.VsMode && !read.AltitudeHold,
            _ => false
        };
        if (pending != null)
        {
            if (read.ReceivedAt <= issued || Need(pending))
            {
                if (follower.IsPmdg && now-issued>TimeSpan.FromSeconds(5))
                { ManualAxis=pending; return McpChecklist.Wait; }
                return "Waiting for " + pending.ToUpperInvariant();
            }
            pending = null; ManualAxis=null;
        }
        foreach (var axis in new[] { "ap", "at", "vertical" })
        {
            if (!Need(axis)) continue;
            if (!sent.Add(axis)) { failed = true; return "Cockpit mode changed. Start again."; }
            pending = axis; issued = now; request(axis); return "Waiting for " + axis.ToUpperInvariant();
        }
        return null;
    }
}
