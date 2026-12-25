namespace EscortPlane2024;

// Horizontal motion diagnostics only. Raw traffic altitude is not a validated MSL input.
internal sealed class TargetEstimator(string targetName)
{
    public string Name => targetName;
    private readonly List<CoherentAircraft> history = [];
    private readonly List<CoherentAircraft> recovery = [];
    private bool relayInterrupted;
    public int SampleLimit { get; set; } = 10;
    public RouteTrail Trail { get; } = new();
    public Position? ReferencePosition { get; set; }
    public int SamplesUsed => history.Count;
    public double SpanSeconds => history.Count < 2 ? 0 : (history[^1].SourceTime-history[0].SourceTime).TotalSeconds;
    private readonly AdaptiveWindow window = new();
    private readonly List<CoherentAircraft> speedWindow = [];
    private readonly List<CoherentAircraft> comparisonWindow = [];
    public bool Turning => TurnRate != 0;
    public double TurnRate { get; private set; }
    public double? CheckedSpeed { get; private set; }
    public bool SpeedDisagreement { get; private set; }
    public double? ComparisonSpeed { get; private set; }
    // A very short regression can contain one stalled frame followed by a jump.
    // Prefer the longer position estimate only when it corroborates the peer.
    public double StableSpeed(double measured)
    {
        if (TrustedGroundStatus && !SpeedDisagreement && Latest is { IsOnGround: false, ReportedGroundSpeedKnots: > 40 and <= 1500 } t
            && ComparisonSpeed is > 40 and <= 1500)
        {
            double reported = t.ReportedGroundSpeedKnots.Value, limit = Math.Max(15, reported * .05);
            if (Math.Abs(measured - reported) > limit && Math.Abs(ComparisonSpeed.Value - reported) <= limit)
                return ComparisonSpeed.Value;
        }
        return measured;
    }
    private DateTimeOffset? speedChangeSince;
    private void ResetSpeeds()
    {
        speedWindow.Clear(); comparisonWindow.Clear(); CheckedSpeed = ComparisonSpeed = null;
        speedChangeSince = null; SpeedDisagreement = false;
    }
    private void ClearHistory(bool keepTrail = false)
    {
        if (!keepTrail) Trail.Clear();
        history.Clear(); window.Reset(); ResetSpeeds(); TurnRate = 0;
    }
    public bool FastTelemetry { get; set; }
    // Only the lead's own SimConnect telemetry is authoritative. The legacy
    // multiplayer map has reported on-ground=true for aircraft in flight.
    public bool TrustedGroundStatus { get; set; }
    public CoherentAircraft? GroundOrbitTarget { get; private set; }
    public string? LastIssue { get; private set; }
    public DateTimeOffset? LastIssueAt { get; private set; }
    public Position? SmoothedPosition { get; private set; }
    public ulong? TargetId { get; private set; }
    public bool MatchById { get; private set; }
    public CoherentAircraft? Latest { get; private set; }
    public int AcceptedSamples { get; private set; }
    public int RejectedSamples { get; private set; }
    public double? GroundSpeedKnots { get; private set; }
    public double? GroundTrackDegrees { get; private set; }
    public double? VerticalSpeedFpm { get; private set; }
    public void LockIdentity(ulong id, bool matchById = false) { Reset(); TargetId = id; MatchById = matchById; }
    public bool Matches(CoherentAircraft sample) => MatchById ? sample.TrafficId == TargetId : string.Equals(sample.Name, targetName, StringComparison.OrdinalIgnoreCase);
    public string? Observe(CoherentAircraft sample)
    {
        if (!MatchById && !string.Equals(sample.Name, targetName, StringComparison.OrdinalIgnoreCase)) return "different name";
        if (TargetId.HasValue && sample.TrafficId != TargetId) return Reject("target identity changed; reconnect to reacquire");
        if (!double.IsFinite(sample.Latitude) || Math.Abs(sample.Latitude) > 90 || !double.IsFinite(sample.Longitude) || Math.Abs(sample.Longitude) > 180
            || !double.IsFinite(sample.RawAltitude) || sample.RawAltitude is < -600 or > 30000)
            return Reject("invalid position");
        if (Latest is { } previous)
        {
            var dt = (sample.SourceTime - previous.SourceTime).TotalSeconds;
            if (dt <= 0) return Reject("non-increasing timestamp");
            if (relayInterrupted)
            {
                if (dt<=5 && !sample.IsOnGround && sample.ReportedGroundSpeedKnots is >40 and <=1500 &&
                    sample.Model==previous.Model)
                    return RejectMotion("confirming route after a short gap",sample);
                ResetMotion();
                return Observe(sample);
            }
            if (dt > 2)
            {
                ResetSpeeds();
                // Keep the old leg inaccessible to guidance while four fresh
                // observations validate a short gap on this same airborne lead.
                if (dt<=5 && FastTelemetry && TrustedGroundStatus && !previous.IsOnGround && !sample.IsOnGround &&
                    previous.ReportedGroundSpeedKnots is >40 and <=1500 && sample.ReportedGroundSpeedKnots is >40 and <=1500 &&
                    GroundTrackDegrees!=null && Trail.Length>0)
                    return RejectMotion("confirming route after a short gap",sample);
                Trail.Clear();
            }
            if (dt > 5)
            {
                ClearHistory(); GroundSpeedKnots = null; GroundTrackDegrees = null; VerticalSpeedFpm = null; SmoothedPosition = null;
            }
            else if (new Position(previous.Latitude, previous.Longitude, 0).DistanceNm(new(sample.Latitude, sample.Longitude, 0)) * 3600 / dt > 1500)
                return RejectMotion("implausible horizontal jump", sample);
            else if (Math.Abs(sample.RawAltitude - previous.RawAltitude) / 0.3048 * 60 / dt > 10000)
                return RejectMotion("implausible vertical jump", sample);
            else if (!(TrustedGroundStatus && (sample.IsOnGround || previous.IsOnGround))
                && GroundSpeedKnots is > 40 && GroundTrackDegrees is double course)
            {
                var movement = new Position(previous.Latitude, previous.Longitude, 0).DistanceNm(new(sample.Latitude, sample.Longitude, 0));
                if (movement < 0.002 && dt >= 0.5) return RejectMotion("multiplayer position frozen", sample);
                var angle = course * Math.PI / 180;
                if (TrustedGroundStatus && previous.ReportedGroundSpeedKnots > 40 && movement > .002)
                {
                    var (n, e) = Displacement(previous.Latitude, previous.Longitude, sample.Latitude, sample.Longitude);
                    if (n * Math.Cos(angle) + e * Math.Sin(angle) < -4)
                        return RejectMotion("multiplayer position moved backwards", sample);
                }
                var distance = StableSpeed(GroundSpeedKnots.Value) * dt / 3600;
                var expected = FormationGeometry.Offset(SmoothedPosition ?? new(previous.Latitude, previous.Longitude, previous.RawAltitude / 0.3048),
                    distance * Math.Cos(angle), distance * Math.Sin(angle), (VerticalSpeedFpm ?? 0) * dt / 60);
                if (expected.DistanceNm(new(sample.Latitude, sample.Longitude, 0)) > Math.Max(0.03, distance * 0.65)
                    || Math.Abs(expected.AltitudeFeet - sample.RawAltitude / 0.3048) > Math.Max(150, Math.Abs(VerticalSpeedFpm ?? 0) * dt / 60 + 80))
                    return RejectMotion("multiplayer position correction", sample);
            }
        }
        if (TrustedGroundStatus && Latest is { } last && last.IsOnGround != sample.IsOnGround)
        {
            // Never mix a landing rollout or takeoff with the previous phase's
            // regression. Absolute jump checks above still apply across phases.
            ClearHistory(); GroundSpeedKnots = null; GroundTrackDegrees = null;
            VerticalSpeedFpm = null; SmoothedPosition = null;
        }
        TargetId ??= sample.TrafficId;
        recovery.Clear(); LastIssue = null; LastIssueAt = null;
        Latest = sample; AcceptedSamples++;
        if (!TrustedGroundStatus || !sample.IsOnGround) Trail.Add(sample);
        history.Add(sample);
        history.RemoveAll(p => sample.SourceTime - p.SourceTime > TimeSpan.FromSeconds(35));
        var limit = ReferencePosition is { IsValid: true } own
            ? window.Samples(own.DistanceNm(new(sample.Latitude, sample.Longitude, 0))) : Math.Clamp(SampleLimit, 3, 30);
        while (history.Count > limit || ReferencePosition != null && history.Count > 3 && SpanSeconds > 1.1) history.RemoveAt(0);
        speedWindow.Add(sample);
        while (speedWindow.Count > 12 || speedWindow.Count > 3 && (sample.SourceTime-speedWindow[0].SourceTime).TotalSeconds > 1.1)
            speedWindow.RemoveAt(0);
        TurnRate = EstimateTurnRate(speedWindow.Count >= 5 ? speedWindow : history);
        if (Turning && history.Count > 5) history.RemoveRange(0, history.Count - 5);
        if (Turning && speedWindow.Count > 5) speedWindow.RemoveRange(0, speedWindow.Count - 5);
        CheckedSpeed = IndependentSpeed(speedWindow);
        CheckReportedSpeed(sample);
        Estimate();
        UpdateGroundOrbitTarget(sample);
        return null;
    }
    private void UpdateGroundOrbitTarget(CoherentAircraft sample)
    {
        if (TrustedGroundStatus && sample.IsOnGround) GroundOrbitTarget = sample;
        else if (!TrustedGroundStatus || (GroundSpeedKnots is > 40 && GroundTrackDegrees != null)) GroundOrbitTarget = null;
    }
    private static double? IndependentSpeed(List<CoherentAircraft> samples)
    {
        if (samples.Count < 3) return null;
        var origin = samples[0];
        var mean = samples.Average(s => (s.SourceTime - origin.SourceTime).TotalSeconds);
        double nn=0, ee=0, tt=0;
        foreach (var sample in samples)
        {
            double dt=(sample.SourceTime-origin.SourceTime).TotalSeconds - mean;
            var (n,e)=Displacement(origin.Latitude,origin.Longitude,sample.Latitude,sample.Longitude);
            nn+=dt*n; ee+=dt*e; tt+=dt*dt;
        }
        return tt > .001 ? Math.Sqrt(nn*nn+ee*ee)/tt*3600/1852 : null;
    }
    // Both readings belong to the same lead and end at this accepted fix.
    // Repainting the instrument or replaying a packet cannot advance either timer.
    private void CheckReportedSpeed(CoherentAircraft sample)
    {
        if (!TrustedGroundStatus || sample.IsOnGround || sample.ReportedGroundSpeedKnots is not (> 40 and <= 1500))
        {
            speedChangeSince = null; SpeedDisagreement = false; comparisonWindow.Clear(); ComparisonSpeed = null;
            return;
        }
        comparisonWindow.Add(sample);
        while (comparisonWindow.Count > 40 || (sample.SourceTime - comparisonWindow[0].SourceTime).TotalSeconds > 3)
            comparisonWindow.RemoveAt(0);
        ComparisonSpeed = (sample.SourceTime - comparisonWindow[0].SourceTime).TotalSeconds >= 1
            ? IndependentSpeed(comparisonWindow) : null;
        if (ComparisonSpeed is not (> 40 and <= 1500))
        {
            speedChangeSince = null;
            return;
        }
        var measured = ComparisonSpeed.Value;
        var error = Math.Abs(sample.ReportedGroundSpeedKnots.Value - measured);
        var changing = SpeedDisagreement ? error <= Math.Max(10, measured * .03) : error > Math.Max(15, measured * .05);
        if (!changing) { speedChangeSince = null; return; }
        speedChangeSince ??= sample.SourceTime;
        if ((sample.SourceTime - speedChangeSince.Value).TotalSeconds < (SpeedDisagreement ? 1 : 2)) return;
        SpeedDisagreement = !SpeedDisagreement;
        speedChangeSince = null;
    }
    private static double EstimateTurnRate(List<CoherentAircraft> history)
    {
        if (history.Count < 5) return 0;
        // Three consecutive course changes in the same direction indicate a turn.
        // Discard the old straight leg so a long jitter filter cannot delay a waypoint
        // turn for half its window. Alternating coordinate jitter does not qualify.
        var recent = history.TakeLast(5).ToArray();
        var courses = new List<double>();
        for (var i = 1; i < recent.Length; i++)
        {
            var a = recent[i-1]; var b = recent[i];
            var (n, e) = Displacement(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
            if (Math.Sqrt(n*n + e*e) < 4) return 0;
            courses.Add(Math.Atan2(e, n) * 180 / Math.PI);
        }
        var turns = Enumerable.Range(1,3).Select(i => FormationGeometry.Angle(courses[i]-courses[i-1])
            * 2 / (recent[i+1].SourceTime-recent[i-1].SourceTime).TotalSeconds).ToArray();
        return turns.All(t => t is > .4 and < 10) || turns.All(t => t is < -.4 and > -10)
            ? turns.Average() : 0;
    }
    private string Reject(string reason) { RejectedSamples++; return reason; }
    private string? RejectMotion(string reason, CoherentAircraft sample)
    {
        RejectedSamples++; LastIssue = reason; LastIssueAt = sample.SourceTime;
        recovery.Add(sample);
        while (recovery.Count > 4) recovery.RemoveAt(0);
        if (recovery.Count == 4 && (recovery[^1].SourceTime - recovery[0].SourceTime).TotalSeconds >= (FastTelemetry ? 0.25 : 3))
        {
            var courses = new List<double>(); var speeds = new List<double>();
            for (int i = 1; i < recovery.Count; i++)
            {
                var a = recovery[i-1]; var b = recovery[i]; var elapsed = (b.SourceTime-a.SourceTime).TotalSeconds;
                if (elapsed is <= 0 or > 2) return reason;
                var (n, e) = Displacement(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
                speeds.Add(Math.Sqrt(n*n+e*e) * 3600 / 1852 / elapsed);
                courses.Add(Math.Atan2(e,n) * 180 / Math.PI);
                if (Math.Abs(b.RawAltitude-a.RawAltitude) / 0.3048 * 60 / elapsed > 10000) return reason;
            }
            if (speeds.All(v => v is > 40 and < 1500) && speeds.Max() / speeds.Min() < 1.5
                && courses.All(c => Math.Abs(FormationGeometry.Angle(c-courses[0])) < 15))
            {
                // Never differentiate across a correction. Keep the route only if
                // four consistent fixes confirm the original leg within the hold window.
                var continuous = CanRejoinTrail(sample, speeds.Average(), courses[0]);
                ClearHistory(keepTrail: continuous);
                if (continuous) Trail.Add(sample,verifiedRejoin:true);
                else if (!TrustedGroundStatus || recovery.All(r => !r.IsOnGround))
                    foreach (var fix in recovery) Trail.Add(fix);
                history.AddRange(recovery); recovery.Clear(); relayInterrupted=false;
                Latest = sample; AcceptedSamples++; Estimate(); UpdateGroundOrbitTarget(sample); LastIssue = null; LastIssueAt = null;
                return null;
            }
        }
        return reason;
    }
    private bool CanRejoinTrail(CoherentAircraft sample, double recoveredSpeed, double course)
    {
        if (!TrustedGroundStatus || Latest is not { IsOnGround: false, ReportedGroundSpeedKnots: > 40 } last
            || GroundTrackDegrees is not double previousCourse || Trail.Length <= 0 ||
            recovery.Any(r => r.IsOnGround || r.ReportedGroundSpeedKnots is not (> 40 and <= 1500))) return false;
        var seconds = (sample.SourceTime - last.SourceTime).TotalSeconds;
        if (seconds<=0 || seconds>(FastTelemetry?5:2) || Math.Abs(FormationGeometry.Angle(course - previousCourse)) > 8) return false;
        var (n,e) = Displacement(last.Latitude, last.Longitude, sample.Latitude, sample.Longitude);
        var speed = last.ReportedGroundSpeedKnots.Value;
        var distance = speed * 1852 * seconds / 3600;
        return Math.Abs(recoveredSpeed - speed) <= speed * .15 &&
            Math.Abs(sample.ReportedGroundSpeedKnots!.Value - speed) <= speed * .1 &&
            Math.Abs(Math.Sqrt(n*n + e*e) - distance) <= distance * .12 &&
            Math.Abs(FormationGeometry.Angle(Math.Atan2(e,n)*180/Math.PI - previousCourse)) <= 8 &&
            Math.Abs(sample.RawAltitude - last.RawAltitude) / .3048 * 60 <= 10000 * seconds;
    }
    private void Estimate()
    {
        var shortWindow = ReferencePosition != null ? history.Count <= 3 || !FastTelemetry : SampleLimit == 3;
        var minimumSamples = shortWindow ? 3 : 4;
        var minimumSpan = FastTelemetry ? (shortWindow ? 0.15 : 0.25) : (shortWindow ? 0.35 : 3);
        if (history.Count < minimumSamples || (history[^1].SourceTime - history[0].SourceTime).TotalSeconds < minimumSpan)
        { GroundSpeedKnots = null; GroundTrackDegrees = null; VerticalSpeedFpm = null; SmoothedPosition = null; return; }
        var origin = history[0];
        var values = history.Select(p =>
        {
            var (north, east) = Displacement(origin.Latitude, origin.Longitude, p.Latitude, p.Longitude);
            return (Time: (p.SourceTime - origin.SourceTime).TotalSeconds, North: north, East: east);
        }).ToArray();
        var meanT = values.Average(p => p.Time); var meanN = values.Average(p => p.North); var meanE = values.Average(p => p.East);
        var denominator = values.Sum(p => Math.Pow(p.Time - meanT, 2));
        var northMps = values.Sum(p => (p.Time - meanT) * (p.North - meanN)) / denominator;
        var eastMps = values.Sum(p => (p.Time - meanT) * (p.East - meanE)) / denominator;
        var meanAlt = history.Average(p => p.RawAltitude);
        VerticalSpeedFpm = history.Sum(p => ((p.SourceTime - origin.SourceTime).TotalSeconds - meanT) * (p.RawAltitude - meanAlt)) / denominator * 60 / 0.3048;
        var newestTime = values[^1].Time;
        SmoothedPosition = FormationGeometry.Offset(new(origin.Latitude, origin.Longitude, 0),
            (meanN + northMps * (newestTime - meanT)) / 1852, (meanE + eastMps * (newestTime - meanT)) / 1852,
            meanAlt / 0.3048 + VerticalSpeedFpm.Value * (newestTime-meanT) / 60);
        GroundSpeedKnots = Math.Sqrt(northMps * northMps + eastMps * eastMps) * 3600 / 1852;
        // Course is not meaningful at walking pace; never substitute the aircraft nose heading.
        GroundTrackDegrees = GroundSpeedKnots >= 3 ? (Math.Atan2(eastMps, northMps) * 180 / Math.PI + 360) % 360 : null;
    }
    private static (double North, double East) Displacement(double latitude, double longitude, double targetLatitude, double targetLongitude)
    {
        var lat1 = latitude * Math.PI / 180; var lat2 = targetLatitude * Math.PI / 180;
        var dlon = (targetLongitude - longitude) * Math.PI / 180;
        var bearing = Math.Atan2(Math.Sin(dlon) * Math.Cos(lat2), Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dlon));
        var meters = new Position(latitude, longitude, 0).DistanceNm(new(targetLatitude, targetLongitude, 0)) * 1852;
        return (meters * Math.Cos(bearing), meters * Math.Sin(bearing));
    }
    public string StatusAt(DateTimeOffset now)
    {
        if (Latest == null) return $"Searching for {targetName}";
        var age = (now - Latest.SourceTime).TotalSeconds;
        if (LastIssue != null && age <= 5) return "DATA HOLD — filtering multiplayer anomaly";
        if (age > 5) return "TARGET LOST";
        if (age > 2) return "TARGET DATA DELAYED";
        if (!GroundSpeedKnots.HasValue) return "ACQUIRING MOTION";
        // MSFS returned isOnGround=true during TrymTube's confirmed departure/climb.
        // Preserve that flag in raw logs, but never use it to classify flight phase.
        return "MOTION TRACKING";
    }
    public void Reset()
    {
        relayInterrupted=false;
        ClearHistory(); TargetId = null; MatchById = false; Latest = null; GroundSpeedKnots = null; GroundTrackDegrees = null;
        VerticalSpeedFpm = null; SmoothedPosition = null; GroundOrbitTarget = null; recovery.Clear(); LastIssue = null; LastIssueAt = null;
        AcceptedSamples = 0; RejectedSamples = 0;
    }
    public void ResetMotion()
    {
        var id = TargetId; var byId = MatchById;
        Reset(); TargetId = id; MatchById = byId;
    }
    // Keep an airborne leg only for the existing verified-rejoin test.
    // LastIssue blocks guidance until four consistent new positions arrive.
    internal void InterruptRelay()
    {
        if (!FastTelemetry || !TrustedGroundStatus || GroundTrackDegrees==null ||
            Latest is not { IsOnGround:false, ReportedGroundSpeedKnots:>40 and <=1500 } last)
        { ResetMotion(); return; }
        relayInterrupted=true; recovery.Clear(); ResetSpeeds();
        LastIssue="confirming route after a short gap"; LastIssueAt=last.SourceTime;
    }
    // A detached guidance model: never refresh the real feed's timestamps or list status.
    public TargetEstimator Snapshot() => new(Name)
    {
        FastTelemetry = FastTelemetry, TrustedGroundStatus = TrustedGroundStatus, TargetId = TargetId, MatchById = MatchById,
        Latest = Latest, GroundOrbitTarget = GroundOrbitTarget, SmoothedPosition = SmoothedPosition,
        GroundSpeedKnots = GroundSpeedKnots, GroundTrackDegrees = GroundTrackDegrees, VerticalSpeedFpm = VerticalSpeedFpm
    };
    public TargetEstimator ContinueAt(DateTimeOffset now, bool circle)
    {
        var copy = Snapshot(); var last = Latest!;
        var position = SmoothedPosition ?? new(last.Latitude, last.Longitude, last.RawAltitude / .3048);
        if (!circle)
        {
            var seconds = Math.Max(0, (now - last.SourceTime).TotalSeconds);
            var radians = (GroundTrackDegrees ?? last.Heading) * Math.PI / 180;
            position = FormationGeometry.Offset(position, (GroundSpeedKnots ?? 0) * seconds / 3600 * Math.Cos(radians),
                (GroundSpeedKnots ?? 0) * seconds / 3600 * Math.Sin(radians));
        }
        // Retain the last altitude rather than inventing an ongoing descent to the ground.
        copy.Latest = last with { Latitude = position.Latitude, Longitude = position.Longitude, RawAltitude = position.AltitudeFeet * .3048, SourceTime = now,
            ReportedGroundSpeedKnots = null };
        copy.SmoothedPosition = position; copy.VerticalSpeedFpm = 0;
        return copy;
    }
}
