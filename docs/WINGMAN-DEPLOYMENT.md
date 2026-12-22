# WingMan deployment

Prepared for AlmaLinux 8.10 x86_64 and Apache at https://wingman.rogiermaas.nl/.
The relay listens only on **127.0.0.1:8787**. Clients use outbound HTTPS/WebSocket over existing **443**. Do not open 8787 in the firewall.

## Files

- `dist/WingMan.msi`: per-user Windows installer, self-contained .NET runtime, Start menu shortcut.
- `dist/wingman-server/wingman-relay`: Linux amd64 binary built with CGO disabled, no glibc dependency.
- `dist/wingman-server/web/`: download page and MSI.
- `dist/wingman-server/releases/`: signed update ZIP and manifest.
- `deploy/wingman.service` and `deploy/apache-wingman.inc.conf`: reviewed configuration examples, not automatically installed.

## Install on AlmaLinux

Copy `dist/wingman-server/` to a temporary directory on the server. As root, create a dedicated system account and the destination directories, then copy the supplied files:

```sh
useradd --system --home-dir /opt/wingman --shell /sbin/nologin wingman
install -d -m 0755 /opt/wingman /opt/wingman/releases /var/www/wingman
install -m 0755 wingman-relay /opt/wingman/wingman-relay
cp releases/* /opt/wingman/releases/
cp -R web/. /var/www/wingman/
install -m 0644 wingman.service /etc/systemd/system/wingman.service
systemctl daemon-reload
systemctl enable --now wingman
curl --fail http://127.0.0.1:8787/healthz
```

Skip `useradd` if the account already exists. Keep binaries and releases owned by root; the relay only needs read access.

Include the supplied Apache fragment **inside your existing HTTPS virtual host for this domain**. It does not create certificates or replace your other virtual hosts. Verify `proxy_module`, `proxy_http_module` and `proxy_wstunnel_module` with `httpd -M`. Keep any existing HTTP-to-HTTPS redirect.

On an enforcing SELinux host, allow Apache's reverse-proxy connection and label the nonstandard release directory for HTTP reads:

```sh
setsebool -P httpd_can_network_connect 1
semanage fcontext -a -t httpd_sys_content_t '/opt/wingman/releases(/.*)?'
restorecon -Rv /opt/wingman/releases /var/www/wingman
apachectl configtest
systemctl reload httpd
curl --fail https://wingman.rogiermaas.nl/healthz
```

The SELinux boolean permits Apache outbound connections; it does not open an inbound firewall port. `semanage` is provided by `policycoreutils-python-utils` if absent. If the path already has a custom label rule, adjust the existing rule rather than adding a duplicate.

Test with two Windows clients: enter names, let both clients connect automatically, enable Followable and verify live positions within 100 NM. Then test following with the intended aircraft. Linux execution, Apache/TLS routing and real two-pilot flight behaviour require validation on the actual server/simulators; loopback tests do not establish internet latency.

## Publish an update

Run `build-wingman.ps1 -Version 1.1.10` with the new release number on the Windows development PC. It rebuilds the app/MSI and signs the update using the existing publisher key. Upload the **versioned ZIP first**, update the installer and matching source in the public directory, then atomically replace `latest.json` in `/opt/wingman/releases/`. The public server bundle contains only the release selected by the manifest. Keep backups private. Do not change the embedded public key between releases.

The private key is stored outside this workspace at `%LOCALAPPDATA%\WingManPublisher\update-private.pem`. Back it up privately. Never put it on the web server. The relay cannot create trusted updates without it. The build intentionally refuses to overwrite a versioned ZIP; use a new version for changed builds.

Public source downloads are included as `web/WingMan-source.zip`. Upload the matching source archive whenever publishing a binary. To build from source without the owner's signing key, use `build-wingman.ps1 -SkipPublish` after installing .NET 10 SDK, Go, Python and WiX 4.0.6 plus `WixToolset.UI.wixext/4.0.6`. The app is licensed under GNU GPL version 3; keep the complete license and third-party notices with downloads. The MSI defaults to `%LOCALAPPDATA%\Programs\WingMan`, displays the GPL agreement, and offers a folder chooser. Choose a user-writable folder to retain updates without administrator prompts.

The app polls `/v1/update` every five minutes and also supports manual checking. The update helper downloads on a separate connection while following continues, verifies the publisher signature, size, SHA-256 and executable version, then requests a normal close. The current target/settings are saved **at close time**. It replaces the executable and checks startup; a startup failure restores the previous executable. Automatic following resumes only after an update, for the same aircraft/room/lead, with fresh telemetry and the normal autopilot checks. A normal launch or network reconnection does not automatically engage following. Updates replace the application EXE; the MSI remains the original installation/uninstall registration. A later MSI release performs a Windows Installer major upgrade.

