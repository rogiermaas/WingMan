namespace EscortPlane2024;

// Presentation only. Never change a flight mode or re-engage after a stop.
internal static class PilotAdvice
{
    internal const string BlankSpeed = "PMDG speed window is blank — select a speed mode first";
    internal static string? CockpitStep(string? reason, AutopilotReadback? current = null, PmdgState? pmdg = null)
    {
        const string prefix = "Waiting to resume: ";
        if (reason?.StartsWith(prefix, StringComparison.Ordinal) == true) reason = reason[prefix.Length..];
        // A stopped check can stay on screen briefly. Clear it on positive
        // feedback without retrying a request or restarting the flight.
        if (current is { Available: true })
        {
            bool master = current.MasterKnown && current.MasterEngaged;
            bool armed = current.AtArmKnown && current.AtArmed;
            bool vertical = current.VsModeKnown && current.VsMode;
            if (reason switch
            {
                BlankSpeed => pmdg is { SpeedBlank: false },
                "Automatic PMDG height matching requires CMD A or CMD B engaged" or
                "Automatic height matching requires the aircraft autopilot engaged" or
                "AP not confirmed. Check cockpit." => master,
                "AT not confirmed. Check cockpit." => armed,
                "Confirm AP and autothrottle arm before continuing" => master && armed,
                "Select V/S or altitude hold in the aircraft, or uncheck automatic V/S" => vertical || current.AltitudeHold,
                "VERTICAL not confirmed. Check cockpit." => vertical,
                _ => vertical && reason?.EndsWith(" did not confirm V/S mode", StringComparison.Ordinal) == true
            }) return null;
        }
        return reason switch
        {
            "Select HDG / V/S instead of TRK / FPA" => "Select HDG / V/S on the FCU.",
            "Select speed on the FCU" => "Select speed on the FCU.",
            "Select heading on the FCU" => "Select heading on the FCU.",
            "Choose 100 ft increments on the FCU" => "Set the FCU altitude step to 100 ft.",
            BlankSpeed => "Select a speed mode to open the PMDG speed window.",
            "Automatic PMDG height matching requires CMD A or CMD B engaged" => "Engage CMD A or CMD B for altitude control.",
            "Automatic height matching requires the aircraft autopilot engaged" => "Turn on the autopilot for altitude control.",
            "Select V/S or altitude hold in the aircraft, or uncheck automatic V/S" => "Select V/S or ALT HOLD in the cockpit.",
            "Confirm AP and autothrottle arm before continuing" => "Check the autopilot and the A/T arm switch.",
            "AP not confirmed. Check cockpit." => "Check that the autopilot is on.",
            "AT not confirmed. Check cockpit." => "Check the A/T arm switch.",
            "VERTICAL not confirmed. Check cockpit." => "Check V/S mode in the cockpit.",
            "Cockpit mode changed. Start again." => "Check the autopilot modes.",
            _ when reason?.EndsWith(" did not confirm V/S mode", StringComparison.Ordinal) == true =>
                "Check V/S mode in the cockpit.",
            _ when reason?.Contains(" command not confirmed", StringComparison.Ordinal) == true =>
                reason.Split(' ')[0] switch {
                    "heading" => "Check the heading selector.",
                    "speed" => "Check the speed selector.",
                    "altitude" => "Check the altitude selector.",
                    "vs" => "Check V/S mode in the cockpit.",
                    _ => null
                },
            _ => null
        };
    }

    internal static bool Usable(GuidanceSolution? plan, string? dataIssue) =>
        dataIssue == null && plan is { Ias: > 0, Mach: > 0, MagneticHeading: >= 0 and < 360, AltitudeFeet: >= 0 }
        && double.IsFinite(plan.Ias + plan.Mach + plan.AltitudeFeet + plan.VerticalSpeedFpm);
}

// The Working Title 787 shares both indicator lamps between heading and
// track. All-zero data may mean a missing variable. Never infer a switch
// position from it, from the heading bug alone or from aircraft motion.
internal sealed class BoeingHeadingFeedback
{
    private DateTimeOffset received, since;
    private string? step;
    internal void Reset() { received = since = default; step = null; }
    internal void Observe(double selected, double hold, double track, DateTimeOffset now)
    {
        string? next = (selected, hold, track) switch {
            (0, 1, 0) => "Press the heading knob to select HDG SEL.",
            (0, 1, 1) or (1, 0, 1) => "Switch TRK to HDG and check HDG SEL.",
            _ => null
        };
        if (step != next || now < received || now - received > TimeSpan.FromSeconds(2)) since = now;
        step = next;
        received = now;
    }
    internal string? Action(DateTimeOffset now) =>
        now >= received && now - received <= TimeSpan.FromSeconds(2) &&
        received - since >= TimeSpan.FromMilliseconds(700) ? step : null;
}
