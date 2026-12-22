namespace EscortPlane2024;

internal sealed partial class MainForm
{
    private readonly ToolStripStatusLabel simFooter = new("Disconnected from MSFS");
    private readonly ToolStripStatusLabel relayFooter = new("Relay: offline") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel delayFooter = new("Delay: —");
    private readonly ToolStripStatusLabel versionFooter = new("v" + ApplicationUpdates.Version) { ForeColor = Color.SlateGray };
    private readonly ToggleSwitch compactFollow = new() { AccessibleName = "Follow user", AutoCheck = false };
    private readonly Label spacingLabel = Label("Behind NM");
    private readonly Label lateralReadout = Label("Centered"), verticalReadout = Label("Same altitude");
    private readonly Label updateIndicator = Label(), compactUpdateIndicator = Label();
    private readonly Label speedLimitHint = Label();
    private readonly StableScrollPanel extraPanel = new();
    private TableLayoutPanel circleSpeedRow = null!;
    private bool nearbyCollapsed;
    private readonly StatusStrip footer = new() { SizingGrip = true, BackColor = Color.FromArgb(229, 236, 244), Padding = new(8, 0, 12, 0) };
    private static readonly Color Accent = Color.FromArgb(22, 111, 187), SoftRed = Color.FromArgb(251, 223, 227);
    private static Label SwitchLabel(string text) => new() { Text = text, AutoSize = true, ForeColor = Color.Black, Margin = new(3, 4, 3, 2) };
    private static TableLayoutPanel AlignedRow(int labelWidth, params Control[] controls)
    {
        var row = new BufferedTableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = controls.Length, RowCount = 1, Margin = new(0), BackColor = Color.White };
        row.RowStyles.Add(new(SizeType.AutoSize)); row.MinimumSize = new(0, 28);
        for (int i = 0; i < controls.Length; i++)
        {
            var control = controls[i];
            row.ColumnStyles.Add(new(i == 0 ? SizeType.Absolute : SizeType.AutoSize, i == 0 ? labelWidth : 0));
            control.Anchor = AnchorStyles.Left; control.Margin = new(2, 1, control is ToggleSwitch ? 8 : 4, 1);
            row.Controls.Add(control, i, 0);
        }
        return row;
    }
    private static Label SectionTitle(string text) => new() { Text = text, AutoSize = true, Font = new("Segoe UI", 10, FontStyle.Bold), ForeColor = Color.FromArgb(32, 64, 93), Margin = new(2, 1, 2, 5) };
    private static void StyleButton(ButtonBase button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Color.FromArgb(191, 207, 220);
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.BackColor = primary ? Accent : Color.FromArgb(239, 244, 249);
        button.ForeColor = primary ? Color.White : Color.FromArgb(34, 61, 83);
        button.Padding = new(4, 0, 4, 0); button.Cursor = Cursors.Hand;
        button.Margin = new(2, 1, 2, 1);
    }
    private void BuildFormationLayout(TableLayoutPanel layout)
    {
        layout.Controls.Clear(); layout.RowStyles.Clear(); layout.RowCount = 4; layout.Padding = new(5); layout.BackColor = Color.FromArgb(239, 244, 249);
        for (int i = 0; i < 4; i++) layout.RowStyles.Add(new(i == 3 ? SizeType.Percent : SizeType.AutoSize, i == 3 ? 100 : 0));
        ClientSize = new(650, 720); MinimumSize = new(650, 650); BackColor = layout.BackColor;
        footer.Items.AddRange([simFooter, relayFooter, delayFooter, versionFooter]); Controls.Add(footer); footer.Dock = DockStyle.Bottom; Controls.SetChildIndex(footer, Controls.Count - 1);

        var banner = new Panel { Height = 64, Dock = DockStyle.Fill, BackColor = Color.Black, Margin = new(0, 0, 0, 4) };
        using (var resource = typeof(Program).Assembly.GetManifestResourceStream("wingman-logo.png"))
        {
            if (resource != null)
            {
                using var source = Image.FromStream(resource);
                var logo = new PictureBox { Image = new Bitmap(source), SizeMode = PictureBoxSizeMode.Zoom, Location = new(4, 1), Size = new(116, 62) };
                banner.Controls.Add(logo); FormClosed += (_, _) => logo.Image?.Dispose();
            }
        }
        banner.Controls.Add(new Label { Text = "Fly together.", AutoSize = true, Font = new("Segoe UI", 17, FontStyle.Regular), ForeColor = Color.White, Location = new(128, 3) });
        banner.Controls.Add(new Label { Text = "Lead. Follow. Or both.", AutoSize = true, Font = new("Segoe UI", 10), ForeColor = Color.FromArgb(119, 199, 255), Location = new(131, 37) });
        var bannerActions = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Anchor = AnchorStyles.Right | AnchorStyles.Top, Location = new(476, 8), BackColor = Color.Transparent };
        keepOnTop.ForeColor = Color.White; keepOnTop.BackColor = Color.Transparent; bannerActions.Controls.Add(keepOnTop); bannerActions.Controls.Add(collapseWindow);
        banner.Resize += (_, _) => bannerActions.Left = banner.ClientSize.Width - bannerActions.Width - 10;
        banner.Controls.Add(bannerActions); StyleButton(collapseWindow); layout.Controls.Add(banner, 0, 0);

        BufferedFlowLayoutPanel Card()
        {
            return new() { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new(5), Margin = new(0, 0, 0, 4), BackColor = Color.White };
        }
        var general = Card();
        pilotName.Width = 250; pilotName.PlaceholderText = "Enter your pilot name";
        StyleButton(applyName, true); applyName.AutoSize = false; applyName.Size = new(44, 29); applyName.Padding = new(0);
        updateIndicator.ForeColor = Color.SlateGray;
        general.Controls.Add(AlignedRow(100, Label("Your name"), pilotName, applyName, updateIndicator));
        own.ForeColor = Color.SlateGray; own.MaximumSize = new(590, 0); general.Controls.Add(own); layout.Controls.Add(general, 0, 1);
        runtimeStatus.TextChanged += (_, _) => Notice("SimConnect", runtimeStatus.Text);

        var sharing = Card();
        followersLabel.AutoSize = false; followersLabel.Size = new(430, 20); followersLabel.AutoEllipsis = true;
        sharing.Controls.Add(AlignedRow(100, SwitchLabel("Followable"), followable, followersLabel)); layout.Controls.Add(sharing, 0, 2);

        var following = new BufferedTableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, BackColor = Color.White, Padding = new(5), Margin = new(0) };
        for (int i = 0; i < 8; i++) following.RowStyles.Add(new(i == 1 ? SizeType.Percent : SizeType.AutoSize, i == 1 ? 100 : 0));
        following.RowStyles[2] = new(SizeType.Absolute, 100);
        following.RowStyles[3] = new(SizeType.Absolute, 90);
        StyleButton(searchMsfs); searchMsfs.Click += (_, _) => SearchMsfsAircraft();
        var collapseNearby = Button("Hide list"); StyleButton(collapseNearby);
        collapseNearby.Name = "collapseNearby";
        var trafficTools = Row(searchMsfs, multiplayerFilter, multiplayerFilterText);
        var listHeader = Row(SectionTitle("Nearby aircraft"), collapseNearby, trafficTools);
        following.Controls.Add(listHeader, 0, 0);
        pilots.BorderStyle = BorderStyle.FixedSingle; pilots.BackColor = Color.FromArgb(250, 252, 254); pilots.ForeColor = Color.FromArgb(34, 54, 75);
        pilots.Columns.Add("Pilot / ID", 156); pilots.Columns.Add("Aircraft", 152); pilots.Columns.Add("Distance", 86); pilots.Columns.Add("Source / data", 180);
        TrafficListSorting.Enable(pilots, TrafficColumn.Text, TrafficColumn.Text, TrafficColumn.Distance, TrafficColumn.Text);
        following.Controls.Add(pilots, 0, 1);
        following.Controls.Add(formationPosition, 0, 2);
        formationPosition.OrientationChanged += (_, _) => SaveSettings();
        var heightBeforeHiding = ClientSize.Height;
        collapseNearby.Click += (_, _) =>
        {
            var show = nearbyCollapsed;
            nearbyCollapsed = !show;
            var hiddenHeight = pilots.Height + formationPosition.Height + trafficTools.Margin.Vertical;
            if (!show) heightBeforeHiding = ClientSize.Height;
            pilots.Visible = formationPosition.Visible = trafficTools.Visible = show;
            following.RowStyles[1] = show ? new(SizeType.Percent, 100) : new(SizeType.Absolute, 0);
            following.RowStyles[2].Height = show ? 100 : 0;
            following.RowStyles[7] = show ? new(SizeType.Absolute, 0) : new(SizeType.Percent, 100);
            collapseNearby.Text = show ? "Hide list" : "Show list";
            MinimumSize = new(650, show ? 650 : 485);
            var height = show ? Math.Max(heightBeforeHiding, extraPanel.Visible ? 850 : 660)
                : Math.Max(460, heightBeforeHiding - hiddenHeight);
            ClientSize = new(ClientSize.Width, Math.Min(height, Screen.FromControl(this).WorkingArea.Height - 70));
        };
        buttonHelp.SetToolTip(multiplayerFilter, "Left: WingMan only. Middle: WingMan and followable MSFS traffic. Right: all MSFS traffic and WingMan.");
        buttonHelp.SetToolTip(pilots, "Green: WingMan aircraft. Grey: local MSFS traffic. Live means a usable position; Name only cannot be followed. Click column headings to sort.");
        buttonHelp.SetToolTip(searchMsfs, "Search MSFS aircraft and visible player labels within the available feeds. Native positions are scanned within 100 NM; labels may have no position. Scanning continues automatically and does not stop following.");
        var offsets = new BufferedTableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3, Margin = new(0) };
        offsets.ColumnStyles.Add(new(SizeType.Percent, 30));
        offsets.ColumnStyles.Add(new(SizeType.Percent, 38));
        offsets.ColumnStyles.Add(new(SizeType.Percent, 32));
        offsets.Controls.Add(AlignedRow(100, spacingLabel, behind), 0, 0);
        var sideControls = new BufferedFlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        sideControls.Controls.Add(Row(Label("Left / Right"), lateralReadout));
        sideControls.Controls.Add(lateral);
        offsets.Controls.Add(sideControls, 1, 0);
        var heightLabels = new BufferedFlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        heightLabels.Controls.Add(Label("Above / Below"));
        heightLabels.Controls.Add(verticalReadout);
        offsets.Controls.Add(Row(vertical, heightLabels), 2, 0);
        following.Controls.Add(offsets, 0, 3);
        buttonHelp.SetToolTip(behind, "Distance behind an airborne lead: 0.0 flies alongside with your Right offset. During circling this is the radius; zero uses the calculated minimum for speed and wind.");
        buttonHelp.SetToolTip(vertical, "Height relative to the lead. Use the arrow keys for 10 ft steps through 500 ft and 50 ft steps through 2,000 ft. A grounded lead requires a positive offset to circle.");
        buttonHelp.SetToolTip(lateral, "Left or right of the lead's track. Use the arrow keys for 10 ft steps through 500 ft and 50 ft steps through 2,000 ft.");
        following.Controls.Add(AlignedRow(100, Label("Match"), speedOutput, headingOutput, altitudeOutput), 0, 4);
        var actions = new BufferedFlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new(0) };
        var extraToggle = Button("More settings"); extraToggle.Name = "extraSettings"; StyleButton(extraToggle);
        actions.Controls.Add(AlignedRow(90, Label("Speed limits"), Label("Min kt"), minIas, Label("Max kt"), maxIas, Label("Mach cap"), maxMach, overrideMaxSpeed));
        speedLimitHint.ForeColor = Color.SlateGray; speedLimitHint.AutoSize = false; speedLimitHint.Size = new(610, 18); actions.Controls.Add(speedLimitHint);
        actions.Controls.Add(AlignedRow(100, SwitchLabel("Follow user"), followPilot, extraToggle, SwitchLabel("Auto-resume"), resumeTelemetry, MessagesButton()));
        state.AutoSize = false; state.Size = new(610, 20); state.AutoEllipsis = true; actions.Controls.Add(state);
        following.Controls.Add(actions, 0, 5);
        circleSpeedRow = AlignedRow(100, Label("Circle IAS kt"), circleIas, Label("Set flaps as needed"));
        circleSpeedRow.Visible = false; actions.Controls.Add(circleSpeedRow);
        buttonHelp.SetToolTip(circleIas, "Speed used only while circling. May be lower than the normal following minimum. The active maximum still applies. Deploy flaps as needed.");
        buttonHelp.SetToolTip(minIas, "Choose the minimum IAS for following. MSFS does not expose a universal live lower tape limit. The clean design-speed estimate is advisory.");
        buttonHelp.SetToolTip(maxIas, "IAS and Mach are independent caps. The lower equivalent speed applies. Their conversion changes with altitude, so editing one does not change the other.");
        buttonHelp.SetToolTip(maxMach, "Maximum speed as a fraction of the local speed of sound, for example M0.78. The lower equivalent of Max kt and Mach cap applies even when your selector is in knots.");
        buttonHelp.SetToolTip(overrideMaxSpeed, "Use your Max kt and Mach cap in place of the maximum reported by MSFS. Both fields also serve as fallback values when the simulator has no usable maximum.");
        buttonHelp.SetToolTip(resumeTelemetry, "Pause commands when telemetry is lost and resume the same lead automatically when fresh flight data returns. Click Follow user again to cancel.");
        var extras = extraPanel; extras.Dock = DockStyle.Fill; extras.FlowDirection = FlowDirection.TopDown; extras.WrapContents = false;
        extras.AutoScroll = true; extras.Height = 235; extras.Width = 610; extras.Visible = false; extras.Padding = new(0, 3, 0, 0); extras.Margin = new(0);
        extras.Controls.Add(AlignedRow(142, Label("Max V/S ft/min"), maxVs, Label("Smoothing samples"), smoothing));
        extras.Controls.Add(AlignedRow(220, circleBelow, circleHeight, Label("ft AGL (100 ft steps)")));
        buttonHelp.SetToolTip(circleBelow, "When the lead is below this height above ground, circle at this height above the ground beneath the lead. The Above / Below offset is temporarily ignored. Following resumes 100 ft above the threshold. Requires WingMan height telemetry. Minimum 500 ft.");
        vsOutput.Text = "Automatic V/S height matching";
        extras.Controls.Add(AlignedRow(290, vsOutput, automaticUpdates));
        var checkUpdates = Button("Check for updates"); StyleButton(checkUpdates); checkUpdates.Click += async (_, _) => await CheckForUpdates(true);
        extras.Controls.Add(Row(checkUpdates));
        updateStatus.TextChanged += (_, _) => Notice("Update", updateStatus.Text);
        extras.Controls.Add(actual); extras.Controls.Add(preview);
        var locateRuntime = Button("Locate SimConnect.dll"); StyleButton(locateRuntime);
        locateRuntime.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog { Title = "Select SimConnect.dll from your MSFS 2024 SDK", Filter = "SimConnect runtime|SimConnect.dll", CheckFileExists = true };
            if (dialog.ShowDialog(this) == DialogResult.OK) { UserPreferences.Put("SimConnectManualPath", dialog.FileName); Notice("SimConnect", "Runtime selected. It will be used the next time WingMan starts."); }
        };
        var local = Button("Local traffic diagnostics"); StyleButton(local); extras.Controls.Add(Row(locateRuntime, local));
        local.Click += (_, _) => { pages.Visible = !pages.Visible; pages.Height = 280; if (pages.Visible) SearchMsfsAircraft(); };
        pages.Dock = DockStyle.Top; pages.Width = 580; pages.Height = 280; pages.Visible = false; extras.Controls.Add(pages);
        extraToggle.Click += (_, _) =>
        {
            extras.Visible = !extras.Visible;
            extraToggle.Text = extras.Visible ? "Less" : "More settings";
            var height = (nearbyCollapsed ? 475 : 720) + (extras.Visible ? 230 : 0);
            ClientSize = new(ClientSize.Width, Math.Min(height, Screen.FromControl(this).WorkingArea.Height - 70));
        };
        following.Controls.Add(extras, 0, 6); layout.Controls.Add(following, 0, 3);
        BuildCompactLayout(layout);
    }
    private void BuildCompactLayout(TableLayoutPanel layout)
    {
        var expand = Button("Expand"); StyleButton(expand);
        compactFollow.Click += (_, _) => ToggleFollow();
        var compactPin = Check("Keep on top", keepOnTop.Checked);
        compactPin.CheckedChanged += (_, _) => keepOnTop.Checked = compactPin.Checked; keepOnTop.CheckedChanged += (_, _) => compactPin.Checked = keepOnTop.Checked;
        var content = new BufferedFlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        compactUpdateIndicator.ForeColor = Color.SlateGray;
        content.Controls.Add(Row(SectionTitle("WingMan " + ApplicationUpdates.Version), compactPin, expand, MessagesButton(), compactUpdateIndicator));
        compactStatus.AutoSize = false; compactStatus.AutoEllipsis = true; compactStatus.Size = new(550, 20);
        content.Controls.Add(compactStatus); content.Controls.Add(compactSpacing); content.Controls.Add(AlignedRow(100, SwitchLabel("Follow user"), compactFollow));
        compactPanel.Controls.Add(content); Controls.Add(compactPanel);
        void Collapse(bool value)
        {
            if (compactMode == value) return; compactMode = value;
            if (value) { expandedSize = ClientSize; MinimumSize = new(590, 195); ClientSize = new(580, 170); layout.Visible = false; compactPanel.Visible = true; compactPanel.BringToFront(); Controls.SetChildIndex(footer, Controls.Count - 1); }
            else { compactPanel.Visible = false; MinimumSize = new(650, nearbyCollapsed ? 485 : 650); ClientSize = expandedSize; layout.Visible = true; }
        }
        collapseWindow.Click += (_, _) => Collapse(true); expand.Click += (_, _) => Collapse(false);
    }
    private void RefreshSpeedLimitHint()
    {
        if (sim.Flight is not { Valid: true } air || sim.Own is not { } ownData)
        {
            maxIas.Enabled = maxMach.Enabled = true;
            SetText(speedLimitHint, overrideMaxSpeed.Checked ? "Manual maximum selected." : "Automatic MSFS maximum · waiting for flight data");
            return;
        }
        var calibration = Math.Clamp(ownData.IndicatedSpeedKnots / GuidanceController.Cas(air.Mach, air.AmbientPressure), .8, 1.2);
        var (cap, _, fromSimulator) = AircraftSpeedLimits.Ceiling(sim.Follower.Settings, air, calibration);
        maxIas.Enabled = maxMach.Enabled = !fromSimulator;
        var source = fromSimulator ? "MSFS redline" : sim.Follower.Settings.OverrideMaxSpeed ? "Manual" : "Fallback";
        SetText(speedLimitHint, $"{source} max {cap:F0} kt / M{GuidanceController.MachFromCas(cap / calibration, air.AmbientPressure):F2}");
    }
    private void RefreshVisualState()
    {
        simFooter.Text = sim.Connected ? "Connected to MSFS" : "Disconnected from MSFS";
        simFooter.ForeColor = sim.Connected ? Color.FromArgb(29, 119, 71) : Color.FromArgb(185, 38, 49);
        simFooter.ToolTipText = sim.Connected ? sim.OwnTitle : lastConnectError ?? sim.Status;
        relayFooter.Text = relay.Connected ? "Connected to WingMan Server" : "Connecting to WingMan Server";
        relayFooter.ToolTipText = relayError ?? relay.Status;
        relayFooter.ForeColor = relay.Connected ? Color.FromArgb(29, 119, 71) : Color.Black;
        delayFooter.Text = relay.Connected && relay.ClockReady ? $"Delay: {relay.RoundTripMs:F0} ms" : "Delay: —";
        buttonHelp.SetToolTip(followable, followable.Checked ? "Others can select you. Click to stop sharing your aircraft." : "Others cannot select you. Click to let them follow you.");
        bool following = sim.Follower.Active || sim.Follower.WaitingForTelemetry || followSelectedAt != null || resumeAfterUpdate != null;
        followPilot.Checked = compactFollow.Checked = sim.Follower.Active || (followSelectedAt != null && resumeAfterUpdate == null);
        followPilot.Enabled = following || sim.Connected && SelectedNearbyAircraft?.CanFollow == true;
        var followHelp = sim.Follower.WaitingForTelemetry || resumeAfterUpdate != null ? "Waiting for the same aircraft. Click to cancel automatic resume."
            : SelectedNearbyAircraft is { CanFollow: false }
            ? "This aircraft has no fresh position yet. MSFS name labels alone cannot be followed." : "Follow the selected aircraft; click again to stop.";
        buttonHelp.SetToolTip(followPilot, followHelp);
        buttonHelp.SetToolTip(compactFollow, followHelp);
        compactFollow.Enabled = followPilot.Enabled;
    }
}
