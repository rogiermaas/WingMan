namespace EscortPlane2024;

internal sealed record NearbyAircraft(string Key, string Name, string Model, string Distance, string Status,
    bool WingMan, bool CanFollow, string? RelayId, ContactId? LocalId, string Detail)
{
    public Color RowColor => WingMan ? Color.FromArgb(230, 245, 234) : Color.FromArgb(239, 241, 244);
    public bool AppOnly { get; init; }
    public bool Cached { get; init; }
    public Position? LastPosition { get; init; }
    public Position? Position { get; init; }
    public double? Track { get; init; }
    public bool VisibleWithMsfsFilter(int filter) => WingMan || filter == 2 || filter == 1 && CanFollow;

    public static IReadOnlyList<NearbyAircraft> Build(IEnumerable<RelayMember> members, RelayTracks tracks,
        IEnumerable<TrafficContact> local, IEnumerable<NameplateContact> nameplates, Position? own,
        DateTimeOffset now, string ownId, string selectedRelay, bool relayConnected, bool simConnected,
        PilotDisplayCache? display=null)
    {
        var rows = new List<NearbyAircraft>();
        string Distance(Position? position) => own != null && position != null ? $"{own.DistanceNm(position):F2} NM" : "—";
        bool InRange(Position? position) => position == null || own == null || own.DistanceNm(position) <= 100;
        var online=members.Where(m=>m.Online);
        foreach (var member in online.Concat(display?.Offline(now) ?? []).Where(m => m.Id != ownId))
        {
            // A name on the roster is independent of permission to share a flight.
            // Keep the row key when telemetry starts, stops or goes out of range.
            var key = "relay:" + member.Id;
            bool present=relayConnected && member.Online;
            if (present && member.Share && tracks.Get(member.Id) is { } track && (now - track.At).TotalSeconds is >= -.25 and <= 2)
            {
                var t = track.Telemetry;
                var position = new Position(t.Latitude, t.Longitude, t.AltitudeFeet);
                if (member.Id == selectedRelay || InRange(position))
                {
                    rows.Add(new(key, member.Name, t.Model, Distance(position), "WingMan · Live",
                        true, simConnected && own != null, member.Id, null,
                        $"WingMan telemetry\nType/model: {t.AircraftType} {t.AircraftModel}\nRegistration: {t.Registration}\nLivery: {t.Livery}")
                        { Position = position, Track = t.OnGround && t.GroundSpeedKnots<=45 ? t.HeadingDegrees : t.GroundSpeedKnots > 3 ? t.GroundTrackDegrees : null });
                    continue;
                }
            }
            else if (member.Share && display?.Last(member.Id) is {} prior && prior.Pilot.PilotId==member.PilotId &&
                now-prior.At<display.Retention(member.Id) && (member.Id==selectedRelay || InRange(prior.Point)))
            {
                var estimate=prior.Estimate(now);
                var point=estimate??prior.Point;
                string state=estimate!=null ? "Estimated" : display.Retention(member.Id)>PilotDisplayCache.Lifetime ? "Parked · held" : "Last known";
                rows.Add(new(key,member.Name,prior.Data.Model,Distance(point),state,true,false,member.Id,null,
                    "Last known position. Waiting for new data.") {Cached=true,LastPosition=point});
                continue;
            }
            if (!present)
            {
                if (!member.Online || member.Id==selectedRelay)
                    rows.Add(new(key,member.Name,"","","Waiting for data",true,false,member.Id,null,"Waiting for WingMan") {Cached=true});
                continue;
            }
            rows.Add(new(key, member.Name, "", "", "WingMan · In app", true, false, member.Id, null,
                "Connected to WingMan. No live position available.") { AppOnly = true });
        }
        foreach (var contact in local.Where(c => !c.Id.Relay && InRange(c.Position)))
        {
            var fresh = simConnected && contact.Fresh(now);
            rows.Add(new("local:" + contact.Id, string.IsNullOrWhiteSpace(contact.Name) ? "ID " + contact.Id : contact.Name,
                contact.Model, Distance(contact.Position), fresh ? "MSFS · Live" : contact.Position == null ? "MSFS · No position" : "MSFS · Stale",
                false, fresh, null, contact.Id, $"MSFS ID: {contact.Id}\n{contact.Detail}\nMSFS does not reliably identify multiplayer versus AI traffic.")
                { Position = fresh ? contact.Position : null });
        }
        // Labels supply names and displayed distances, never a followable position.
        // Suppressing a duplicate label does not merge IDs or assign a WingMan identity.
        var names = rows.Select(r => r.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var label in nameplates.Where(n => !string.IsNullOrWhiteSpace(n.Name)).OrderBy(n => n.LabelId))
        {
            if (!names.Add(label.Name.Trim())) continue;
            rows.Add(new("name:" + label.Name.Trim().ToUpperInvariant(), label.Name, label.Model,
                string.IsNullOrWhiteSpace(label.Distance) ? "—" : label.Distance, "MSFS · Name only", false, false, null, null,
                "Visible multiplayer label only. MSFS has not provided a geographic position or aircraft ID, so it cannot be followed yet."));
        }
        return rows;
    }
}