## Operational limits

- Public discovery supports 128 online pilots. Offline identities expire after one hour; the total identity cache is bounded. A relay restart clears the roster; clients reconnect automatically, but following requires switching Follow user on again.
- No formation code is needed. Reusing a pilot identity requires its saved random secret. Display names are not Xbox authentication. Followable pilots share positions with nearby pilots and their followers. Unfollowable clients still send observer positions for proximity filtering; these positions are not forwarded.
- Own telemetry is sent at up to 10 Hz. Selected followers receive up to 10 Hz; nearby discovery is limited to 1 Hz within 100 NM. Guidance runs at up to 5 Hz, list refresh at 1 Hz. Displayed RTT measures the client-to-relay round trip, not total lead-to-follower delay.
- Pause, disconnection, stale data, large position jumps and follow loops are handled explicitly. Stopping following leaves the aircraft's last autopilot selections in place.
- The current follower holds a geometric slot behind the lead's current course. A 5 NM train is supported by chaining leads; it does not record and replay the exact route around every waypoint.
- Version 1.1.1 downloads the native SimConnect runtime only when a compatible installed copy is absent. Serve `web/runtime/msfs2024-1.7.3/` unchanged; the client pins the DLL SHA-256. Runtime redistribution proceeds on the project owner's reported confirmation from Asobo. The Microsoft SDK license accompanies the DLL on the server. Stage these files before publishing an application manifest. `tools/prepare-runtime.ps1 -SdkRoot <SDK folder>` prepares and verifies them.
- Publisher update signatures are separate from Windows Authenticode. No code-signing certificate was provided, so this MSI/EXE is not Authenticode-signed.

## Ship a SimConnect runtime with a WingMan release

The VPS timer `wingman-simconnect-catalog.timer` checks the official MSFS 2020 and 2024 SDK Core catalogs weekly. The oneshot service writes the latest package URLs, versions and HTTP validators to `/home/rogier/wingman-sdk-monitor/state/catalog.json` and logs changes in the journal. Finding a newer SDK identifies a candidate for binary comparison. It does not establish that the native DLL changed or that it works with both simulator versions.

Verify the exact unmodified x64 DLL with both simulators and retain its redistribution notice before preparing a public bundle. The existing SDK 1.7.3 fallback stays available to earlier clients. Run the publisher offline with the same publisher key used by the app updater.

```powershell
& ./artifacts/wingman-relay.exe publish-runtime -version <SDK-version> -source <SimConnect.dll> -license <MSFS-SDK-EULA.pdf> -out <new-staging-folder> -key <publisher-key> -verified-2020-and-2024
./build-wingman.ps1 -Version <WingMan-version> -RuntimeBundle <new-staging-folder>
```

Name the input license `MSFS SDK EULA.pdf` for the bundle build. The build verifies the embedded signed manifest and DLL using the published application before packaging the MSI or update archive. The archive retains its single `WingMan.exe` entry for compatibility with installed clients. The bundled DLL is written to a versioned per-user directory during startup.

To offer the same runtime independently of an app release, upload the `msfs2024-<SDK-version>` directory and its license to the application's public `runtime/` directory, then switch the signed `wingman-runtime.json` atomically. WingMan checks this URL weekly when automatic updates are enabled. It downloads into a versioned directory, validates the publisher signature and the DLL hash, and uses the newer copy at the next WingMan start. The private publisher key stays on the development machine. Existing SDK files and a manually selected runtime are preserved. Removing the public manifest stops new independent downloads. An app restart is required to change its loaded client DLL. MSFS can stay open.

Apache reference: https://httpd.apache.org/docs/2.4/mod/mod_proxy_wstunnel.html
SDK gamertag limitation: https://devsupport.flightsimulator.com/t/is-there-a-way-to-obtain-xbox-gamertag-via-simconnect-wasm/11860

## Optional diagnostics

The updated service unit creates a private systemd state directory below /var/lib/wingman. Use the -reports flag to enable POST /v1/diagnostics in this directory, outside the public web root. The existing /v1/ proxy covers this route. Keep Authorization headers out of logs and allow bodies up to 16 MiB. Omitting -reports disables the endpoint. Clients on an older relay can save locally instead.

