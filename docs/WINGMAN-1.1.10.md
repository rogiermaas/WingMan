# WingMan 1.1.10

- **Dev mode** can record your own cockpit without a target. Open the down arrow, enable Dev mode and click the information icon. Check the detected aircraft, panel reception and sample counts. Save a local copy during the flight or choose whether to share a report on normal exit.
- **Aircraft diagnostics** capture standard selectors and mode flags, the 787 arm indication, PMDG 737 NG3 MCP indicators when broadcast, and experimental Airbus FCU readings. Timed feedback distinguishes WingMan requests from observed selector changes. A matching value alone cannot prove which pilot action or system caused it.
- **Formation** includes following the recorded route. The tracking dial shows the lead at the centre, your position, the requested slot and projected motion. Click the north arrow to change orientation and the ETA for details. Vertical spacing is part of the estimate.
- **Flight analysis** summarises time in position, largest errors and interruptions. **Read only** previews guidance without controlling your aircraft. The optional **Auto AP / A/T / V/S** setting requests modes on explicit starts and checks feedback.
- Choose system, dark or light appearance. Save favourite pilots, see followers, use automatic smoothing and check the simulator rate. Guidance requires 1×. Click the version to check for updates. An available automatic update offers an immediate install or a 60-second countdown with a skip option.

Windows x64, MSFS 2024, relay protocol 1. The full interface uses WebView2. Existing SimConnect discovery and the pinned 1.7.3 fallback are retained. The Fenix and iniBuilds integrations are experimental. A received data packet does not establish that a specific aircraft build accepts control commands.

See the [pilot guide](WINGMAN-USAGE.md) and [validation notes](WINGMAN-VALIDATION.md).
