# WingMan 1.1.14 local validation

22 December 2026. Passed 469 offline client checks, 13 instrument checks and three diagnostic monitor tests. The four-language preview passed interaction and layout checks. In a 250 kt model with a four-second heading response, one selector change per second and 1 NM spacing, the peak error during a 90° turn was 0.032 NM in either direction. The same test with the earlier steering code gave 0.210 NM. This is a model result. Live PMDG control still needs verification with valid SDK panel data.

## WingMan 1.1.13

22 December 2026. All 436 offline Windows checks and ten instrument tests passed. No live flight or simulator control was used. The four UI languages passed layout checks at 390, 640 and 922 pixels. The Windows preview reopened on the second screen across three starts with a separate test profile. The check covered the saved position, compact and expanded views, the nearby list and hidden tips. Read only guidance was visible in Compact using a simulated packet.

In the Windows demo, hit testing identified the logo and empty space as caption areas. The close button remained a client control. The test used Windows UI Automation to minimise and close the window and a Windows API call to restore it. A maximise command had no effect. The saved position matched the second monitor. The pin indicator matched the Windows topmost flag in both states. The preview checks cover translated smoothing details, window buttons and short windows with a long pilot name in all four languages.

The native window rejected a resize below the content minimum in Full, Narrow and Compact. After enlargement and a restart, the test profile reopened in Narrow at the same position and size with its App settings visible. The 19 native demo captures checked the viewport, footer, panels and dialogs for overflow. Simulated display metrics covered fractional DPI, portrait and short screens. Physical display checks used 96 DPI. The browser test paged through 75 messages, checked the full pilot list and follower overflow, verified consistent settings height in all four languages and checked pointer and keyboard focus separately.

Two local clients confirmed that the connected pilot appeared before any position was sent. In both the public and private room tests, the loopback client received all 20 flight samples. An injected compressor failure caused an ordinary JSON upload, followed by a gzip upload. The checks cover missing acknowledgements, partial rename recovery, the closing reserve, reconnecting and matching receipts. The relay accepts both encodings and writes normalized gzip. Reusing the compressor produced byte-identical results in the compatibility test.

Five synthetic half-hour runs with the 1.1.12 recorder, compression and no uploads used roughly 1.28 MiB/h solo, 2.79 MiB/h with 10 Hz lead telemetry, and 4.18 MiB/h under continuous simulated panel changes. With 127 MiB available before the reserve, that projects to about 99, 46 and 30 hours respectively. The queue rounds file sizes to 4 KiB. Actual usage varies. These are storage projections and do not measure real aircraft.

Go validation included host counters, a loopback socket, reset handling and daily retention. The relay built for Linux amd64. Three alternating local Windows benchmark pairs ran 750 iterations each on four Go processors. For a synthetic part with 10 samples and 160 events, median allocated bytes per decode and normalization fell from 1,414,577 to 323,062 with a reusable gzip writer. This metric describes allocation volume per operation. Live server memory and throughput require separate measurements.

The importer tests covered the first read, overlapping polls, an incomplete JSON line, bounds, stale data and the 24-hour chart. An SSH compatibility check with the old relay returned no metrics and no errors. Live collection from the new Linux service is pending deployment.

# WingMan 1.1.12 local validation

22 December 2026. All 413 offline Windows checks and ten instrument tests passed. The interface checks verified AP and V/S labels, colours, a mixed state and unavailable data. The Windows preview ran on the second display. The loopback relay received 20 samples. No live simulator was used.

Synthetic 787 diagnostics captured eight panel indications and changes between one-second samples without a selected lead or cockpit commands. Tests checked compressed parts, expiry, invalid readings and switching aircraft.

Read only produced pilot targets without selector writes or mode requests. The tests covered missing cockpit support, stale data, a stall warning and restoration of the automatic checks after leaving Read only. The interface showed IAS or Mach, heading rounded through north, signed V/S and the selected axes. Compact mode, Dutch instructions and reduced motion were checked with synthetic inputs.

Simulated 787 lamp readings covered HDG HOLD, HDG SEL and track mode. A single sample, stale data, conflicting indications and two unlit lamps produced no prompt. Selecting HDG SEL cleared the reminder. Tests also covered a blank PMDG speed window, a managed Airbus selector and unconfirmed AP and V/S requests.

The locally saved Working Title 787 instrument code dated 17 September 2026 distinguishes HDG SEL from HDG HOLD. The select director tracks the selected heading, while the hold director captures magnetic heading once bank falls below one degree. In that snapshot the Boeing event manager maps `AP_HDG_HOLD_ON` to selected heading or track, depending on `L:XMLVAR_TRK_MODE_ACTIVE`. The two MCP indicators `L:AP_HEADING_SELECT_ACTIVE` and `L:AP_HEADING_LOCK_ACTIVE` also cover their track equivalents. See the [generic Microsoft event names](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/key-events/aircraft-autopilot-and-flight-assistance-events/). A change in the selected heading alone does not confirm the active lateral mode. This finding has not been tested against the current simulator. No heading mode command was added.

