namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private readonly Button searchMsfs = Button("Scan MSFS");
    private readonly Dictionary<string, NearbyAircraft> nearbyRows = [];
    private DateTimeOffset nextNearbyUi;
    private readonly TrackBar multiplayerFilter = new()
    {
        Minimum = 0, Maximum = 2, Value = 2, TickFrequency = 1, LargeChange = 1,
        AutoSize = false, Size = new(104, 29), AccessibleName = "MSFS multiplayer filter"
    };
    private readonly Label multiplayerFilterText = Label("All MSFS");
    private readonly FormationPositionControl formationPosition = new() { Dock = DockStyle.Fill };

    private void SearchMsfsAircraft()
    {
        // Discovery must not deselect or stop an established WingMan lead.
        wantTraffic = true; sim.ScanPositions = true;
        radius.Value = 100; nextScan = default; nextNameplateRead = default; nextBridgeRetry = default;
        nextNearbyUi = default;
        RefreshUi();
    }

    private void RefreshNearbyAircraft(DateTimeOffset now)
    {
        searchMsfs.Enabled = sim.Connected || Program.DemoMode;
        SetText(searchMsfs, wantTraffic ? "Scan again" : "Scan MSFS");
        if (now < nextNearbyUi) return;
        nextNearbyUi = now.AddSeconds(1);
        var local = wantTraffic ? TrafficContacts.Build(sim.CoherentTraffic.Aircraft, sim.Traffic.Aircraft, sim.Own?.Position) : [];
        var labels = wantTraffic && nameplates.ReadAt is { } readAt && now - readAt < TimeSpan.FromSeconds(5) ? nameplates.Contacts : [];
        var ownPosition = sim.Connected && sim.Own is { } own && now - own.ReceivedAt <= TimeSpan.FromSeconds(2)
            ? own.Position : null;
        var rows = NearbyAircraft.Build(members.Values, relayTracks, local, labels, ownPosition,
            now, networkOptions.Id, relayLead, relay.Connected, sim.Connected,pilotDisplay);
        if (relayLead.Length > 0 && (sim.Follower.WaitingForTelemetry || sim.Follower.UsingRememberedData || followSelectedAt != null)
            && !rows.Any(row => row.RelayId == relayLead))
        {
            var key = "relay:" + relayLead;
            var previous = nearbyRows.GetValueOrDefault(key);
            rows = [.. rows, new(key, sim.Focus.Name, previous?.Model ?? "", "—", "WingMan · Waiting", true, false,
                relayLead, null, "Waiting for telemetry from the same WingMan pilot")];
        }
        if (Program.DemoMode && rows.Count == 0)
            rows = [new("demo:relay", "WingMan pilot (demo)", "Boeing 787-10", "0.33 NM", "WingMan · Live", true, true, null, null, "Offline interface preview"),
                new("demo:app", "Mistral", "", "", "WingMan · In app", true, false, null, null, "Offline interface preview") { AppOnly = true },
                new("demo:local", "ID S421 (demo)", "Airbus A321", "2.30 NM", "MSFS · Live", false, true, null, null, "Offline interface preview"),
                new("demo:label", "Visible pilot (demo)", "Airbus A320", "5.2 km", "MSFS · Name only", false, false, null, null, "Offline interface preview")];
        rows = rows.Where(aircraft => aircraft.VisibleWithMsfsFilter(multiplayerFilter.Value)).ToArray();
        nearbyRows.Clear(); foreach (var row in rows) nearbyRows[row.Key] = row;
        pilots.BeginUpdate();
        try
        {
            foreach (ListViewItem row in pilots.Items.Cast<ListViewItem>().ToArray())
                if (!nearbyRows.ContainsKey((string)row.Tag!)) pilots.Items.Remove(row);
            foreach (var aircraft in rows)
            {
                var row = pilots.Items.Cast<ListViewItem>().FirstOrDefault(r => (string)r.Tag! == aircraft.Key);
                if (row == null) { row = new ListViewItem(["", "", "", ""]) { Tag = aircraft.Key }; pilots.Items.Add(row); }
                StableTrafficListView.SetText(row, 0, aircraft.Name); StableTrafficListView.SetText(row, 1, aircraft.Model);
                StableTrafficListView.SetText(row, 2, aircraft.Distance); StableTrafficListView.SetText(row, 3, aircraft.Status);
                if (row.BackColor != aircraft.RowColor) row.BackColor = aircraft.RowColor;
                var textColor = aircraft.CanFollow ? Color.FromArgb(34, 54, 75) : Color.DimGray;
                if (row.ForeColor != textColor) row.ForeColor = textColor;
                row.ToolTipText = aircraft.Detail;
            }
            pilots.SortIfNeeded();
        }
        finally { pilots.EndUpdate(); }
    }

    private void RefreshFormationPosition(DateTimeOffset now)
    {
        var selected = SelectedNearbyAircraft;
        if (Program.DemoMode && selected != null)
        {
            var demoLead = new Position(50, 5, 8500);
            var separation = selected.WingMan ? 4 : 2.3;
            var demoOwn = FormationGeometry.Offset(demoLead, -.8 * separation, -.6 * separation, -500);
            formationPosition.UpdatePosition(selected.Name, demoOwn, selected.CanFollow ? demoLead : null, selected.CanFollow ? 50 : null);
            return;
        }
        var focus = sim.Focus;
        var selectedIsFocus = selected == null || (selected.RelayId is { } id && id == relayLead)
            || (selected.LocalId is { } localId && localId.TrackingId == focus.TargetId);
        var freshFocus = selectedIsFocus && focus.Latest is { } sample && focus.LastIssue == null
            && (now - sample.SourceTime).TotalSeconds is >= -1 and <= 2;
        var lead = freshFocus ? focus.SmoothedPosition ?? new(focus.Latest!.Latitude, focus.Latest.Longitude, focus.Latest.RawAltitude / .3048)
            : selected?.Position;
        var ownData = sim.Own is { } sampleOwn && now - sampleOwn.ReceivedAt <= TimeSpan.FromSeconds(2) ? sampleOwn : null;
        double? course = ownData is { GroundSpeedKnots: > 3 } ? ownData.TrueTrack : null;
        formationPosition.UpdatePosition(selected?.Name ?? (focus.Latest != null || sim.Follower.WaitingForTelemetry ? focus.Name : ""),
            ownData?.Position, lead, course);
    }

    private NearbyAircraft? SelectedNearbyAircraft => pilots.SelectedItems.Count == 1
        ? nearbyRows.GetValueOrDefault((string)pilots.SelectedItems[0].Tag!) : null;

    private void FollowSelectedNearbyAircraft()
    {
        var selected = SelectedNearbyAircraft;
        if (selected?.CanFollow != true) return;
        if (selected.RelayId is { } lead) BeginRelayFollow(lead);
        else if (selected.LocalId is { } id)
        {
            // Resolve by stable source+ID, never by a row index or an ambiguous name.
            contactCatalog = TrafficContacts.Build(sim.CoherentTraffic.Aircraft, sim.Traffic.Aircraft, sim.Own?.Position);
            ChooseContact(id);
        }
    }
}
