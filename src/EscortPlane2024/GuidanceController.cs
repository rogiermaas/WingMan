namespace EscortPlane2024;

internal sealed record FormationSettings(double BehindNm = 1, double RightNm = 0, double AboveNm = 0,
    double MinIas = 210, double MaxIas = 320, double MaxMach = 0.78, double MaxVs = 1500,
    bool Speed = true, bool Heading = true, bool Altitude = true, bool VerticalSpeed = false, int SmoothingSamples = 10,
    int CircleBelowFeet = 0, double CircleIas = 0, bool OverrideMaxSpeed = false,
    bool Route = false, bool AutoSmoothing = false, bool HoldLast = false, bool Assist = false, int AltitudeCeiling = 45000)
{
    public bool Valid => new[] { BehindNm, RightNm, AboveNm, MinIas, MaxIas, MaxMach, MaxVs }.All(double.IsFinite)
        && BehindNm is >= 0 and <= 100 && Math.Abs(RightNm) <= 20 && Math.Abs(AboveNm) <= 5
        && MinIas >= 40 && MaxIas <= 600 && MinIas < MaxIas && MaxMach is >= 0.2 and <= 0.95 && MaxVs is >= 100 and <= 6000 && SmoothingSamples is >= 3 and <= 30
        && AltitudeCeiling is >= 1000 and <= 45000 && (CircleBelowFeet == 0 || CircleBelowFeet is >= 500 and <= 20000 && CircleBelowFeet % 100 == 0)
        && (CircleIas == 0 || double.IsFinite(CircleIas) && CircleIas is >= 40 and <= 600);
}

internal sealed record GuidanceSolution(string Mode, double AlongErrorNm, double CrossErrorNm, double VerticalErrorFeet,
    double DesiredGroundSpeed, double Ias, double Mach, double MagneticHeading, double AltitudeFeet, double VerticalSpeedFpm,
    string Limit, Position Slot)
{
    public double? OrbitRadiusNm { get; init; }
    public double IasCap { get; init; }
    public double MachCap { get; init; }
    public string CatchUpCap { get; init; } = "";
    public double OpeningKnots { get; init; }
    public double RangeOpeningKnots { get; init; }
    public double Track { get; init; }
    public double LeadSpeed { get; init; }
    public bool Route { get; init; }
}

internal static class FormationGeometry
{
    public const double FeetPerNm = 1852 / 0.3048;
    public static double Normalize(double angle) => (angle % 360 + 360) % 360;
    public static double Angle(double angle) => Normalize(angle + 180) - 180;
    public static (double North, double East) Displacement(Position from, Position to)
    {
        var a = from.Latitude * Math.PI / 180; var b = to.Latitude * Math.PI / 180;
        var dlon = (to.Longitude - from.Longitude) * Math.PI / 180;
        var bearing = Math.Atan2(Math.Sin(dlon) * Math.Cos(b), Math.Cos(a) * Math.Sin(b) - Math.Sin(a) * Math.Cos(b) * Math.Cos(dlon));
        var distance = from.DistanceNm(to);
        return (distance * Math.Cos(bearing), distance * Math.Sin(bearing));
    }
    public static Position Offset(Position origin, double northNm, double eastNm, double upFeet = 0)
    {
        var distance = Math.Sqrt(northNm * northNm + eastNm * eastNm) / 3440.065;
        var bearing = Math.Atan2(eastNm, northNm);
        var lat = origin.Latitude * Math.PI / 180; var lon = origin.Longitude * Math.PI / 180;
        var lat2 = Math.Asin(Math.Sin(lat) * Math.Cos(distance) + Math.Cos(lat) * Math.Sin(distance) * Math.Cos(bearing));
        var lon2 = lon + Math.Atan2(Math.Sin(bearing) * Math.Sin(distance) * Math.Cos(lat), Math.Cos(distance) - Math.Sin(lat) * Math.Sin(lat2));
        return new(lat2 * 180 / Math.PI, Angle(lon2 * 180 / Math.PI), origin.AltitudeFeet + upFeet);
    }
    public static Position Slot(Position target, double track, FormationSettings settings)
    {
        var r = track * Math.PI / 180;
        return Offset(target, -settings.BehindNm * Math.Cos(r) - settings.RightNm * Math.Sin(r),
            -settings.BehindNm * Math.Sin(r) + settings.RightNm * Math.Cos(r), settings.AboveNm * FeetPerNm);
    }
    // The two position reports rarely have the same timestamp. Align the
    // horizontal display only, bounded even if an update arrives late.
    public static Position DisplayPosition(Position fix, double course, double knots, double ageSeconds)
    {
        if (ageSeconds <= 0 || !double.IsFinite(course + knots + ageSeconds) || knots is < 3 or > 1500) return fix;
        var distance = knots * Math.Min(ageSeconds, .75) / 3600;
        var radians = course * Math.PI / 180;
        return Offset(fix, distance * Math.Cos(radians), distance * Math.Sin(radians));
    }
}