A live connection receives a one-use report key. Reports must be a single flight.json ZIP member or plain JSON. The relay validates schema 1 or 2, the application version and 1 to 7,200 numeric rows. It writes only the normalized JSON to private files. The directory has a 100 MiB budget. Expired files are purged at startup, on write and during the scheduled sweep. Reports are eligible after 14 days.

Each row contains 24 columns in order.

| Columns | Values |
| --- | --- |
| 1–5 | Elapsed seconds, simulation rate, paused flag, control state (0 off, 1 active, 2 waiting), guidance (0 other, 1 capture, 2 follow, 3 ahead hold, 4 orbit) |
| 6–9 | Own GS and IAS in knots, own V/S in ft/min, throttle percent |
| 10–12 | Along-track, cross-track and vertical error in feet |
| 13–18 | Reported and derived lead GS in knots, sample count, window in seconds, rejected samples, RTT in ms |
| 19–24 | Proposed and selected IAS, proposed and selected V/S, AP and stall flags |

Missing numeric values use -99999. The server-issued pilot ID is separate from authentication and never appears in the report. It is stable for the same installation credentials and is optional on protocol 1. Clients hide the star if the relay does not provide this reference.

### Schema 2 cockpit events

Starting with 1.1.12, type 5 in both report formats keeps the eight original settings bits. In the same field (column 17), bit 8 marks a fresh stock 787 instrument packet. Bits 9–16 record HDG SEL, HDG HOLD, TRK, LNAV armed, VNAV armed, FLCH, V/S–FPA and ALT HOLD lamp values in order. These are observations. A zero can indicate an unavailable variable. Changes emit additional context events between one-second samples. The importer counts packets containing each indication. Counts do not measure duration or prove button presses.

Each numeric event starts with elapsed milliseconds, aircraft code and event type. Elapsed time is relative to the same start as the sample series. An unchanged panel is repeated after five seconds. Retention is limited to two hours, 90,000 events or 10 MiB of event JSON, whichever is reached first. An event records an observation or request, never proof that a particular physical control caused a change.

Aircraft codes are 0 generic, 1 Boeing 787-10, 2 PMDG 737-800, 3 PMDG 737 NG3, 4 Fenix A321, 5 other Fenix, 6 iniBuilds, 7 other 787, 8 unidentified 737, 9 A321 without recognised vendor. No aircraft title or livery is transmitted in this report.

| Type | Total columns | Values after the three-column header |
| --- | --- | --- |
| 1 | 15 | SimConnect selected IAS, Mach, heading, altitude, V/S, Mach mode, V/S mode, AP available, A/T arm, 787 arm, AP master, altitude lock |
| 2 | 33 | Fenix FCU values in the exact order of AirbusPanel.FenixTrace in AircraftControls.cs. Includes raw display, power, dashes, AP/ATHR, encoders, button counters, altitude scale, managed indications, speed/Mach and HDG/VS–TRK/FPA switches |
| 3 | 36 | PMDG speed, heading, altitude, V/S, speed blank, V/S blank, SDK model, pitch/roll/throttle control, then 23 MCP switch and annunciator bytes in SDK order, offsets 435 through 457 |
| 4 | 11 | A/T active, heading lock, IAS hold, Mach hold, FD1, NAV1, approach, flight level change |
| 5 | 21 | Indicated altitude, magnetic heading, Mach, TAS, AGL, on-ground flag, flaps, gear, barber pole IAS/Mach, proposed heading/altitude/Mach, settings mask, position/flight/selector ages in ms, paused flag |
| 6 | 14 | Resolved IAS, Mach, heading, altitude, V/S, Mach mode, V/S mode, availability, A/T armed, AP master, altitude hold |
| 7 | 9 | Sequence, axis, requested value, outcome, observed value, delay in ms |
| 8 | 5 | Numeric SimConnect exception code and follower output flag |
| 9 | 21 | iniBuilds panel values in AirbusPanel.Ini order in AircraftControls.cs |

