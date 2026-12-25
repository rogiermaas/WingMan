using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;

namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private readonly Dictionary<string, (double Distance, DateTimeOffset Time)> followerRanges = [];
    private readonly FlightReview review = new();
    private readonly DevReport devReport = new();
    private bool supportsParts, clearingParts;
    private Task discardParts = Task.CompletedTask;
    private void StartSharing()
    {
        if (!devMode || Program.DemoMode || clearingParts || devReport.Stream != null) return;
        // The legacy Dev preference is never consent to a network upload.
        devReport.Stream = new DiagnosticStream(Path.Combine(UserPreferences.DataRoot, "diagnostic-parts"));
    }
    private async Task StopSharing()
    {
        var stream = devReport.Stream;
        if (stream == null) return;
        devReport.Stream = null;
        apronTrace.Clear();
        clearingParts = true;
        try { await stream.FinishAsync(discard: true); }
        catch (Exception) { Notice("Dev mode", "Could not remove queued parts. Check local storage."); }
        finally { clearingParts = false; if (devMode && !closing) StartSharing(); }
    }
    private void TickDiagnostics(DateTimeOffset now)
    {
        if (devReport.Stream is not { } stream) return;
        Uri? uri = null;
        if (supportsParts && relay.Connected && !string.IsNullOrEmpty(reportKey))
            try { uri = RelayClient.ServerUri(networkOptions.Server); } catch (ArgumentException) { }
        bool parked = sim.Connected && !Busy && sim.Flight is { OnGround: not 0 } flight &&
            sim.Own is { GroundSpeedKnots: >= 0 and < 1 } own && now - own.ReceivedAt < TimeSpan.FromSeconds(2)
            && now - flight.ReceivedAt < TimeSpan.FromSeconds(2);
        if (stream.Uploading) relay.MonitorUpload();
        var priority = relay.Priority.Evaluate(now, parked, stream.Uploading, relay.Backlogged);
        if (uri != null && stream.Count > 0 && priority != UploadPolicy.Paused) relay.MonitorUpload();
        stream.Tick(now, uri, reportKey, priority);
        Notice("Dev queue", stream.Blocked ? "Storage full or unavailable. New measurements paused. Check Dev mode." :
            stream.Used >= DiagnosticStream.Limit * 3 / 4 ? "Local queue over 75%. Check the relay connection." : "");
    }
    private readonly ModePreparation preparation = new();
    private HashSet<string> favorites = [];
    private string? pinnedPilot, reportKey, selectedKey, preparing;
    private bool finishedClosing, desktopReady, devMode, routeMode, autoSmooth = true, holdLast, assist;
    private int altitudeCeiling = 45000;
    private string appearance = "system";
    private static string UiLanguage(string? code) => code is "nl" or "de" or "fr" ? code : "en";
    private string language = UiLanguage(UserPreferences.Get("Language"));
    private bool showTips = UserPreferences.Get("ShowTips") != "0";
    private WebView2? desktop;
    private DateTimeOffset nextDesktop;
    private bool observeOnly { get => sim.Follower.PilotOnly; set => sim.Follower.SetPilotOnly(value); }
    private bool Busy => sim.Follower.Active || sim.Follower.WaitingForTelemetry || followSelectedAt != null || resumeAfterUpdate != null;
    internal sealed record Options(bool DevAutoSend, bool Route, bool Auto, bool Hold, bool Assist, int Ceiling, string Theme, int Circle);
    private sealed record Profile(decimal Minimum, decimal Maximum, decimal Mach, decimal Vs, bool Override, int Ceiling);
    private Dictionary<string, Profile> profiles = [];
    private string loadedTypeKey = "";
    private string AircraftTypeKey => AircraftSpeedLimits.TypeKey(sim.OwnDetails[1],
        AircraftControls.Identify(sim.OwnTitle,sim.Follower.IsPmdg));
    private string ProfileKey => sim.OwnTitle.Trim().ToUpperInvariant() + "|" + sim.Follower.Adapter;
    private static T? SavedValue<T>(string name)
    {
        try { return UserPreferences.Get(name) is string s ? JsonSerializer.Deserialize<T>(s) : default; }
        catch (JsonException) { return default; }
    }
    private void LoadFlightOptions()
    {
        favorites = SavedValue<HashSet<string>>("Favourites") ?? [];
        profiles = SavedValue<Dictionary<string, Profile>>("AircraftProfiles") ?? [];
        if (SavedValue<Options>("FlightOptions") is not { } o) return;
        devMode = o.DevAutoSend; routeMode = o.Route; autoSmooth = o.Auto; holdLast = o.Hold; assist = o.Assist;
        if (devMode) StartSharing();
        altitudeCeiling = Math.Clamp(o.Ceiling, 1000, 45000); appearance = o.Theme;
        if (!circleBelow.Checked) circleHeight.Value = Math.Clamp(o.Circle, 500, 20000);
    }
    private void SaveFlightOptions()
    {
        UserPreferences.Put("FlightOptions", JsonSerializer.Serialize(new Options(devMode, routeMode, autoSmooth, holdLast, assist,
            altitudeCeiling, appearance, (int)circleHeight.Value)));
        if (sim.OwnTitle.Length == 0 || limitsAircraft != sim.OwnTitle + sim.Follower.Adapter || !Settings().Valid) return;
        var current = new Profile(minIas.Value, maxIas.Value, maxMach.Value, maxVs.Value, overrideMaxSpeed.Checked, altitudeCeiling);
        profiles[ProfileKey] = current;
        if (loadedTypeKey.Length != 0 && loadedTypeKey == AircraftTypeKey)
            profiles[loadedTypeKey] = current;
        UserPreferences.Put("AircraftProfiles", JsonSerializer.Serialize(profiles));
    }
    private void RecallProfile()
    {
        altitudeCeiling = 45000;
        // A new aircraft starts from WingMan defaults, never the previous aircraft's manual limits.
        var defaults = new FormationSettings();
        maxMach.Value = (decimal)defaults.MaxMach;
        maxVs.Value = (decimal)defaults.MaxVs;
        if (!profiles.TryGetValue(loadedTypeKey, out var p)) profiles.TryGetValue(ProfileKey, out p);
        if (p is null) return;
        if (p.Minimum < 40 || p.Maximum > 600 || p.Minimum >= p.Maximum || p.Mach is < .2m or > .95m || p.Vs is < 100 or > 6000) return;
        minIas.Value = p.Minimum; maxIas.Value = p.Maximum; maxMach.Value = p.Mach; maxVs.Value = p.Vs;
        overrideMaxSpeed.Checked = p.Override; altitudeCeiling = Math.Clamp(p.Ceiling, 1000, 45000);
    }
    private (string Reason, string? Target, string Aircraft, DateTimeOffset Until)? stoppedAction;
    private bool mcpWasOpen;
    private DateTimeOffset mcpConfirmedUntil;
    private McpChecklist? CurrentMcp(DateTimeOffset now)
    {
        var follower=sim.Follower;
        var panel=Busy && !observeOnly && !reconnectingToSim && !follower.UsingRememberedData
            ? McpChecklist.Read(sim,follower,now,followSelectedAt!=null && resumeAfterUpdate==null,
                follower.ManualVertical?"vertical":followSelectedAt!=null?preparation.ManualAxis:null)
            : null;
        if (panel==null)
        {
            mcpWasOpen=false; mcpConfirmedUntil=default;
            return null;
        }
        bool needsAttention=panel.Instruction!=null || !panel.Complete &&
            (followSelectedAt!=null || follower.WaitingForVertical || mcpWasOpen && follower.Active &&
                follower.Preview is { } plan && Math.Abs(plan.VerticalErrorFeet)>40);
        if (needsAttention)
        {
            mcpWasOpen=true; mcpConfirmedUntil=default;
            return panel;
        }
        if (mcpWasOpen && panel.Complete) mcpConfirmedUntil=now.AddSeconds(1.6);
        mcpWasOpen=false;
        return panel.Complete && now<mcpConfirmedUntil ? panel : null;
    }
    private void KeepStoppedAction(string? reason, DateTimeOffset now)
    {
        if (!observeOnly && reason != null && PilotAdvice.CockpitStep(reason) != null)
            stoppedAction = (reason, selectedKey, sim.OwnTitle, now.AddSeconds(20));
    }
    private string? CurrentPilotAction(string? reason, DateTimeOffset now)
    {
        if (Busy || observeOnly || !sim.Connected || sim.Paused ||
            stoppedAction is { } old && (now >= old.Until || old.Target != selectedKey || old.Aircraft != sim.OwnTitle))
            stoppedAction = null;
        if (!sim.Connected || sim.Paused || observeOnly || sim.Flight is not { SimRate: 1, StallWarning: false, OnGround: 0 } flight ||
            now - flight.ReceivedAt > TimeSpan.FromSeconds(2)) return null;
        var follower = sim.Follower;
        var read = follower.Readback;
        var fresh = read is { Available: true } && read.ReceivedAt <= now && now - read.ReceivedAt <= TimeSpan.FromSeconds(3);
        if (!Busy)
        {
            if (stoppedAction is not { } stopped) return null;
            reason = stopped.Reason;
        }
        var step = PilotAdvice.CockpitStep(reason, fresh ? read : null, sim.PmdgState);
        if (reason != null && step?.Contains("FCU", StringComparison.Ordinal) == true &&
            (!fresh || sim.AdapterBlock(follower.Settings) is not { } block || !reason.EndsWith(block, StringComparison.Ordinal))) step = null;
        if (!Busy && step == null) stoppedAction = null;
        if (!Busy || step != null) return step;
        if (follower.Active && !follower.UsingRememberedData && follower.Preview != null &&
            follower.DataBlockReason(now) == null && AutopilotReadback.DisplayModes(follower.Readback, true, now).Master == true)
            return sim.BoeingHeadingStep(now);
        return null;
    }
    private bool PrepareCockpit(DateTimeOffset now)
    {
        try
        {
            preparing = preparation.Advance(sim, sim.Follower, now, sim.PrepareMode, out var failed);
            if (failed) { StopRelayFollowing(); KeepStoppedAction(preparing, now); Notice("Cockpit", preparing); }
            return preparing != null;
        }
        catch (Exception ex) when (ex is not SimConnectLinkLostException) { StopRelayFollowing(); Notice("Cockpit", ex.Message); return true; }
    }

    private async Task SaveReportCopy()
    {
        using var save = new SaveFileDialog { FileName = "WingMan-report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json", Filter = (language switch { "nl" => "Diagnoserapport", "fr" => "Rapport de diagnostic", "de" => "Diagnosebericht", _ => "Diagnostic report" }) + "|*.json" };
        if (save.ShowDialog(this) != DialogResult.OK) return;
        try { await File.WriteAllBytesAsync(save.FileName, devReport.Json()); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, language switch { "nl" => "Rapport opslaan mislukt", "fr" => "Échec de l’enregistrement du rapport", "de" => "Bericht konnte nicht gespeichert werden", _ => "Could not save report" }); }
    }

    private async Task CaptureDesktop(string path)
    {
        var web = desktop!.CoreWebView2;
        if (Program.DemoMode && Environment.GetEnvironmentVariable("WINGMAN_TEST_VIEW") is string testView)
        {
            var before = await web.ExecuteScriptAsync("({...viewState(),tips:yes('showTips')})");
            if (testView == "expand") await web.ExecuteScriptAsync("$('more').click();$('showTips').click();$('toggleList').click()");
            if (testView == "compact") await web.ExecuteScriptAsync("$('compact').click()");
            if (testView == "resize")
            {
                foreach (string id in new[] { "fullView", "compact", "narrowView" })
                {
                    await web.ExecuteScriptAsync($"$('{id}').click()");
                    await Task.Delay(350);
                    OnResizeBegin(EventArgs.Empty);
                    Size = new Size(140, 80);
                    OnResizeEnd(EventArgs.Empty);
                    await Task.Delay(400);
                    if (Size != MinimumSize) throw new InvalidOperationException("Window minimum not enforced for " + id);
                    await VerifyViewport("minimum " + id);
                    OnResizeBegin(EventArgs.Empty);
                    Size = MinimumSize + new Size(90, 90);
                    OnResizeEnd(EventArgs.Empty);
                    await Task.Delay(400);
                    await VerifyViewport("larger " + id);
                }
                await web.ExecuteScriptAsync("$('more').click();$('settingsNav').lastElementChild.click()");
            }
            await Task.Delay(500);
            var after = await web.ExecuteScriptAsync("({...viewState(),tips:yes('showTips')})");
            await VerifyViewport(testView);
            log.Write("preview_layout", new { before, after, Left, Top, Width, Height, DeviceDpi, Screen.FromControl(this).DeviceName });
            using var image = File.Create(path);
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
            return;
        }
        foreach (var (suffix, script) in new (string, string)[]{
            ("","document.querySelector('.target-row')?.click();$('behind').value=0.1;saveOptions()"),
            ("-pinned","if(!live.pin)$('pin').click()"),
            ("-presence","if(live.pin)$('pin').click();document.querySelector('[data-key=\"demo:app\"]')?.click()"),
            ("-narrow","document.querySelector('[data-key=\"demo:relay\"]')?.click();$('narrowView').click()"),
            ("-pilots","$('toggleList').click()"),
            ("-narrow-options","$('toggleList').click();$('more').click()"),
            ("-settings","$('more').click();$('fullView').click();document.querySelector('[data-key=\"demo:relay\"]')?.click();$('theme').value='dark';$('theme').onchange();$('more').click();$('height').value=51;$('side').value=-30;$('observeOnly').click()"),
            ("-language","$('language').click()"),
            ("-nl","document.querySelector('[data-lang=nl]').click();$('readHelp').click()"),
            ("-smoothing-nl","$('close').click();$('samplesInfo').click()"),
            ("-de","$('close').click();$('language').click();document.querySelector('[data-lang=de]').click()"),
            ("-fr","$('language').click();document.querySelector('[data-lang=fr]').click();$('help').click()"),
            ("-diagnostics","$('close').click();$('language').click();document.querySelector('[data-lang=en]').click();if(!$('dev').checked)$('dev').click();$('devHelp').click()"),
            ("-analysis","$('close').click();$('review').click()"),
            ("-compact","$('close').click();$('compact').click()"),
            // These packets stay inside the offline screenshot WebView.
            ("-advice","syncDesktop({...live,mode:'observing',why:'No commands sent',options:{...live.options,observeOnly:true},plan:{ias:260,mach:.5,magneticHeading:32,altitudeFeet:12000,verticalSpeedFpm:530}})"),
            ("-advice-panel","$('ap').click();syncDesktop({...live,age:150,plan:{...live.plan,ias:255,magneticHeading:38}});$('suggestions').scrollIntoView()"),
            ("-advice-lost","syncDesktop({...live,plan:null,age:3200,why:'Waiting for fresh lead data'});$('leadAge').scrollIntoView()"),
            ("-cockpit","$('close').click();syncDesktop({...live,mode:'active',why:'',options:{...live.options,observeOnly:false},pilotAction:'Press the heading knob to select HDG SEL.'})")})
        {
            await web.ExecuteScriptAsync(script);
            await Task.Delay(350);
            if (suffix is "-pinned" or "-presence")
            {
                bool pinned = suffix == "-pinned";
                var shown = await web.ExecuteScriptAsync("$('pin').getAttribute('aria-pressed')==='true'");
                if (WindowPinning.IsTopmost(Handle) != pinned || (shown == "true") != pinned)
                    throw new InvalidOperationException("Pin indicator and Windows topmost state disagree");
            }
            await VerifyViewport(suffix);
            var state = await web.ExecuteScriptAsync("JSON.stringify([document.body.className,live?.selectedKey,live?.theme,live?.language,document.documentElement.lang,document.body.scrollWidth,innerWidth])");
            log.Write("preview_result", new { suffix, state, height = vertical.Feet, side = lateral.Feet, observeOnly });
            using var stream = File.Create(Path.Combine(Path.GetDirectoryName(path) ?? ".", Path.GetFileNameWithoutExtension(path) + suffix + ".png"));
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        }
    }

    private async Task VerifyViewport(string view)
    {
        const string visible = """
            (() => {
              const root=document.documentElement;
              const bounds=$('dialog').getBoundingClientRect();
              window.scrollTo(0,100);
              return !scrollY && root.scrollHeight<=innerHeight+1 && root.scrollWidth<=innerWidth+1 &&
                document.querySelector('footer').getBoundingClientRect().bottom<=innerHeight+1 &&
                bounds.top>=-1 && bounds.bottom<=innerHeight+1 &&
                ['traffic','tracking','aircraft'].every(id=>!$(id).offsetHeight||$(id).scrollHeight<=$(id).clientHeight+1);
            })()
            """;
        for (int i = 0; i < 10; i++)
        {
            if (await desktop!.CoreWebView2.ExecuteScriptAsync(visible) == "true") return;
            await Task.Delay(100);
        }
        throw new InvalidOperationException($"Content exceeds the window in {view} at {ClientSize}");
    }

    private static string Page()
    {
        static Stream Asset(string name) => typeof(MainForm).Assembly.GetManifestResourceStream("ui." + name) ?? throw new InvalidDataException(name);
        static string Read(string name) { using var reader = new StreamReader(Asset(name)); return reader.ReadToEnd(); }
        using var buffer = new MemoryStream(); using (var logo = Asset("logo")) logo.CopyTo(buffer);
        return Read("index.html").Replace("../../assets/branding/wingman-48.png", "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray()))
            .Replace("<link rel=\"stylesheet\" href=\"style.css\">", "<style>" + Read("style.css") + "</style>")
            .Replace("<body>", "<body class=\"native\">")
            .Replace("<script src=\"formation.js\"></script>", "<script>" + Read("formation.js") + "</script>")
            .Replace("<script src=\"app.js\"></script>", "<script>" + Read("app.js") + "</script>")
            .Replace("<script src=\"languages.js\"></script>", "<script>" + Read("languages.js") + "</script>")
            .Replace("<script src=\"hints.js\"></script>", "<script>" + Read("hints.js") + "</script>")
            .Replace("<script src=\"layout.js\"></script>", "<script>" + Read("layout.js") + "</script>")
            .Replace("<script src=\"desktop.js\"></script>", "<script>" + Read("desktop.js") + "</script>");
    }
    private async Task OpenDesktop(Control legacy)
    {
        void BasicControls()
        {
            desktopReady = receivedLayout = false; installAt = null;
            MaximumSize = Size.Empty;
            MinimumSize = new(650, 485);
            UpdateStyles();
            if (desktop != null) desktop.Visible = false;
            legacy.Visible = footer.Visible = true;
            // These are not visible or editable on the fallback form.
            assist = routeMode = holdLast = observeOnly = false;
            Notice("Interface", "WebView2 unavailable. Using basic controls.");
        }
        if (Environment.GetEnvironmentVariable("WINGMAN_LEGACY_UI") == "1") { BasicControls(); return; }
        try
        {
            desktop = new WebView2
            {
                Dock = DockStyle.Fill,
                Visible = false,
                AllowExternalDrop = false,
                CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = Path.Combine(UserPreferences.DataRoot, "WebView") }
            };
            Controls.Add(desktop);
            await desktop.EnsureCoreWebView2Async();
            if (closing || IsDisposed) return;
            var web = desktop.CoreWebView2;
            web.Settings.IsNonClientRegionSupportEnabled = true;
            web.Settings.AreHostObjectsAllowed = false; web.Settings.AreDevToolsEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false; web.Settings.IsStatusBarEnabled = false;
            web.Settings.AreBrowserAcceleratorKeysEnabled = false; web.Settings.IsZoomControlEnabled = false;
            web.NewWindowRequested += (_, e) => e.Handled = true;
            bool initial = true;
            web.NavigationStarting += (_, e) =>
            {
                e.Cancel = !initial || e.Uri != "about:blank" && !e.Uri.StartsWith("data:text/html", StringComparison.Ordinal);
                initial = false;
                if (Program.DemoMode) log.Write("preview_navigation", new { e.Cancel, uri = e.Uri[..Math.Min(40, e.Uri.Length)] });
            };
            web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            web.WebMessageReceived += (_, e) =>
            {
                if (closing || e.Source != "about:blank") return;
                try
                {
                    using var data = JsonDocument.Parse(e.WebMessageAsJson); var msg = data.RootElement;
                    var command = msg.GetProperty("action").GetString();
                    if (command == "ready" && !desktopReady)
                    {
                        systemDark = msg.GetProperty("value").ValueKind == JsonValueKind.True;
                        ApplyTitleBarTheme();
                        desktopReady = true;
                        UpdateStyles();
                        legacy.Visible = footer.Visible = compactPanel.Visible = false;
                        StartWindowLayout();
                        desktop.Visible = true; desktop.BringToFront();
                        if (offer != null && automaticUpdates.Checked) installAt = DateTimeOffset.UtcNow.AddSeconds(60);
                        if (!Program.DemoMode && multiplayerFilter.Value != 0) SearchMsfsAircraft();
                        log.Write("desktop_ready", new { Screen.FromControl(this).DeviceName });
                        if (!Program.DemoMode && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINGMAN_TEST_PROFILE")))
                            _ = CheckPmdgSetup();
                    }
                    else if (desktopReady) DesktopAction(command, msg.GetProperty("value"));
                    PushDesktop(DateTimeOffset.UtcNow, true);
                }
                catch (SimConnectLinkLostException ex) { SimulatorLinkLost(ex); }
                catch (Exception ex) { log.Write("desktop_error", new { ex.Message }); Notice("Interface", ex.Message); }
            };
            web.ProcessFailed += (_, e) =>
            {
                if (closing || e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.BrowserProcessExited)) return;
                StopRelayFollowing(); BasicControls(); ClientSize = new(650, 720);
            };
            desktop.NavigateToString(Page());
        }
        catch (Exception ex) { if (!closing) { log.Write("desktop_fallback", new { ex.Message }); BasicControls(); } }
    }

    private void DesktopAction(string? action, JsonElement value)
    {
        if (action == "minimize") { WindowState = FormWindowState.Minimized; return; }
        if (action == "closeWindow") { BeginInvoke(Close); return; }
        if (action == "size") { ReceiveWindowLayout(value); return; }
        if (action == "stop") { StopRelayFollowing(); return; }
        if (action == "read") { unreadMessages = 0; return; }
        if (action == "showTips")
        {
            showTips = value.GetBoolean();
            UserPreferences.Put("ShowTips", showTips ? "1" : "0");
            return;
        }
        if (action == "language")
        {
            language = UiLanguage(value.GetString());
            UserPreferences.Put("Language", language);
            return;
        }
        if (action == "systemDark")
        {
            systemDark = value.GetBoolean();
            ApplyTitleBarTheme();
            return;
        }
        if (action == "theme")
        {
            appearance = value.GetString() switch { "dark" => "dark", "light" => "light", _ => "system" };
            ApplyTitleBarTheme();
            SaveFlightOptions();
            return;
        }
        if (action == "pin") { keepOnTop.Checked = value.GetBoolean(); return; }
        if (Program.DemoMode && action is not ("select" or "settings" or "filter")) return;
        switch (action)
        {
            case "checkGsx": _=CheckGsx(DateTimeOffset.UtcNow,true); break;
            case "groundVisuals":
                groundVisuals = value.GetBoolean();
                UserPreferences.Put("GroundVisuals",groundVisuals ? "1" : "0");
                break;
            case "pmdgSetup": _ = AnswerPmdgSetup(value.GetProperty("id").GetString(),
                value.TryGetProperty("allow", out var allow) && allow.ValueKind == JsonValueKind.True); break;
            case "saveReport": if (devMode && devReport.Count > 0) _ = SaveReportCopy(); break;
            case "name": pilotName.Text = value.GetString() ?? ""; _ = ApplyPilotName(); break;
            case "share": followable.Checked = value.GetBoolean(); break;
            case "select":
                if (!Busy && value.GetString() is string key && nearbyRows.ContainsKey(key)) selectedKey = key;
                break;
            case "favorite":
                if (value.GetString() is string row && nearbyRows.GetValueOrDefault(row)?.RelayId is string id
                    && members.GetValueOrDefault(id)?.PilotId is string stable && Guid.TryParseExact(stable, "N", out _))
                {
                    if (!favorites.Add(stable)) favorites.Remove(stable);
                    UserPreferences.Put("Favourites", JsonSerializer.Serialize(favorites));
                }
                break;
            case "observe":
            case "follow":
                if ((action == "observe") != observeOnly || Busy || selectedKey == null || selectedKey != value.GetString() || !Settings().Valid ||
                   Settings() is { BehindNm: 0, RightNm: 0, AboveNm: 0, CircleBelowFeet: 0 } ||
                   !sim.Connected || sim.Flight?.SimRate != 1 || sim.Paused ||
                   nearbyRows.GetValueOrDefault(selectedKey) is not { CanFollow: true } contact) break;
                preparing = null; stoppedAction = null;
                if (contact.RelayId is string lead) BeginRelayFollow(lead);
                else if (contact.LocalId is { } local)
                {
                    contactCatalog = TrafficContacts.Build(sim.CoherentTraffic.Aircraft, sim.Traffic.Aircraft, sim.Own?.Position);
                    ChooseContact(local);
                }
                break;
            case "settings": ApplyDesktopSettings(value); break;
            case "filter":
                multiplayerFilter.Value = Math.Clamp(value.GetInt32(), 0, 2);
                if (multiplayerFilter.Value != 0 && !Program.DemoMode) SearchMsfsAircraft();
                else if (!Busy || relayLead.Length > 0) { wantTraffic = false; sim.ScanPositions = false; }
                break;
            case "scan": SearchMsfsAircraft(); break;
            case "check": _ = CheckForUpdates(true); break;
            case "skip": skippedVersion = offer?.Manifest.Version; offer = null; installAt = null; ShowUpdateIndicator("", ""); break;
            case "install": InstallOffered(); break;
            case "runtime":
                using (var dialog = new OpenFileDialog { Title = language switch { "nl" => "Kies SimConnect.dll", "de" => "SimConnect.dll auswählen", "fr" => "Sélectionner SimConnect.dll", _ => "Select SimConnect.dll" }, Filter = "SimConnect|SimConnect.dll" })
                    if (dialog.ShowDialog(this) == DialogResult.OK) { UserPreferences.Put("SimConnectManualPath", dialog.FileName); Notice("SimConnect", "Runtime selected for next launch."); }
                break;
        }
    }

    private void ApplyDesktopSettings(JsonElement v)
    {
        bool Flag(string name) => v.GetProperty(name).GetBoolean();
        int Integer(string name) => v.GetProperty(name).GetInt32();
        void Number(NumericUpDown c, string name) => c.Value = Math.Clamp(v.GetProperty(name).GetDecimal(), c.Minimum, c.Maximum);
        settingsLoading = true;
        try
        {
            Number(behind, "behind"); Number(minIas, "minIas"); Number(maxIas, "maxIas"); Number(maxMach, "maxMach");
            Number(maxVs, "maxVs"); Number(smoothing, "samples"); Number(circleHeight, "circleHeight");
            if (circleIas.Value != v.GetProperty("circleIas").GetDecimal()) customCircleIas = true;
            Number(circleIas, "circleIas");
            // Native TrackBar Y grows down, the rotated HTML range grows up.
            lateral.Feet = FormationOffsetSlider.FeetForStep(Math.Clamp(Integer("side"), -80, 80));
            vertical.Feet = FormationOffsetSlider.FeetForStep(Math.Clamp(Integer("height"), -80, 80));
            speedOutput.Checked = Flag("speed"); headingOutput.Checked = Flag("heading"); altitudeOutput.Checked = Flag("alt");
            vsOutput.Checked = Flag("autoVs"); overrideMaxSpeed.Checked = Flag("manual"); circleBelow.Checked = Flag("circleBelow");
            resumeTelemetry.Checked = Flag("autoResume"); automaticUpdates.Checked = Flag("autoUpdate");
            if (!automaticUpdates.Checked) installAt = null;
            else if (offer != null) installAt ??= DateTimeOffset.UtcNow.AddSeconds(60);
            formationPosition.TrackUp = Flag("trackUp"); autoSmooth = Flag("autoSmooth");
            if (!Busy) { assist = Flag("assist"); routeMode = Flag("route"); observeOnly = Flag("observeOnly"); }
            holdLast = Flag("holdLast") && !resumeTelemetry.Checked && !routeMode;
            altitudeCeiling = Math.Clamp(Integer("ceiling") / 100 * 100, 1000, 45000);
            devMode = Flag("dev");
            if (devMode) StartSharing();
            else
            {
                if (devReport.Stream != null) discardParts = StopSharing();
                sim.Recorder = null; devReport.Clear();
            }
        }
        finally { settingsLoading = false; }
        SettingsChanged(); SaveFlightOptions();
    }
    private readonly ApronDisplay apronDisplay=new();

    private object DesktopTarget(NearbyAircraft? row, DateTimeOffset now)
    {
        var name = row?.Name ?? (Busy ? sim.Focus.Name : "Select a lead");
        var type = row?.Model ?? "";
        var src = row?.WingMan == true ? "WingMan" : "MSFS";
        if (row?.Cached == true)
            return new { name, type, src, label=true, cached=true, lastDistance=row.Distance, cacheStatus=row.Status };
        if (row?.AppOnly == true && !Busy)
            return new { name, type, src, label = true, appOnly = true };
        if (Program.DemoMode && row?.Key == "demo:relay")
            return new { name, type, src, track = 32, gs = 285, f = -1944, r = -365, z = -120, vf = 30, vr = 8, vs = 650, leadVs = 350, agl = 8300, rate = 1 };
        var focus = sim.Focus;
        var own = sim.Own;
        var f = sim.Flight;
        var live = Busy && focus.Latest is { } recent && (now - recent.SourceTime).TotalSeconds is >= -.25 and <= 2 && focus.LastIssue == null;
        var remote = row?.RelayId == null ? null : relayTracks.Get(row.RelayId);
        if (remote != null && (now - remote.At).TotalSeconds > 2) remote = null;
        var info = remote?.Telemetry;
        var lead = live ? focus.SmoothedPosition ?? new Position(focus.Latest!.Latitude, focus.Latest.Longitude, focus.Latest.RawAltitude / .3048)
            : Busy ? null : info != null ? new Position(info.Latitude, info.Longitude, info.AltitudeFeet) : row?.Position;
        if (lead == null || own == null || f == null || !own.Position.IsValid || !lead.IsValid || (now - own.ReceivedAt).TotalSeconds > 2 ||
            (now - f.ReceivedAt).TotalSeconds > 2 || !double.IsFinite(own.GroundSpeedKnots + own.TrueTrack + own.VerticalSpeedFpm))
            return new { name, type, src, label = true, lost = Busy };
        var track = live ? focus.GroundTrackDegrees ?? info?.GroundTrackDegrees : info?.GroundTrackDegrees ?? row?.Track;
        var deg = track ?? 0;
        var gs = live ? focus.CheckedSpeed ?? focus.GroundSpeedKnots ?? 0 : info?.GroundSpeedKnots ?? 0;
        var speedConflict = live && focus.SpeedDisagreement;
        if (speedConflict) gs = focus.ComparisonSpeed ?? gs;
        if (live && !speedConflict && focus.Latest!.ReportedGroundSpeedKnots is double reported) gs = reported;
        var ownDisplay = own.Position;
        double ownDirection=own.TrueTrack;
        bool apron=f.OnGround!=0 && info is {OnGround:true} && double.IsFinite(f.TrueHeading) &&
            own.GroundSpeedKnots<=45 && info.GroundSpeedKnots<=45;
        if (apron)
        {
            // A stationary aircraft's ground track may change by 180 degrees at zero knots.
            var pose=apronDisplay.Update(row!.Key,own.Position,f.TrueHeading,own.GroundSpeedKnots,
                lead,info!.HeadingDegrees,info.GroundSpeedKnots);
            ownDisplay=pose.Own.Point;
            ownDirection=pose.Own.Heading;
            lead=pose.Other.Point;
            deg=pose.Other.Heading;
        }
        else apronDisplay.Reset();
        if (live && focus.TrustedGroundStatus && focus.Latest is { IsOnGround: false } leadFix &&
            !sim.Paused && f.SimRate == 1 && f.OnGround == 0 && !speedConflict && track != null && gs > 40)
        {
            lead = FormationGeometry.DisplayPosition(lead, deg, gs, (now - leadFix.SourceTime).TotalSeconds);
            ownDisplay = FormationGeometry.DisplayPosition(own.Position, own.TrueTrack, own.GroundSpeedKnots,
                (now - own.ReceivedAt).TotalSeconds);
        }
        var (forward, right) = FormationPositionControl.RelativePosition(lead, ownDisplay, deg);
        var rate = f.SimRate is > 0 and <= 128 ? f.SimRate : 1;
        double angle = (own.TrueTrack - deg) * Math.PI / 180;
        // A pending route can already have a valid slot on a bend. A
        // straight-line substitute can make the ETA point to the wrong leg.
        var solution = sim.Follower.Active || observeOnly && Busy || routeMode && followSelectedAt != null
            ? sim.Follower.Preview : null;
        var slot = solution == null ? default : FormationPositionControl.RelativePosition(lead, solution.Slot, deg);
        var spacing = Settings().BehindNm;
        var routePending = routeMode && !Busy && spacing > 0;
        var routeBuilding = routeMode && !sim.Follower.RouteFallback && spacing > 0 && (routePending || focus.Trail.Length < spacing || solution?.Route != true)
            && solution?.Mode != "CIRCLE";
        var path = new List<double[]>();
        if (routeMode && live && focus.Trail.Length > 0 && spacing > 0 && solution?.Mode != "CIRCLE")
        {
            double length = Math.Min(spacing, focus.Trail.Length);
            for (int i = 0; i <= 24; i++)
                if (focus.Trail.Behind(length * i / 24) is { } fix)
                {
                    var point = FormationPositionControl.RelativePosition(lead, fix.Position, deg);
                    path.Add([point.Item1 * FormationGeometry.FeetPerNm, point.Item2 * FormationGeometry.FeetPerNm]);
                }
        }
        return new
        {
            name,
            type,
            src,
            track = deg,
            nose = apron ? deg : info?.HeadingDegrees ?? deg,
            ownNose = apron ? ownDirection : double.IsFinite(f.TrueHeading) ? f.TrueHeading : ownDirection,
            gs,
            speedIssue = speedConflict ? "Lead speed mismatch" : null,
            reportedGs = speedConflict ? focus.Latest?.ReportedGroundSpeedKnots : null,
            f = forward * FormationGeometry.FeetPerNm,
            r = right * FormationGeometry.FeetPerNm,
            z = ownDisplay.AltitudeFeet - lead.AltitudeFeet,
            vf = (own.GroundSpeedKnots * rate * Math.Cos(angle) - gs) * FormationGeometry.FeetPerNm / 3600,
            vr = own.GroundSpeedKnots * rate * Math.Sin(angle) * FormationGeometry.FeetPerNm / 3600,
            vs = own.VerticalSpeedFpm * rate,
            leadVs = live ? focus.VerticalSpeedFpm ?? 0 : info?.VerticalSpeedFpm ?? 0,
            agl = info?.AboveGroundFeet,
            ground = f.OnGround != 0,
            turning = live && focus.Turning,
            apron,
            ownTrack = ownDirection,
            ownGs = own.GroundSpeedKnots,
            unknown = track == null || gs < 3,
            routeBuilding,
            routePending,
            path,
            slotAngle = solution?.Route == true ? (solution.Track - deg) * Math.PI / 180 : (double?)null,
            routeSlot = solution?.Route == true ? new[] { slot.Item1 * FormationGeometry.FeetPerNm, slot.Item2 * FormationGeometry.FeetPerNm } : null,
            ahead = solution?.Mode == "AHEAD HOLD",
            orbit = solution?.Mode == "CIRCLE",
            radius = solution?.OrbitRadiusNm,
            climbCap = solution?.VerticalSpeedFpm == 0 && solution.VerticalErrorFeet > 15 ? (int?)0 : null,
            unavailable = solution?.Limit.Contains("unreachable") == true,
            paused = sim.Paused,
            rate = f.SimRate
        };
    }

    private void PushDesktop(DateTimeOffset now, bool force = false)
    {
        if (!desktopReady || desktop == null || closing || (!force && now < nextDesktop)) return;
        if (!force && WindowState == FormWindowState.Minimized) return;
        nextDesktop = now.AddMilliseconds(250);
        var follower = sim.Follower; var reference = follower.Readback; var s = Settings();
        var row = selectedKey == null ? null : nearbyRows.GetValueOrDefault(selectedKey);
        var phase = follower.WaitingForTelemetry ? "waiting" : follower.Active ? "active" : observeOnly && Busy ? "observing" : Busy ? "pending" : "idle";
        var why = reconnectingToSim ? "Reconnecting to MSFS…" :
            Busy ? (followSelectedAt != null ? preparing ?? follower.BlockReason(now) ?? "Checking flight modes" : follower.Status) :
            settingsError ?? (row?.Cached == true ? "Waiting for fresh lead data" : row?.AppOnly == true ? "Connected to WingMan. No live position available." : sim.Paused ? "Simulation paused" : sim.Flight?.SimRate != 1 && sim.Connected ? "Set simulation rate to 1×" : sim.Flight?.OnGround != 0 && sim.Connected ? "Take off and climb to 500 ft AGL" :
            sim.Flight?.AboveGround < 500 ? "Climb to 500 ft AGL" : !sim.Connected ? "Waiting for MSFS" : row?.CanFollow == true ? "Preview · No commands sent" : "Select a live aircraft");
        var redline = AircraftSpeedLimits.Redline(sim.Connected ? sim.Flight : null, sim.Own, now);
        var cap = sim.Connected && sim.Flight is { Valid: true } flight && sim.Own is { } ownData &&
            (now-flight.ReceivedAt).TotalSeconds is >=0 and <=2 && (now-ownData.ReceivedAt).TotalSeconds is >=0 and <=2 &&
            double.IsFinite(ownData.IndicatedSpeedKnots)
            ? AircraftSpeedLimits.Ceiling(s, flight, Math.Clamp(ownData.IndicatedSpeedKnots / GuidanceController.Cas(flight.Mach, flight.AmbientPressure), .8, 1.2))
            : (s.MaxIas, "Fallback", false);
        var plan = Busy ? follower.Preview : null;
        var indicators = AutopilotReadback.DisplayModes(reference, sim.Connected &&
            AircraftControls.Identify(sim.OwnTitle, follower.IsPmdg) != AircraftPanel.UnsupportedPmdg, now);
        if (phase == "observing")
        {
            var issue = follower.DataBlockReason(now);
            if (!PilotAdvice.Usable(plan, issue)) plan = null;
            why = issue ?? (plan == null ? "Waiting for fresh lead data" : "No commands sent");
        }
        var mcp = CurrentMcp(now);
        var pilotAction = CurrentPilotAction(why, now);
        if (follower.Active && follower.Preview!=null && !sim.Paused && !observeOnly)
        {
            if (follower.ManualAltitude)
                pilotAction ??= follower.ManualSpeed ? "Set speed, ALT and V/S manually." : "Set ALT and V/S manually. Toggle Altitude off and on to retry.";
            else if (follower.ManualSpeed)
                pilotAction ??= "Set speed manually. Toggle Speed off and on to retry.";
        }
        if (mcp?.Instruction!=null && !follower.WaitingForTelemetry)
        {
            if (follower.Active && follower.ManualVertical && follower.Preview!=null) why="Waiting for V/S";
            else if (follower.Status==McpChecklist.Wait || followSelectedAt!=null && follower.DataBlockReason(now)==null)
                why="No commands sent";
        }
        var packet = new
        {
            pmdgSetup = Busy ? null : pmdgSetup,
            groundSync = LocalGround(now), groundVisuals, drawnGround = groundSimulator?.Drawn ?? 0,
            gsx = GsxDiagnostics(),
            missing737Panel = phase == "pending" && sim.Connected && !reconnectingToSim && follower.Missing737Panel(now),
            routeFallback = follower.RouteFallback,
            brakeStatus = follower.BrakeStatus,
            holding = follower.Active && follower.Preview == null,
            remembered = follower.Active && follower.UsingRememberedData,
            pilotAction, mcp,
            useMach = reference is { Available: true, MachMode: true } && reference.ReceivedAt <= now &&
                now - reference.ReceivedAt <= TimeSpan.FromSeconds(3),
            plan = plan == null ? null : new { plan.Ias, plan.Mach, plan.MagneticHeading, plan.AltitudeFeet, plan.VerticalSpeedFpm, plan.Limit },
            age = Busy && sim.Focus.Latest is { } sample ? (int?)Math.Max(0, (now - sample.SourceTime).TotalMilliseconds) : null,
            theme = appearance, language, showTips,
            view = !receivedLayout && savedWindow != null ? new
            {
                compact = savedWindow.Compact, narrow = savedWindow.Narrow, tab = savedWindow.Tab, expanded = savedWindow.Expanded, listHidden = savedWindow.ListHidden
            } : null,
            workHeight = (int)(Screen.FromControl(this).WorkingArea.Height * 96d / DeviceDpi),
            version = ApplicationUpdates.Version,
            sim = sim.Connected,
            relay = relay.Connected,
            rtt = relay.ClockReady ? (int?)Math.Round(relay.RoundTripMs) : null,
            pilot = networkOptions.Name,
            share = followable.Checked,
            pin = keepOnTop.Checked,
            update = offer?.Manifest.Version,
            remaining = installAt is { } at ? (int?)Math.Max(0, Math.Ceiling((at - now).TotalSeconds)) : null,
            checking = updateBusy,
            installing = updateLaunched,
            updateLabel = updateIndicator.Text,
            mode = phase,
            why,
            selectedKey,
            target = DesktopTarget(row, now),
            ownNose = sim.Connected && sim.Flight is {} localFlight && double.IsFinite(localFlight.TrueHeading) &&
                (now-localFlight.ReceivedAt).TotalSeconds is >=0 and <=2 ? (double?)localFlight.TrueHeading : null,
            canFollow = row?.CanFollow == true && s.Valid && (s.Speed || s.Heading || s.Altitude) &&
                (s.AboveNm != 0 || s.BehindNm != 0 || s.RightNm != 0 || s.CircleBelowFeet > 0) &&
                sim.Connected && !sim.Paused && sim.Flight is { SimRate: 1, OnGround: 0, AboveGround: >= 500 } && !Program.DemoMode,
            simRate = sim.Flight?.SimRate,
            ownAgl = sim.Flight?.AboveGround,
            paused = sim.Paused,
            profile = follower.Adapter,
            master = indicators.Master,
            vsMode = indicators.Vertical,
            ap = indicators.Master != null || indicators.Vertical != null ? actual.Text : "—",
            cap = cap.Item1, redlineIas = redline.Ias, redlineMach = redline.Mach,
            speedProfile = loadedTypeKey.Length > 0 ? loadedTypeKey : ProfileKey,
            source = cap.Item3 ? "MSFS" : s.OverrideMaxSpeed ? "Manual" : "Fallback",
            filters = multiplayerFilter.Value,
            samples = Busy ? sim.Focus.SamplesUsed : 0,
            span = sim.Focus.SpanSeconds,
            speedCheck = Busy ? sim.Focus.CheckedSpeed : null,
            routeLength = Busy ? sim.Focus.Trail.Length : 0,
            messages = messageHistory.Items.Cast<string>().TakeLast(150).Reverse().ToArray(),
            unread = unreadMessages,
            reports = devReport.Count,
            automaticParts = devReport.Stream != null,
            clearingParts,
            partStatus = Program.DemoMode ? "Offline preview" : networkOptions.Name.Length == 0 ? "Set pilot name to connect" : devReport.Stream?.Status,
            pendingParts = devReport.Stream?.Count ?? 0,
            sentParts = devReport.Stream?.Sent ?? 0,
            queuedKiB = (devReport.Stream?.Used ?? 0) / 1024,
            missedRows = devReport.Stream?.Skipped ?? 0,
            pingPauses = relay.Priority.Pauses,
            pingMs = relay.ClockReady ? (double?)relay.RoundTripMs : null,
            rolling = devReport.Rolling,
            aircraft = devReport.AircraftName,
            panelFresh = sim.Connected && devReport.FreshPanel(now),
            events = devReport.Events,
            analysis = review.Summary(),
            options = new
            {
                dev = devMode,
                autoSmooth,
                assist,
                observeOnly,
                route = routeMode,
                holdLast,
                ceiling = altitudeCeiling,
                behind = Math.Round(behind.Value, 1),
                side = lateral.Value,
                height = -vertical.Value,
                minIas = Math.Round(minIas.Value),
                maxIas = Math.Round(maxIas.Value),
                maxMach = Math.Round(maxMach.Value, 2),
                maxVs = Math.Round(maxVs.Value / 100) * 100,
                samples = smoothing.Value,
                circleHeight = circleHeight.Value,
                circleIas = Math.Round(circleIas.Value),
                autoVs = vsOutput.Checked,
                speed = speedOutput.Checked,
                heading = headingOutput.Checked,
                alt = altitudeOutput.Checked,
                circleBelow = circleBelow.Checked,
                manual = overrideMaxSpeed.Checked,
                autoUpdate = automaticUpdates.Checked,
                autoResume = resumeTelemetry.Checked,
                trackUp = formationPosition.TrackUp
            },
            followers = members.Values.Where(m => followable.Checked && m.Online && m.Lead == networkOptions.Id)
                .Select(m => new { m.Name, range = followerRanges.TryGetValue(m.Id, out var fix) && (now - fix.Time).TotalSeconds < 3 ? fix.Distance : (double?)null }),
            rows = nearbyRows.Values.Select(r =>
            {
                var member = r.RelayId == null ? null : members.GetValueOrDefault(r.RelayId);
                var id = member?.PilotId ?? (r.RelayId == null ? null : pilotDisplay.Last(r.RelayId)?.Pilot.PilotId);
                var point=r.Position ?? r.LastPosition;
                var fresh=r.RelayId is {} peer && relayTracks.Get(peer) is {} track && !r.Cached &&
                    (now-track.At).TotalSeconds is >=-.25 and <=2 ? track.Telemetry : null;
                var visual=AircraftExterior.Valid(fresh?.Exterior) ? fresh : null;
                return new
                {
                    r.Key,
                    olderVersion = member?.OlderVersion(currentWingMan),
                    ground = GroundDisplay(r.RelayId,now),
                    nose = fresh?.HeadingDegrees,
                    exterior = visual?.Exterior,
                    lightPanel = visual?.LightPanel ?? 0,
                    r.Cached,
                    r.Name,
                    r.Model,
                    r.Distance,
                    r.Status,
                    r.WingMan,
                    r.AppOnly,
                    r.Track,
                    r.CanFollow,
                    star = id == null ? (bool?)null : favorites.Contains(id),
                    range = point != null && sim.Connected && sim.Own is { } current && now - current.ReceivedAt <= TimeSpan.FromSeconds(2) ? point.DistanceNm(current.Position) : (double?)null
                };
            })
        };
        try { desktop.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(packet, DesktopJson)); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        { if (Busy) StopRelayFollowing(); log.Write("desktop_send_error", new { ex.Message }); }
    }
    private static readonly JsonSerializerOptions DesktopJson = new(JsonSerializerDefaults.Web)
    { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };
}
