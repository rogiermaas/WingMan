using static EscortPlane2024.NativeSimConnect;

namespace EscortPlane2024;

internal sealed record AutopilotReadback(double Ias, double Mach, double Heading, double Altitude, double Vs,
    bool MachMode, bool VsMode, bool Available, bool AtArmed, DateTimeOffset ReceivedAt)
{
    public string AtArmSource { get; init; } = "Generic SimConnect";
    public bool AtArmKnown { get; init; } = true;
    public bool MasterEngaged { get; init; }
    public bool AltitudeHold { get; init; }
    public bool MasterKnown { get; init; } = true;
    public bool VsModeKnown { get; init; } = true;

    // These are independent feedback lamps. A selected V/S (even zero) is
    // neither proof of V/S mode nor a reason to clear it.
    internal static (bool? Master, bool? Vertical) DisplayModes(AutopilotReadback? read, bool connected, DateTimeOffset now)
    {
        if (!connected || read is not { Available: true } || now < read.ReceivedAt ||
            now - read.ReceivedAt > TimeSpan.FromSeconds(3)) return (null, null);
        return (read.MasterKnown ? read.MasterEngaged : null, read.VsModeKnown ? read.VsMode : null);
    }
    public string AutothrottleStatus => !AtArmKnown ? "Autothrottle arm state unavailable. Check the aircraft switches."
        : AtArmed ? "Autothrottle armed."
        : AtArmSource == "Generic SimConnect" ? "Simulator does not report autothrottle armed. Check the aircraft switches."
        : "Autothrottle is not armed.";
}

internal sealed class StandardAutopilot(Diagnostics log, Func<nint> handle, Action<int, string> check)
{
    public const uint Speed = 800, Mach = 801, Heading = 802, Altitude = 803, Vs = 804, VsOn = 805;
    public const uint ApMaster=806, AtArm=807;
    public AutopilotReadback? State { get; set; }
    internal static bool IsStock787(string title, bool workingTitle787) =>
        title.Trim().Equals("787-10", StringComparison.OrdinalIgnoreCase) ||
        workingTitle787 && title.Contains("787", StringComparison.OrdinalIgnoreCase);
    internal static AutopilotReadback ResolveAutothrottle(AutopilotReadback standard, string title, bool workingTitle787, double boeingArm)
    {
        // Installed WT 787 BoeingAPSimVarPublisher reads this switch state, while the
        // generic arm/active SimVars can remain false even with both cockpit switches armed.
        // Normal relay operation does not run the optional traffic/instrument bridge.
        // The stock 787-10's observed exact TITLE is sufficient identification here;
        // other titles still require active WT instrument evidence. Never apply this
        // global L-var to another aircraft merely because it retained a prior value.
        if (!IsStock787(title, workingTitle787)) return standard;
        return standard with { AtArmed = boeingArm == 1, AtArmKnown = boeingArm is 0 or 1,
            AtArmSource = "WT 787 AS01B_AUTO_THROTTLE_ARM_STATE" };
    }
    public void Initialize()
    {
        foreach (var (id, name) in new[] { (ApMaster,"AUTOPILOT_ON"), (AtArm,"AUTO_THROTTLE_ARM"), (Speed, "AP_SPD_VAR_SET"), (Mach, "AP_MACH_VAR_SET"),
            (Heading, "HEADING_BUG_SET"), (Altitude, "AP_ALT_VAR_SET_ENGLISH"), (Vs, "AP_VS_VAR_SET_ENGLISH"), (VsOn, "AP_PANEL_VS_ON") })
            check(SimConnect_MapClientEventToSimEvent(handle(), id, name), $"Standard AP map {name}");
    }
    public void Send(uint id, uint value)
    {
        // AP and A/T requests are gated by ModePreparation on explicit starts only.
        check(SimConnect_TransmitClientEvent_EX1(handle(), 0, id, 1, 0x10, value, 0, 0, 0, 0), $"Follower standard event {id}={value}");
        log.Write("autopilot_command", new { id, value, adapter = "Standard SimConnect", slot = 0 });
    }
}