Settings bits from low to high are speed, heading, altitude, V/S, route, assist, adaptive smoothing and read only. Axes 1 to 8 mean IAS, Mach, heading, altitude, V/S, AP, A/T and vertical mode. Outcomes are 0 sent, 1 fresh matching readback, 2 timeout, 3 dispatch failure, 4 superseded. Feedback is resolved by the normal control adapter. The extra PMDG [ON_SET subscription](https://docs.flightsimulator.com/msfs2024/html/6_Programming_APIs/SimConnect/API_Reference/Structures_And_Enumerations/SIMCONNECT_CLIENT_DATA_PERIOD.htm) feeds diagnostics only. [Fenix community mappings](https://hubhop.mobiflight.com/aircraft/msfs/fenixsim/a320/autopilot/) are hypotheses for evaluating add-on versions. Zero can also mean an unavailable local variable.

### Automatic diagnostic parts in 1.1.11

The welcome packet advertises `diagnosticParts` only when private report storage is enabled. An opted-in client uses its current report key for `POST /v1/diagnostics/parts`. The legacy one-use manual endpoint still accepts earlier clients. Keep the existing service flags and private directory. No database migration is needed. Roll back by restoring the previous service binary and manifest. New clients queue parts when an older relay lacks the capability.

The client seals a batch after ten seconds, 64 KiB of uncompressed rows or 3,000 rows. The queue has a 128 MiB budget, charged in 4 KiB blocks. The last 1 MiB is reserved for pending batches and closing. If gzip fails, the same numbered JSON part stays in the queue as a .json file. Both file types survive a restart and use the same receipt rules. It retries unconfirmed parts after reconnects and restarts. Missing responses back off up to two minutes. A valid receipt must match the random session and nine-digit sequence. The supported endpoint is the official HTTPS service, with localhost available to offline integration tests.

Uploads are paced at about 8 KiB/s in flight and 64 KiB/s after three seconds stationary on the ground with guidance idle. The relay round trip is checked before and during uploads. A live backlog, a gap over 2.5 seconds, a round trip of 180 ms or more, or a rise above the normal median by more than the greater of 40 ms and 60% pauses uploads for at least 15 seconds. Three good replies are required before sending. Active transfers are cancelled and retried with the same part number.

Upgrade the relay before publishing the 1.1.13 client. Schema 3 accepts gzip JSON (application/gzip) and raw JSON (application/json) with schema, version, session, part, final, samples and events. Both use the same validation and normalized gzip storage. Older servers reject uncompressed parts with 415 and the client retains them for retry. Numbering starts at zero. A final part may be empty. The relay validates the compressed and uncompressed limits of 256 KiB and normalizes the content before storage. Identical retries return 200, new parts 201 and conflicts 409. Storage budgets are 512 MiB for parts and 100 MiB for legacy files. Rotating older files is never used to make space before expiry.

| Event | Width | Payload after the original three fields |
| --- | --- | --- |
| 10 | 21 | Aircraft family index from FlightContext.cs, behind NM, right and above ft, min/max IAS, max Mach and V/S, smoothing count, circling AGL and IAS, manual cap, ceiling, last-course flag, pressure Pa, temperature K, stall speed and effective flap index |
| 11 | 22 | GS, IAS, V/S, track, true heading, throttle, lead range NM, reported and derived lead GS, lead track, V/S and throttle, desired GS, slot and range opening speed, IAS/Mach caps, remembered and fresh-panel flags |
| 12 | 12 | Lead sample age, transit and interval in ms, fast feed flag, accepted/rejected counts, active samples, span in seconds and turn flag |
| 13 | 6 | Gap reason, skipped row count, reserved |

Run `tools/diagnostic-import.py --directory PRIVATE_FOLDER --host SSH_ALIAS` from the developer PC over a trusted SSH connection. The optional `--remove-verified` deletes a remote file only after validation, atomic local storage, readback, digest verification and a second remote check. Use `--expire-reports` on the dedicated developer inbox to enforce the original 14-day window. Schedule every 15 minutes with a single running instance. Keep the inbox, SSH config and output outside the checkout and all public directories. Local analysis distinguishes incomplete sessions and gaps from confirmed responses. Web access logs are separate and may include connection addresses.

## Linux resource monitor

The example unit enables `-monitor /var/lib/wingman/monitor`. Without this option, monitoring is disabled. Install both the new unit and relay executable together. Keep the directory private and outside the public web root. No metrics URL is exposed.

Once per minute, the process writes one JSON line with the UTC time, connected pilot count, process CPU as a share of all cores, resident bytes and bytes per second received and sent through relay sockets. This includes HTTP and WebSocket traffic. Files served directly by the web server bypass those sockets. Separate host readings cover CPU (excluding idle and I/O wait), total and used RAM (total less available), and network rates across non-loopback interfaces. Virtual interfaces can count the same traffic more than once. These numbers represent different parts of the network and should not be added together. The relay keeps the current and preceding UTC day.

The updated importer uses the existing SSH session and reads only recent metrics after the last stored timestamp. It writes the most recent 24 hours to `server-monitor.json` and `server-monitor.html` beside `analysis.json`. Open the HTML file locally to see the last values and peaks. A gap represents missing samples. An older relay leaves the display waiting for measurements. No pilot names, network addresses or flight data appear in this history.