# WingMan 1.1.11 validation

22 December 2026. All flight inputs were synthetic. No live simulator controls were used.

- 384 Windows checks. The old Dev flag stays local. The new single switch persists across restarts. A simulated recording of 90,020 events over 2.5 hours retained every event across numbered parts, including events outside the rolling window.
- An unavailable destination retained data. A fresh connection retried missing receipts. A full test queue paused capture, preserved earlier parts and reported a gap. Turning off sharing purged the queue.
- Ping tests covered baseline, latency spikes, missing replies, congestion, recovery and parking. Cancelling an upload preserved its part. The relay restored aircraft data omitted from smaller position messages.
- The loopback relay accepted two compressed parts and the legacy manual report. Import verified both schemas and a 150 ms simulated heading response. An isolated SSH transfer left malformed and conflicting files on the server. Matching files passed readback verification and were removed.
- English, Dutch, German and French were checked at widths of 922, 640 and 390 pixels. Switching kept the selected pilot and offsets. An offline Windows test on display 2 loaded German from an isolated profile, switched to Dutch, German, French and English and verified the stored language.
- Go tests and vet, ten instrument tests and responsive interaction checks passed. The Windows preview ran on the second display. The informational dialog has no second consent switch.

An unplanned process exit may interrupt the current batch. Flight behaviour and cockpit mappings still require live aircraft-specific verification.

# WingMan 1.1.10 validation

22 December 2026. All flights and diagnostic records for these checks were synthetic. No live simulator controls were used.

- The self-contained win-x64 executable passed 361 checks. Coverage includes route interpolation and gaps, the date line, automatic smoothing, the altitude ceiling, cockpit mode confirmation, simulated Airbus FCU readback, session metrics and the diagnostic archive.
- The standalone preview passed 10 instrument tests and Edge interaction checks across widths of 390 to 970 pixels. The Windows application opened on DISPLAY2 in offline demo mode. The settings test sent +550 ft vertically and −300 ft laterally through the WebView2 bridge, then checked the values in the Windows host.
- Go tests and vet passed. The Linux amd64 executable was cross-compiled. Two isolated Windows test clients received 20 synthetic packets over loopback. A synthetic report made the full trip from the C# ZIP sender to the relay’s private JSON storage with 24-field flight samples and schema 2 cockpit events, including a simulated FCU reading and selector confirmation.
- The MSI was built locally. This release uses existing runtime discovery and the pinned fallback. No signed replacement SDK bundle was included.

The pilot-facing checks still needed are in-simulator validation of AP and selector response by aircraft variant, real network behaviour, and a complete update and restart under flight conditions. The simulator tests require a separate flight decision.

## WingMan 1.1.0 validation

Tested locally on Windows, 18 September 2026:

- Windows self-contained x64 build: zero compiler warnings/errors.
- 157 C# checks pass, including existing guidance/PMDG/stock adapter checks and new network identity namespaces, unit conversion, fresh/stale/paused data, 10 Hz motion estimation, teleport rejection, update signature tampering, wrong publishers and archive traversal.
- Six Go relay integration tests: public discovery within 100 NM, observer privacy, selected-follow delivery at 10 Hz, reconnection to idle public discovery, three-pilot chain, circular follow rejection, room isolation, duplicate/stale telemetry rejection, reconnect sequence reset, identity-secret authentication, offline lead rejection, clock skew, signed release publication and concurrent telemetry/download.
- Real .NET WebSocket clients through the Go relay: 20 fresh samples accepted, maximum measured local sample age about 2.1 ms. Local RTT and delivery are not internet latency estimates.
- Real updater process: signed 1.1.0 → 1.1.1 download, original process close, executable replacement, new process readiness acknowledgment and rollback copy verified. Saved pilot settings survived. A deliberately stale "was following" intent supplied at download start was replaced by the real inactive state at close, so stopping during a download does not cause unexpected re-engagement.
- Redesigned normal, expanded settings and compact WinForms screenshots inspected: consistent red/green switches, automatic connection controls, full banner and bottom connection/delay/version bar. Generated ICO has nine frames: 16, 20, 24, 32, 40, 48, 64, 128 and 256 px, embedded in the EXE and used by MSI shortcuts.
- Per-user MSI install/uninstall smoke test passes, with HKCU installation values and Start menu/desktop shortcuts. An initial build-number check incorrectly used Windows Installer's compatibility value; the installer now reads the actual OS build from the registry.
- Linux relay inspected as amd64 ELF with no dynamic interpreter (CGO disabled). It has not been executed on the target AlmaLinux host yet.

Not established by these checks: performance on the actual HTTPS server, live formation tracking with two simulators, every add-on's autopilot selector behaviour, Windows 10 runtime behaviour, or a live MSFS toolbar panel. The toolbar panel is a possible lightweight future interface; it is not included in this MSI. No new autopilot commands were sent to the user's simulator during this validation.
