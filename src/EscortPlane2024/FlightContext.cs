namespace EscortPlane2024;

// Upper bits of the existing numeric flight context. Bits 0-7 are settings,
// 8-16 are 787 lamps. Keep the order aligned with diagnostic-import.py.
[Flags]
internal enum FlightObservation
{
    None = 0, Preparing = 1 << 17, Waiting737 = 1 << 18, Empty737 = 1 << 19,
    Invalid737 = 1 << 20, SpeedConflict = 1 << 21, PositionRejected = 1 << 22,
    LeadStale = 1 << 23, RelayDisconnected = 1 << 24, LeadOffline = 1 << 25,
    SharingOff = 1 << 26, LeadUnavailable = 1 << 27, LeadPausedOrAccelerated = 1 << 28
}

internal sealed partial class DevReport
{
    private DateTimeOffset nextMotion, lastLead, lastSource;
    internal bool Preparing { get; set; }
    // Keep short interruptions until the next sample. Multiple causes may coexist.
    private FlightObservation interruptions;
    internal void NoteInterruption(FlightObservation cause) => interruptions |= cause;
    private int FlightObservations(IFollowerSession sim, FollowerController follower, DateTimeOffset now)
    {
        var bits = interruptions;
        interruptions = FlightObservation.None;
        if (Preparing) bits |= FlightObservation.Preparing;
        if (follower.Missing737Panel(now)) bits |= FlightObservation.Waiting737;
        if (sim is SimConnectManager native && AircraftIdentification.CouldBe737(sim.OwnTitle))
            bits |= native.Pmdg.PacketIssue(now);
        if (Preparing || follower.Active || follower.WaitingForTelemetry)
        {
            if (sim.Focus.SpeedDisagreement) bits |= FlightObservation.SpeedConflict;
            if (sim.Focus.LastIssue != null) bits |= FlightObservation.PositionRejected;
            if (sim.Focus.Latest is { } fix && (now - fix.SourceTime).TotalSeconds > 2)
                bits |= FlightObservation.LeadStale;
        }
        return (int)bits;
    }
    // No callsigns, livery, full titles or persistent pilot identifiers. A small
    // fixed vocabulary also works on aircraft with no vendor-specific adapter.
    private static readonly string[] Families = ["B78X","B789","B788","B738","B737","B739","B38M","B744",
        "B77W","A318","A319","A320","A20N","A321","A21N","A332","A333","A359","A35K","A388",
        "C172","C152","C208","TBM9","DA40","DA62","BE58","B350","CJ4","C700","CRJ7","E190","F18"];
    internal static int Family(string? type) => Array.IndexOf(Families, type?.Trim().ToUpperInvariant()) + 1;

    private void RecordContext(DateTimeOffset now, IFollowerSession sim, FollowerController follower)
    {
        var t = sim.Focus; var g = follower.Preview; var f = sim.Flight!; var own = sim.Own!;
        var s = follower.Settings;
        if (now >= next)
        {
            Observe(now, 10, [Family((sim as SimConnectManager)?.OwnDetails[1]),s.BehindNm,
                s.RightNm*FormationGeometry.FeetPerNm,s.AboveNm*FormationGeometry.FeetPerNm,
                s.MinIas,s.MaxIas,s.MaxMach,s.MaxVs,s.SmoothingSamples,s.CircleBelowFeet,s.CircleIas,
                s.OverrideMaxSpeed?1:0,s.AltitudeCeiling,s.HoldLast?1:0, f.AmbientPressure,f.AmbientTemperature,
                f.StallSpeed,f.EffectiveFlapIndex??Missing]);
        }
        // Only the chosen lead. A receiver cannot observe a remote add-on's
        // internal panel. Its pilot decides separately whether to share it.
        bool tracking = Preparing || follower.Active || follower.WaitingForTelemetry || ReadOnly && g != null;
        if (tracking && t.Latest is { } lead && lead.ReceivedAt != lastLead)
        {
            var gap = lastSource == default ? Missing : (lead.SourceTime - lastSource).TotalMilliseconds;
            Event(now, 12, [(now-lead.SourceTime).TotalMilliseconds,(lead.ReceivedAt-lead.SourceTime).TotalMilliseconds,
                gap,t.FastTelemetry?1:0,t.AcceptedSamples,t.RejectedSamples,t.SamplesUsed,t.SpanSeconds,t.Turning?1:0]);
            lastSource = lead.SourceTime; lastLead = lead.ReceivedAt;
        }
        else if (!tracking || t.Latest == null) { lastSource = lastLead = default; }
        if (now < nextMotion) return;
        // Include acquisition without marking it as active autopilot control.
        nextMotion = now.AddMilliseconds(tracking || commands.Count != 0 ? 200 : 1000);
        bool fresh = tracking && t.Latest != null && (now - t.Latest.SourceTime).TotalSeconds is >= -0.5 and <= 3;
        var target = fresh ? t.Latest : null;
        double range = target == null ? Missing : own.Position.DistanceNm(new(target.Latitude, target.Longitude, 0));
        Event(now, 11, [own.GroundSpeedKnots,own.IndicatedSpeedKnots,own.VerticalSpeedFpm,own.TrueTrack,
            f.TrueHeading, f.ThrottlePercent??Missing,range,
            target?.ReportedGroundSpeedKnots??Missing,fresh?t.GroundSpeedKnots??Missing:Missing,
            fresh?t.GroundTrackDegrees??Missing:Missing,fresh?t.VerticalSpeedFpm??Missing:Missing,
            target?.ThrottlePercent??Missing,g?.DesiredGroundSpeed??Missing,g?.OpeningKnots??Missing,
            g?.RangeOpeningKnots??Missing,g?.IasCap??Missing,g?.MachCap??Missing,
            follower.UsingRememberedData?1:0,FreshPanel(now)?1:0]);
    }
}