internal sealed partial class GuidanceController
{
    private string mode = "CAPTURE";
    private DateTimeOffset? settledSince;
    private double? overtakenTrack;
    private bool altitudeOrbit;
    public void Reset() { mode = "CAPTURE"; settledSince = null; overtakenTrack = null; altitudeOrbit = false; }
    public GuidanceSolution Calculate(OwnTelemetry own, FlightTelemetry flight, TargetEstimator target, FormationSettings s, DateTimeOffset now, bool brakeProven=false)
    {
        if (s.CircleBelowFeet > 0 && target.Latest is { } lead && target.TrustedGroundStatus)
        {
            var agl = lead.IsOnGround ? 0 : lead.AboveGroundFeet;
            if (agl == null) throw new InvalidOperationException("Lead height unavailable: update the lead's WingMan or disable altitude circling");
            if (agl <= s.CircleBelowFeet) altitudeOrbit = true;
            else if (agl > s.CircleBelowFeet + 100 && target.GroundSpeedKnots is > 40 && target.GroundTrackDegrees != null) altitudeOrbit = false;
            if (altitudeOrbit)
            {
                mode = "CAPTURE"; settledSince = null; overtakenTrack = null;
                // Lead MSL minus AGL gives the terrain elevation beneath the lead.
                var groundReference = lead with { RawAltitude = lead.RawAltitude - Math.Max(0, agl.Value) * .3048 };
                return CalculateOrbit(own, flight, groundReference, s, now, s.CircleBelowFeet);
            }
        }
        else altitudeOrbit = false;
        if (target.GroundOrbitTarget is { } ground)
        {
            mode = "CAPTURE"; settledSince = null; overtakenTrack = null;
            return CalculateOrbit(own, flight, ground, s, now, s.CircleBelowFeet > 0 ? s.CircleBelowFeet : null);
        }
        if (!s.Valid || !flight.Valid || target.Latest == null || target.GroundTrackDegrees == null || target.GroundSpeedKnots == null)
            throw new InvalidOperationException("Guidance inputs unavailable");
        var t = target.Latest;
        var track = target.GroundTrackDegrees.Value;
        var measuredSpeed = target.GroundSpeedKnots.Value;
        if (s.AutoSmoothing && target.CheckedSpeed is > 40 and < 1500) measuredSpeed = target.CheckedSpeed.Value;
        measuredSpeed = target.StableSpeed(measuredSpeed);
        // WingMan peers report their own groundspeed directly. Fresh coordinate
        // motion is still required before trusting that faster speed signal.
        var speed = target.TrustedGroundStatus && t.ReportedGroundSpeedKnots is > 40 and <= 1500
            && Math.Abs(t.ReportedGroundSpeedKnots.Value - measuredSpeed) < 70
            ? measuredSpeed * .3 + t.ReportedGroundSpeedKnots.Value * .7 : measuredSpeed;
        var tr = track * Math.PI / 180;
        var leadRadians = tr;
        double trailLag = 0;
        var targetAge = Math.Clamp((now - t.SourceTime).TotalSeconds, 0, 2);
        var targetPosition = FormationGeometry.Offset(target.SmoothedPosition ?? new(t.Latitude, t.Longitude, t.RawAltitude / 0.3048),
            speed * targetAge / 3600 * Math.Cos(tr), speed * targetAge / 3600 * Math.Sin(tr), (target.VerticalSpeedFpm ?? 0) * targetAge / 60);
        var slot = FormationGeometry.Slot(targetPosition, track, s);
        if (s.Route && s.BehindNm > 0)
        {
            // Older path points supply the tangent through bends. Use the lead's current
            // altitude so route mode never replays a completed descent or a ground phase.
            var lag = Math.Max(0, s.BehindNm - speed * targetAge / 3600);
            if (lag > 0)
            {
                var fix = target.Trail.Behind(lag) ?? throw new InvalidOperationException("Building lead route");
                trailLag = lag;
                track = fix.Track; tr = track * Math.PI / 180;
                slot = FormationGeometry.Slot(fix.Position with { AltitudeFeet = targetPosition.AltitudeFeet }, track, s with { BehindNm = 0 });
            }
        }
        var ownAge = Math.Clamp((now - own.ReceivedAt).TotalSeconds, 0, 2); var ownTrack = own.TrueTrack * Math.PI / 180;
        var ownPosition = FormationGeometry.Offset(own.Position, own.GroundSpeedKnots * ownAge / 3600 * Math.Cos(ownTrack),
            own.GroundSpeedKnots * ownAge / 3600 * Math.Sin(ownTrack), own.VerticalSpeedFpm * ownAge / 60);
        var (north, east) = FormationGeometry.Displacement(ownPosition, slot);
        var along = north * Math.Cos(tr) + east * Math.Sin(tr);
        var cross = -north * Math.Sin(tr) + east * Math.Cos(tr);
        var vertical = slot.AltitudeFeet - ownPosition.AltitudeFeet;
        var (leadNorth, leadEast) = FormationGeometry.Displacement(ownPosition, targetPosition);
        var separation = Math.Sqrt(leadNorth * leadNorth + leadEast * leadEast);
        var leadAlong = leadNorth * Math.Cos(tr) + leadEast * Math.Sin(tr);
        var trackDifference = Math.Abs(FormationGeometry.Angle(track - own.TrueTrack));
        if (s.Route && s.BehindNm > 0) leadAlong = along + s.BehindNm;
        if (overtakenTrack == null && (leadAlong < -.03 && trackDifference <= 75 || separation <= .6 && trackDifference > 60))
            overtakenTrack = own.TrueTrack;
        if (overtakenTrack is double heldTrack)
        {
            var heldRadians = heldTrack * Math.PI / 180;
            var leadAheadOnHeldTrack = leadNorth * Math.Cos(heldRadians) + leadEast * Math.Sin(heldRadians);
            var rejoinMargin = Math.Clamp(s.BehindNm / 2, .035, .12);
            var change = Math.Abs(FormationGeometry.Angle(track - heldTrack));
            // After a bend the lead can be well ahead on the new leg without
            // ever passing the nose on the old heading. Don't hold it forever.
            var clearOfTurn = change is > 45 and <= 110 && separation >= 1.5 && leadAlong >= .75
                && leadAheadOnHeldTrack >= -.25 && targetAge < 1 && target.LastIssue == null &&
                !target.SpeedDisagreement && (!s.Route || along >= 0);
            if (clearOfTurn || leadAlong >= rejoinMargin && leadAheadOnHeldTrack >= rejoinMargin && change <= 45)
                overtakenTrack = null;
        }
        if (overtakenTrack != null || along < -0.2) { mode = "AHEAD HOLD"; settledSince = null; }
        else if (mode == "AHEAD HOLD" && along > -0.05) mode = "CAPTURE";
        if (mode != "AHEAD HOLD")
        {
            if (Math.Abs(along) < 0.08 && Math.Abs(cross) < 0.05 && Math.Abs(vertical) < 150)
            {
                settledSince ??= now;
                if (now - settledSince >= TimeSpan.FromSeconds(5)) mode = "FOLLOW";
            }
            else { settledSince = null; if (Math.Abs(along) > 0.15 || Math.Abs(cross) > 0.1 || Math.Abs(vertical) > 250) mode = "CAPTURE"; }
        }
        // Heading always follows the target's forward direction: a slot behind cannot command a U-turn.
        var maxIntercept = mode == "AHEAD HOLD" ? 10 : 25;
        var intercept = Math.Clamp(Math.Atan2(cross, Math.Max(0.7, speed * 30 / 3600)) * 180 / Math.PI, -maxIntercept, maxIntercept);
        // Keep spacing and altitude tied to the actual slot. Anticipate only
        // the steering direction, never invent a future route segment.
        double turnLead = 0;
        if (overtakenTrack == null && targetAge < 1 && target.LastIssue == null && !target.SpeedDisagreement)
        {
            if (trailLag > 0)
            {
                var ahead = Math.Clamp(own.GroundSpeedKnots * 4 / 3600 - along, 0, trailLag);
                if (ahead > .01 && target.Trail.Behind(trailLag - ahead) is { } next)
                {
                    var change = FormationGeometry.Angle(next.Track - track);
                    if (Math.Abs(change) <= 90) turnLead = Math.Clamp(change, -18, 18);
                }
            }
            else if (!s.Route && target.Turning && leadAlong > 0 && trackDifference < 45)
                turnLead = Math.Clamp(target.TurnRate * 4, -12, 12);
        }
        var course = overtakenTrack ?? FormationGeometry.Normalize(track + intercept + turnLead);
        var cr = course * Math.PI / 180;
        // Use the remaining distance to the formation slot, not distance to the lead.
        var ownAlongSpeed = own.GroundSpeedKnots * Math.Cos((own.TrueTrack - track) * Math.PI / 180);
        var opening = speed - ownAlongSpeed;
        var rangeOpening = separation < .001 ? 0
            : ((speed * Math.Cos(leadRadians) - own.GroundSpeedKnots * Math.Cos(ownTrack)) * leadNorth
                + (speed * Math.Sin(leadRadians) - own.GroundSpeedKnots * Math.Sin(ownTrack)) * leadEast) / separation;
        var tight = s.BehindNm <= .3;
        var positionGain = tight ? 25 + 40 * Math.Clamp((.5 - Math.Abs(along)) / .3, 0, 1) : 25;
        // Only add closure far from a straight, confirmed slot. Keep the
        // original braking envelope and remove the extra gain before capture.
        if (brakeProven && along>1 && !target.Turning && trackDifference<8 && Math.Abs(cross)<.25 &&
            !target.SpeedDisagreement && overtakenTrack==null && Math.Abs(turnLead)<1)
            positionGain+=8*Math.Clamp((along-1)/2,0,1);
        var correction = !tight && Math.Abs(along) < .04 && Math.Abs(opening) < 3
            ? 0 : CatchUpCorrection(along, -opening, positionGain);
        // Projected forward speed falls during a turn even at constant GS.
        // Do not accelerate through a bend when already at or past the slot.
        if (trackDifference > 12 || Math.Abs(turnLead) > 2)
            correction = Math.Min(correction, Math.Max(0, along - .04) * positionGain);
        var diverging = overtakenTrack is double previousTrack && Math.Abs(FormationGeometry.Angle(track - previousTrack)) > 45;
        var gs = Math.Max(40, overtakenTrack == null ? speed + correction
            : Math.Min(own.GroundSpeedKnots, diverging ? own.GroundSpeedKnots - 10 : speed + Math.Min(-3, correction)));
        var hr = flight.TrueHeading * Math.PI / 180;
        var windNorth = own.GroundSpeedKnots * Math.Cos(ownTrack) - flight.TrueAirspeed * Math.Cos(hr);
        var windEast = own.GroundSpeedKnots * Math.Sin(ownTrack) - flight.TrueAirspeed * Math.Sin(hr);
        var airNorth = gs * Math.Cos(cr) - windNorth; var airEast = gs * Math.Sin(cr) - windEast;
        var tas = Math.Sqrt(airNorth * airNorth + airEast * airEast);
        var magVariation = FormationGeometry.Angle(flight.TrueHeading - flight.MagneticHeading);
        var soundKnots = Math.Sqrt(1.4 * 287.05287 * flight.AmbientTemperature) / (1852.0 / 3600);
        var mach = tas / soundKnots;
        var ias = Cas(mach, flight.AmbientPressure);
        // Calibrate ideal CAS to the aircraft's reported IAS at the current flight condition.
        var calibration = Math.Clamp(own.IndicatedSpeedKnots / Cas(flight.Mach, flight.AmbientPressure), 0.8, 1.2);
        ias *= calibration;
        var lower = s.MinIas;
        var (upper, limitLabel, _) = AircraftSpeedLimits.Ceiling(s, flight, calibration);
        if (lower >= upper) throw new InvalidOperationException($"Minimum IAS is at or above the current maximum ({upper:F0} kt)");
        var limitedIas = Math.Clamp(ias, lower, upper);
        var limitedMach = MachFromCas(limitedIas / calibration, flight.AmbientPressure);
        // Far-away catch-up can request more speed than the aircraft's configured
        // limits allow. Correct crosswind using the airspeed we actually command,
        // rather than the larger, unreachable catch-up demand.
        var crosswind = -windNorth * Math.Sin(cr) + windEast * Math.Cos(cr);
        var headingTrue = FormationGeometry.Normalize(course + Math.Asin(Math.Clamp(-crosswind / (limitedMach * soundKnots), -1, 1)) * 180 / Math.PI);
        var indicatedNow = flight.IndicatedAltitude + own.VerticalSpeedFpm * Math.Clamp((now - flight.ReceivedAt).TotalSeconds, 0, 2) / 60;
        var selectedAltitude = indicatedNow + vertical;
        var correctionVs = Math.Abs(vertical) <= 15 ? 0 : Math.CopySign(Math.Max(100, Math.Abs(vertical) * 2.5), vertical);
        var vs = Math.Clamp((target.VerticalSpeedFpm ?? 0) + correctionVs, -s.MaxVs, s.MaxVs);
        var limit = overtakenTrack.HasValue
            ? diverging ? "Lead changed course sharply. Holding course; reposition if the lead does not return ahead."
                : "Holding course and easing speed until the lead is ahead again."
            : "";
        if (ias < lower - 0.1)
            limit = string.Join(" ", new[] { limit, $"Your minimum IAS {lower:F0} kt prevents further slowdown; you may overtake." }.Where(text => text.Length > 0));
        return new(mode, along, cross, vertical, gs, limitedIas, limitedMach,
            FormationGeometry.Normalize(headingTrue - magVariation), Math.Clamp(selectedAltitude, 0, 45000), vs,
            limit, slot)
        {
            Track = track, LeadSpeed = speed, Route = s.Route, IasCap = upper, MachCap = MachFromCas(upper / calibration, flight.AmbientPressure), OpeningKnots = opening, RangeOpeningKnots = rangeOpening,
            CatchUpCap = ias <= upper + .1 ? "" : limitLabel
        };
    }
    internal static double CatchUpCorrection(double slotErrorNm, double closingKnots, double positionGain = 25)
    {
        // Account for 20 seconds of speed response before sizing the correction.
        // Far away, a braking-distance envelope replaces the old fixed +40 kt cap.
        // Assume 0.5 kt/s deceleration for this guidance model (not an aircraft
        // performance guarantee). Near the slot, proportional correction takes
        // over smoothly and the speed difference tends to zero.
        var remaining = slotErrorNm - closingKnots * 20 / 3600;
        if (remaining <= 0) return Math.Max(-40, remaining * positionGain);
        var brakingEnvelope = Math.Sqrt(2 * 0.5 * 3600 * remaining);
        return Math.Min(remaining * positionGain, brakingEnvelope);
    }
    internal static double Cas(double mach, double pressure)
    {
        var impact = pressure * (Math.Pow(1 + 0.2 * mach * mach, 3.5) - 1);
        return 340.294 / (1852.0 / 3600) * Math.Sqrt(5 * (Math.Pow(impact / 101325 + 1, 2.0 / 7) - 1));
    }
    internal static double MachFromCas(double cas, double pressure)
    {
        var impact = 101325 * (Math.Pow(1 + 0.2 * Math.Pow(cas * (1852.0 / 3600) / 340.294, 2), 3.5) - 1);
        return Math.Sqrt(5 * (Math.Pow(impact / pressure + 1, 2.0 / 7) - 1));
    }
}
