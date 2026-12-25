using System.Security.Cryptography;
using System.Text.Json;

namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private readonly RelayClient relay = new();
    private readonly RelayTracks relayTracks = new();
    private readonly PilotDisplayCache pilotDisplay = new();
    private readonly Dictionary<string, RelayMember> members = [];
    private RelayOptions networkOptions = new();
    private readonly string networkPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EscortPlane2024", "network.json");
    private readonly TextBox relayServer = new() { Width = 315, PlaceholderText = "https://wingman.rogiermaas.nl" };
    private readonly TextBox relayRoom = new() { Width = 210, MaxLength = 20, CharacterCasing = CharacterCasing.Upper, PlaceholderText = "Paste code to join" };
    private readonly Button applyName = Button("OK");
    private readonly Label runtimeStatus = Label();
    private readonly TextBox pilotName = new() { Width = 180, MaxLength = 64 };
    private readonly ToggleSwitch followable = new() { Checked = true, AccessibleName = "Followable" }, followPilot = new() { AccessibleName = "Follow user", AutoCheck = false };
    private readonly CheckBox automaticUpdates = Check("Install updates automatically", true);
    private readonly ToggleSwitch resumeTelemetry = new() { AccessibleName = "Resume when telemetry returns" };
    private DateTimeOffset nextLeadReacquire;
    private readonly Label followersLabel = Label(), relayStatus = Label(), updateStatus = Label();
    private readonly StableTrafficListView pilots = new() { View = View.Details, Dock = DockStyle.Fill, FullRowSelect = true, MultiSelect = false, HideSelection = false, ShowItemToolTips = true };
    private string relayLead = "", confirmedLead = "";
    private bool confirmedShare, sendingUnavailable;
    private long sequence;
    private DateTimeOffset nextPublish, lastPublished, nextUpdateCheck;
    private bool networkLoaded, updateBusy, updateLaunched;
    private string? relayError;
    private string? updateDirectory;
    private UpdateResume? resumeAfterUpdate;
    private readonly Button collapseWindow = Button("Collapse");
    private readonly Label compactStatus = Label(), compactSpacing = Label();
    private bool compactMode;
    private Size expandedSize;
    private readonly Panel compactPanel = new() { Dock = DockStyle.Fill, Visible = false, Padding = new(6) };

    private void InitializeFormationScreen(TableLayoutPanel layout)
    {
        // The old discovery pages are retained only as optional diagnostics. Normal operation is one screen.
        layout.Controls.Remove(pages); feed.Visible = false; engage.Visible = false; stop.Visible = false;
        BuildFormationLayout(layout);
        wantTraffic = false; sim.ScanPositions = false;
        try
        {
            var savedNetwork = UserPreferences.Get("Network") ?? (!Program.DemoMode && File.Exists(networkPath) ? File.ReadAllText(networkPath) : null);
            if (savedNetwork != null) networkOptions = JsonSerializer.Deserialize<RelayOptions>(savedNetwork, RelayClient.Json) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException) { log.Write("network_settings_error", new { ex.Message }); }
        if (!Guid.TryParseExact(networkOptions.Id, "N", out _) || networkOptions.Token.Length < 32)
            networkOptions = networkOptions with { Id = Guid.NewGuid().ToString("N"), Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)) };
        relayServer.Text = networkOptions.Server; relayRoom.Text = networkOptions.Room; pilotName.Text = networkOptions.Name;
        followable.Checked = networkOptions.Share; automaticUpdates.Checked = networkOptions.AutomaticUpdates;
        relayLead = ""; networkOptions = networkOptions with { Room = "PUBLIC", Lead="" }; relayRoom.Text = "PUBLIC";
        pilotName.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await ApplyPilotName(); } };
        applyName.Click += async (_, _) => await ApplyPilotName();
        pilotName.TextChanged += (_, _) => applyName.Enabled = !applyingPilotName && pilotName.Text.Trim() != networkOptions.Name && !string.IsNullOrWhiteSpace(pilotName.Text);
        followable.CheckedChanged += (_, _) =>
        {
            relay.ShareOnReconnect(followable.Checked);
            if (relay.Connected) relay.Send(new { type = "configure", share = followable.Checked, lead = confirmedLead });
            SaveNetworkSettings(); RefreshVisualState();
        };
        automaticUpdates.CheckedChanged += (_, _) => SaveNetworkSettings();
        followPilot.Click += (_, _) => ToggleFollow();
        pilots.SelectedIndexChanged += (_, _) => { RefreshVisualState(); RefreshFormationPosition(DateTimeOffset.UtcNow); };
        applyName.Enabled = false; networkLoaded = true; SaveNetworkSettings();
    }
    private bool applyingPilotName;
    private async Task ApplyPilotName()
    {
        if (closing || applyingPilotName || pilotName.Text.Trim() == networkOptions.Name) return;
        if (string.IsNullOrWhiteSpace(pilotName.Text)) { pilotName.Text = networkOptions.Name; return; }
        if (System.Text.Encoding.UTF8.GetByteCount(pilotName.Text.Trim()) > 64) { MessageBox.Show(this, language switch
            {
                "nl" => "Kies een kortere pilootnaam (maximaal 64 bytes in UTF-8).",
                "de" => "Wähle einen kürzeren Pilotennamen (höchstens 64 UTF-8-Bytes).",
                "fr" => "Choisissez un nom de pilote plus court (64 octets UTF-8 maximum).",
                _ => "Please use a shorter pilot name (64 UTF-8 bytes maximum)."
            }, "WingMan"); return; }
        applyingPilotName = true; applyName.Enabled = false;
        try
        {
            StopRelayFollowing(); await relay.StopAsync(); ResetGround(); pilotDisplay.Clear(); members.Clear(); relayTracks.Clear();
            networkOptions = networkOptions with { Name = pilotName.Text.Trim() }; SaveNetworkSettings();
            if (!closing && !Program.DemoMode) ConnectRelay(false);
            RefreshUi();
        }
        finally { applyingPilotName = false; applyName.Enabled = pilotName.Text.Trim() != networkOptions.Name; }
    }
    private void ToggleFollow()
    {
        if (sim.Follower.Active || sim.Follower.WaitingForTelemetry || followSelectedAt != null || resumeAfterUpdate != null) StopRelayFollowing();
        else FollowSelectedNearbyAircraft();
        RefreshUi();
    }
    private void SaveNetworkSettings()
    {
        if (!networkLoaded) return;
        networkOptions = networkOptions with { Server = relayServer.Text.Trim(), Room = "PUBLIC", Share = followable.Checked, Lead = "", AutomaticUpdates = automaticUpdates.Checked };
        try { UserPreferences.Put("Network", JsonSerializer.Serialize(networkOptions, RelayClient.Json)); }
        catch (IOException ex) { log.Write("network_settings_error", new { ex.Message }); }
    }
    private void ConnectRelay(bool create)
    {
        try
        {
            relayError = null; SaveNetworkSettings(); if (networkOptions.Name.Length == 0 || System.Text.Encoding.UTF8.GetByteCount(networkOptions.Name) > 64) throw new ArgumentException("Enter a pilot name of up to 64 UTF-8 bytes.");
            relay.Start(networkOptions with { Room = "PUBLIC" }, false); networkOptions = networkOptions with { Reconnect = true }; SaveNetworkSettings(); nextUpdateCheck = default;
        }
        catch (Exception ex) { relayStatus.Text = ex.Message; MessageBox.Show(this, ex.Message, language switch { "nl"=>"WingMan-verbinding", "de"=>"WingMan-Verbindung", "fr"=>"Connexion WingMan", _=>"WingMan connection" }); }
    }
    private void StartSavedRelay()
    {
        resumeAfterUpdate = UpdateResume.Consume();
        if (networkOptions.Name.Length > 0 && networkOptions.Server.Length > 0) ConnectRelay(false);
    }
    private void BeginRelayFollow(string id, UpdateResume? restart = null)
    {
        if (id == networkOptions.Id || !relay.Connected || !members.TryGetValue(id, out var m) || !m.Share || !m.Online) return;
        // A position may have disappeared since the last list refresh.
        // An update handoff has its own waiting and identity checks.
        if (restart == null && (relayTracks.Get(id) is not { } track ||
            (DateTimeOffset.UtcNow - track.At).TotalSeconds is < -.25 or > 2)) return;
        preparation.Reset(); preparing=null; mcpWasOpen=false; mcpConfirmedUntil=default;
        pinnedPilot = m.PilotId; selectedKey = "relay:"+id;
        resumeAfterUpdate = restart;
        sim.Follower.Stop("Preparing formation follow"); relayLead = id; confirmedLead = "";
        sim.SelectTarget(m.Name, RelayTracks.Contact(id).TrackingId, true); sim.Focus.FastTelemetry = true; sim.Focus.TrustedGroundStatus = true;
        sim.Follower.Settings = Settings(); followSelectedAt = DateTimeOffset.UtcNow;
        relay.Send(new { type = "configure", share = followable.Checked, lead = id }); SaveNetworkSettings(); SaveSettings();
    }
    private void ClearRelayLead()
    {
        if (relayLead.Length == 0 && confirmedLead.Length == 0) return;
        relayLead = ""; confirmedLead = "";
        if (relay.Connected) relay.Send(new { type = "configure", share = followable.Checked, lead = "" });
        SaveNetworkSettings();
    }
    private void StopRelayFollowing()
    {
        stoppedAction = null; preparation.Reset(); pinnedPilot=null;
        followSelectedAt = null; resumeAfterUpdate = null; sim.Follower.Stop("Following stopped"); ClearRelayLead(); pilots.Focus();
    }
    private void SuspendRelayLead(string reason, bool subscriptionLost)
    {
        if (sim.Focus.TargetId != RelayTracks.Contact(relayLead).TrackingId) return;
        if (!sim.Follower.WaitingForTelemetry) sim.Follower.TelemetryLost(reason);
        if (sim.Follower.WaitingForTelemetry && reason!="Lead stopped sharing") sim.Focus.InterruptRelay();
        else sim.Focus.ResetMotion();
        if (!sim.Follower.ResumeWhenTelemetryReturns && resumeAfterUpdate == null) followSelectedAt = null;
        if (subscriptionLost) { confirmedLead = ""; nextLeadReacquire = default; }
        nextNearbyUi = default;
    }

    private void DrainRelay()
    {
        relay.Drain((message, received) =>
        {
            var type = message.GetProperty("type").GetString();
            switch (type)
            {
                case "welcome":
                    groundEnabled=message.TryGetProperty("groundSync",out var sync) && sync.ValueKind==JsonValueKind.True;
                    groundDeltas=message.TryGetProperty("groundDeltas",out var deltas) && deltas.ValueKind==JsonValueKind.True;
                    supportsApronTrace=message.TryGetProperty("apronDiagnostics",out var tracing) && tracing.ValueKind==JsonValueKind.True;
                    apronTrace.Clear();
                    if (!groundEnabled) ResetGround();
                    ResetGroundPublish();
                    reportKey=message.TryGetProperty("reportKey",out var token)?token.GetString():null;
                    supportsParts=message.TryGetProperty("diagnosticParts",out var parts) && parts.ValueKind==JsonValueKind.True;
                    if (message.TryGetProperty("pilotId",out var pilotId) && pilotId.GetString() is string me && Guid.TryParseExact(me,"N",out _))
                        UserPreferences.Put("PilotId",me);
                    followerRanges.Clear();
                    relayError = null; sendingUnavailable = false; relayTracks.Clear(); members.Clear(); sequence = 0; lastPublished = default; confirmedLead = ""; confirmedShare = networkOptions.Share;
                    relayRoom.Text = relay.Room; SaveNetworkSettings(); break;
                case "configured":
                    var previousLead = confirmedLead;
                    confirmedLead = message.GetProperty("lead").GetString() ?? "";
                    confirmedShare = message.GetProperty("share").GetBoolean();
                    if (confirmedLead.Length > 0) relayError = null;
                    if (relayLead.Length > 0 && previousLead == relayLead && confirmedLead.Length == 0
                        && sim.Follower.ResumeWhenTelemetryReturns)
                        SuspendRelayLead("Lead subscription interrupted", subscriptionLost: true);
                    break;
                case "roster":
                    var previousMembers=members.Values.ToArray();
                    members.Clear(); foreach (var m in message.GetProperty("members").Deserialize<RelayMember[]>(RelayClient.Json) ?? []) members[m.Id] = m;
                    pilotDisplay.Roster(previousMembers,members,received);
                    foreach (var old in previousMembers)
                        if (members.TryGetValue(old.Id,out var next) && old.PilotId!=next.PilotId) relayTracks.Remove(old.Id);
                    nextNearbyUi=default;
                    if (pinnedPilot!=null && members.TryGetValue(relayLead,out var returned) && returned.PilotId!=pinnedPilot)
                    { StopRelayFollowing(); Notice("Lead","Identity changed. Choose a lead again."); }
                    foreach (var track in relayTracks.All.ToArray()) if (!members.TryGetValue(track.Id, out var m) || !m.Online || !m.Share) relayTracks.Remove(track.Id);
                    if (relayLead.Length > 0 && (!members.TryGetValue(relayLead, out var lead) || !lead.Online || !lead.Share))
                    {
                        if (devMode) devReport.NoteInterruption(lead is { Online: true } ? FlightObservation.SharingOff : FlightObservation.LeadOffline);
                        if (lead is { Online: true, Share: false } && !sim.Follower.ResumeWhenTelemetryReturns && resumeAfterUpdate == null)
                        { sim.Follower.Stop("Lead stopped sharing"); followSelectedAt = null; sim.Focus.ResetMotion(); confirmedLead = ""; }
                        else SuspendRelayLead(lead is { Online: true, Share: false } ? "Lead stopped sharing" : "Lead disconnected", subscriptionLost: true);
                    }
                    break;
                case "follower_ranges":
                    followerRanges.Clear();
                    foreach(var range in message.GetProperty("ranges").EnumerateArray())
                        if(range.GetProperty("id").GetString() is string peer && range.GetProperty("distanceNm").TryGetDouble(out var distance) && distance>=0)
                            followerRanges[peer]=(distance,received);
                    break;
                case "ground":
                    ReceiveGround(message,received);
                    break;
                case "telemetry":
                    var id = message.GetProperty("id").GetString()!; if (id == networkOptions.Id || !relay.ClockReady) break;
                    if (members.GetValueOrDefault(id) is not {Share:true,Online:true} sender) break;
                    var t = message.GetProperty("telemetry").Deserialize<RelayTelemetry>(RelayClient.Json); if (t == null) break;
                    if (t.Paused || t.SimRate != 1)
                    {
                        relayTracks.Remove(id); pilotDisplay.Forget(id); nextNearbyUi=default;
                        if (id == relayLead && sim.Focus.Latest != null)
                        {
                            if (devMode) devReport.NoteInterruption(FlightObservation.LeadPausedOrAccelerated);
                            if (sim.Follower.ResumeWhenTelemetryReturns) sim.Follower.TelemetryLost("Lead is paused or not at 1x simulation speed");
                            else sim.Follower.Stop("Lead is paused or not at 1x simulation speed");
                            sim.Focus.ResetMotion();
                        }
                        break;
                    }
                    var at = DateTimeOffset.FromUnixTimeMilliseconds((long)(message.GetProperty("serverTimeMs").GetInt64() - relay.ServerOffsetMs));
                    if (!relayTracks.Accept(id, message.GetProperty("name").GetString()!, t, at, DateTimeOffset.UtcNow)) break;
                    pilotDisplay.Remember(sender,t,at);
                    if (nearbyRows.GetValueOrDefault("relay:"+id) is { Cached:true } or { AppOnly:true }) nextNearbyUi=default;
                    if (id == relayLead && confirmedLead == id)
                    {
                        if (sim.Focus.TargetId != RelayTracks.Contact(id).TrackingId) { sim.SelectTarget(members.GetValueOrDefault(id)?.Name ?? id, RelayTracks.Contact(id).TrackingId, true); sim.Focus.FastTelemetry = true; sim.Focus.TrustedGroundStatus = true; }
                        var issue = sim.Focus.Observe(new(RelayTracks.Contact(id).TrackingId, sim.Focus.Name, t.Model, t.Latitude, t.Longitude, t.AltitudeFeet * .3048, t.HeadingDegrees, t.OnGround, at, received)
                            { AboveGroundFeet = t.AboveGroundFeet, ThrottlePercent = t.ThrottlePercent, ReportedGroundSpeedKnots = t.GroundSpeedKnots });
                        if (devMode && issue != null) devReport.NoteInterruption(FlightObservation.PositionRejected);
                    }
                    break;
                case "unavailable":
                    var missing = message.GetProperty("id").GetString()!; relayTracks.Remove(missing);
                    if (message.TryGetProperty("withdraw",out var withdrawal) && withdrawal.ValueKind==JsonValueKind.True)
                        pilotDisplay.Forget(missing);
                    nextNearbyUi=default;
                    if (missing == relayLead)
                    {
                        if (devMode) devReport.NoteInterruption(FlightObservation.LeadUnavailable);
                        SuspendRelayLead("Lead telemetry unavailable", subscriptionLost: false);
                    }
                    break;
                case "disconnected":
                    ResetGroundPublish();
                    pilotDisplay.Roster(members.Values,new Dictionary<string,RelayMember>(),received);
                    nextNearbyUi=default;
                    log.Write("relay_interrupted",new { reason=message.GetProperty("reason").GetString() });
                    if (devMode && relayLead.Length > 0) devReport.NoteInterruption(FlightObservation.RelayDisconnected);
                    reportKey=null; supportsParts=false; followerRanges.Clear();
                    relayTracks.Clear(); members.Clear(); confirmedLead = ""; confirmedShare = false;
                    if (relayLead.Length > 0) SuspendRelayLead("WingMan connection lost", subscriptionLost: true);
                    break;
                case "error":
                    var error = message.GetProperty("message").GetString()!; log.Write("relay_error", new { error });
                    relayError = error;
                    if ((followSelectedAt != null || sim.Follower.WaitingForTelemetry)
                        && error.StartsWith("Cannot form a follow loop", StringComparison.Ordinal))
                    { followSelectedAt = null; resumeAfterUpdate = null; sim.Follower.Stop(error); confirmedLead = ""; }
                    break;
            }
        });
    }
    private void TickRelay(DateTimeOffset now)
    {
        sim.ShareTelemetry = relay.Connected;
        if (relay.Connected && now >= nextPublish)
        {
                bool sharing=followable.Checked && confirmedShare;
                nextPublish = now.AddMilliseconds(sharing ? 100 : 500);
            if (sim.Connected && sim.Own is { } ownData && sim.Flight is { } flight && now - ownData.ReceivedAt < TimeSpan.FromSeconds(2)
                && now - flight.ReceivedAt < TimeSpan.FromSeconds(2) && !sim.Paused && flight.SimRate is 1 or 2 or 4 && ownData.Position.IsValid)
            {
                // Discovery needs our current position even during manual catch-up.
                // Withdraw the public track first. Observer packets never reach other pilots.
                var accelerated=flight.SimRate!=1;
                if(accelerated&&!sendingUnavailable)relay.Send(new {type="unavailable",withdraw=true});
                sendingUnavailable = accelerated;
                if (ownData.ReceivedAt > lastPublished)
                {
                    var telemetry = new RelayTelemetry(++sequence, ownData.ReceivedAt.ToUnixTimeMilliseconds(), Math.Max(0, (now - ownData.ReceivedAt).TotalMilliseconds),
                        ownData.Position.Latitude, ownData.Position.Longitude, ownData.Position.AltitudeFeet, ownData.GroundSpeedKnots,
                        FormationGeometry.Normalize(ownData.TrueTrack), FormationGeometry.Normalize(flight.TrueHeading), ownData.VerticalSpeedFpm,
                        LimitUtf8(AircraftIdentification.SharedTitle(sim.OwnTitle, sim.Pmdg737Identified), 160), false, flight.OnGround != 0, flight.SimRate,
                        LimitUtf8(sim.OwnDetails[0] ?? "", 160), LimitUtf8(sim.OwnDetails[1] ?? "", 160), LimitUtf8(sim.OwnDetails[2] ?? "", 160), LimitUtf8(sim.OwnDetails[3] ?? "", 160))
                        { AboveGroundFeet = double.IsFinite(flight.AboveGround) ? flight.AboveGround : null, ThrottlePercent = flight.ThrottlePercent,
                            Exterior=sharing && !accelerated ? sim.Exterior(now) : null,
                            LightPanel=sharing && !accelerated ? sim.PanelSnapshot(now) : 0 };
                    if (telemetry.Valid && relay.Publish(telemetry,sharing && !accelerated))
                    {
                        lastPublished = ownData.ReceivedAt;
                        groundSample = sharing && !accelerated ? telemetry : null;
                    }
                }
            }
            else if (!sendingUnavailable) sendingUnavailable=relay.Send(new { type = "unavailable", withdraw=sim.Paused || !sim.Connected || sim.Flight is {SimRate:not 1} });
        }
        if ((sim.Follower.Active || sim.Follower.WaitingForTelemetry || followSelectedAt != null) && relay.Connected && confirmedLead != relayLead && relayLead.Length > 0
            && members.TryGetValue(relayLead, out var returningLead) && returningLead.Online && returningLead.Share && now >= nextLeadReacquire)
        {
            nextLeadReacquire = now.AddMilliseconds(500);
            relay.Send(new { type = "configure", share = followable.Checked, lead = relayLead });
        }
        if (!sim.Follower.Active && !sim.Follower.WaitingForTelemetry && confirmedLead.Length > 0 && followSelectedAt == null)
        { confirmedLead = ""; relay.Send(new { type = "configure", share = followable.Checked, lead = "" }); }
        if (resumeAfterUpdate is { } resume && followSelectedAt == null)
        {
            if (now >= resume.Expires) { resumeAfterUpdate = null; sim.Follower.Stop("Previous lead did not become available after the update"); }
            else if (relay.Connected && sim.Connected && sim.OwnTitle == resume.Aircraft
                && networkOptions.Server == resume.Server && relay.Room == resume.Room
                && members.TryGetValue(resume.Lead, out var lead) && lead.Online && lead.Share
                && (resume.PilotId==null || resume.PilotId==lead.PilotId))
                BeginRelayFollow(resume.Lead, resume);
        }
        if (offer!=null && installAt!=null && now>=installAt) InstallOffered();
        if (now >= nextUpdateCheck && !updateBusy && !updateLaunched && offer==null && networkOptions.Server.Length > 0)
        { nextUpdateCheck = now.AddMinutes(5); _ = CheckForUpdates(false); }
    }
    private void RefreshFormationScreen()
    {
        if (!networkLoaded) return; var now = DateTimeOffset.UtcNow;
        var leadName = members.GetValueOrDefault(relayLead)?.Name ?? sim.Focus.Name;
        var circling = sim.Follower.Preview?.Mode == "CIRCLE";
        circleSpeedRow.Visible = circling;
        if (circling && !customCircleIas)
        {
            settingsLoading = true;
            try { circleIas.Value = Math.Clamp(Math.Round((decimal)(sim.Follower.Preview?.Ias ?? (double)minIas.Value + 10), MidpointRounding.AwayFromZero), circleIas.Minimum, circleIas.Maximum); }
            finally { settingsLoading = false; }
        }
        SetText(spacingLabel, circling ? "Radius NM" : "Behind NM");
        lateral.Enabled = !circling;
        vertical.Enabled = !(circling && circleBelow.Checked);
        SetText(lateralReadout, FormatOffset(lateral.Feet, "left", "right", "Centered"));
        SetText(verticalReadout, FormatOffset(vertical.Feet, "below", "above", "Same altitude"));
        SetText(compactStatus, sim.Follower.Active ? (circling ? "Circling " : "Following ") + leadName
            + (sim.Follower.UsingRememberedData ? $" · last data {sim.Follower.RememberedAgeSeconds(now):F0}s ago" : "")
            : resumeAfterUpdate is { } restart ? "Waiting to resume " + (members.GetValueOrDefault(restart.Lead)?.Name ?? "the previous lead")
            : followSelectedAt != null ? "Preparing to follow " + leadName
            : sim.Follower.WaitingForTelemetry ? "Waiting to resume " + leadName : "Following off");
        SetText(compactSpacing, circling
            ? $"Radius {sim.Follower.Preview?.OrbitRadiusNm ?? (double)behind.Value:0.0} NM · " + (circleBelow.Checked ? $"{circleHeight.Value:F0} ft above lead ground" : verticalReadout.Text)
            : $"Behind {behind.Value:0.0} NM · {lateralReadout.Text} · {verticalReadout.Text}");
        compactStatus.ForeColor = sim.Follower.Active ? Color.DarkGreen : Color.DarkSlateGray;
        if (updateLaunched && updateDirectory != null && File.Exists(Path.Combine(updateDirectory, "update-error.txt")))
        {
            updateLaunched = false; nextUpdateCheck = now.AddMinutes(5);
            SetText(updateStatus, "Update failed. WingMan keeps running; Check for updates to retry.");
            ShowUpdateIndicator("Update failed", updateStatus.Text);
            log.Write("update_helper_failed", new { error = File.ReadAllText(Path.Combine(updateDirectory, "update-error.txt")) }); updateDirectory = null;
        }
        SetText(relayStatus, relayError ?? (relay.Connected ? $"Connected · relay RTT {relay.RoundTripMs:F0} ms" : relay.Status));
        relayServer.Enabled = relayRoom.Enabled = !relay.Running;
        var followers = followable.Checked ? members.Values.Where(m => m.Online && m.Lead == networkOptions.Id).Select(m => m.Name).Order().ToArray() : [];
        SetText(followersLabel, followers.Length > 0 ? "Following you: " + string.Join(", ", followers) : "");
        RefreshNearbyAircraft(now); RefreshVisualState();
        RefreshFormationPosition(now);
    }
    private async Task CheckForUpdates(bool manual)
    {
        if (updateBusy || updateLaunched || closing || Program.DemoMode) return;
        if (offer!=null) { if(manual&&!desktopReady)InstallOffered(); return; }
        updateBusy = true;
        ShowUpdateIndicator("Checking updates…", "Checking the WingMan server for updates.");
        try
        {
            SaveNetworkSettings(); var server = RelayClient.ServerUri(networkOptions.Server);
            var update = await ApplicationUpdates.CheckAsync(server);
            if (update!=null && Version.TryParse(update.Manifest.Version,out var published) && published>currentWingMan)
                currentWingMan=published;
            SetText(updateStatus, update == null ? $"No updates found. WingMan {ApplicationUpdates.Version} is up to date." : $"Version {update.Manifest.Version} is available.");
            ShowUpdateIndicator(update == null ? "" : $"Update {update.Manifest.Version}",
                $"{updateStatus.Text} Checked at {DateTime.Now:t}.");
            if(manual && update==null)Notice("Update",updateStatus.Text);
            if (!closing && update!=null && (manual || skippedVersion!=update.Manifest.Version))
            {
                offer=update; installAt=automaticUpdates.Checked && desktopReady ? DateTimeOffset.UtcNow.AddSeconds(60):null;
                if (!desktopReady && manual) InstallOffered();
            }
        }
        catch (Exception ex) { SetText(updateStatus, "Update check: " + ex.Message); ShowUpdateIndicator("Check failed", updateStatus.Text); log.Write("update_error", new { ex.Message }); }
        finally { updateBusy = false; }
    }
    private VerifiedRelease? offer;
    private Version currentWingMan = new(ApplicationUpdates.Version);
    private DateTimeOffset? installAt;
    private string? skippedVersion;
    private void InstallOffered()
    {
        if(offer==null||closing||updateLaunched)return;
        var update=offer; offer=null; installAt=null;
        try {
            SaveSettings(); SaveNetworkSettings(); SaveFlightOptions();
            var resume=new UpdateResume(networkOptions.Server,relay.Room,relayLead,sim.OwnTitle,DateTimeOffset.UtcNow.AddMinutes(10),
                (sim.Follower.Active||sim.Follower.WaitingForTelemetry)&&relayLead.Length>0){PilotId=pinnedPilot};
            updateDirectory=ApplicationUpdates.Launch(update,RelayClient.ServerUri(networkOptions.Server),resume);
            updateLaunched=true; ShowUpdateIndicator("Downloading…","Verified update will restart WingMan when ready.");
        }
        catch(Exception ex){Notice("Update",ex.Message);ShowUpdateIndicator("Update failed",ex.Message);}
    }
    private void ShowUpdateIndicator(string text, string detail)
    {
        SetText(updateIndicator, text); SetText(compactUpdateIndicator, text);
        buttonHelp.SetToolTip(updateIndicator, detail); buttonHelp.SetToolTip(compactUpdateIndicator, detail);
    }

    private static string FormatOffset(int feet, string negative, string positive, string zero) =>
        feet == 0 ? zero : $"{Math.Abs(feet):N0} ft {(feet < 0 ? negative : positive)}";
    private void CaptureUpdateHandoff() => ApplicationUpdates.CaptureHandoff(new(networkOptions.Server, relay.Room, relayLead,
        sim.OwnTitle, DateTimeOffset.UtcNow.AddMinutes(10), (sim.Follower.Active || sim.Follower.WaitingForTelemetry) && relayLead.Length > 0){PilotId=pinnedPilot});
    private static string LimitUtf8(string text, int bytes)
    {
        while (System.Text.Encoding.UTF8.GetByteCount(text) > bytes) text = text[..^1];
        return text;
    }
}
