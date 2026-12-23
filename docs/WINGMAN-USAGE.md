# WingMan — Fly together

Install WingMan.msi on Windows 10/11 x64. Start WingMan from the Start menu. It connects to MSFS automatically and retries every five seconds if the simulator is unavailable. WingMan finds a compatible SimConnect.dll automatically. If none is available, it downloads the unchanged SDK 1.7.3 runtime from the WingMan server and verifies its pinned SHA-256 before installing. It uses the SDK folder (normally `C:\MSFS 2024 SDK\SimConnect SDK\lib`); if that folder is protected or contains an incompatible DLL, it preserves the existing file and uses `%LOCALAPPDATA%\WingMan\MSFS 2024 SDK\SimConnect SDK\lib` instead. The selected path is stored in HKCU. Manual selection remains under More settings. No separate .NET installation is required.

An installer or auto-update built with an approved runtime bundle includes the SimConnect DLL. WingMan stages this DLL on startup in a versioned per-user directory. With automatic updates enabled, WingMan also checks weekly for a separately published runtime from the WingMan server. It validates the publisher signature and DLL hash before staging it. A newly staged DLL can be used after restarting WingMan while MSFS stays open.

WingMan starts in English. Open the down arrow and click the flag next to **English**. Choose **English**, **Nederlands**, **Deutsch** or **Français**. The language changes immediately. You can switch while flying without changing your pilot or flight settings. WingMan saves the choice under `HKCU\Software\WingMan\Language`. The offline HTML preview saves its own choice in the browser.

The Windows interface uses Microsoft Edge WebView2. Basic controls remain available if the runtime is missing. The title bar follows System, Dark or Light. Drag the logo, the WingMan name or an empty part of the top bar to move the window. Click the version to check for updates. Use **−** to minimise or **×** to close. WingMan allows resizing without maximising. A solid, upright pin keeps WingMan on top. Click it again to release the window.

Choose one of the three icons next to the pin.

- **Full** puts pilots beside the radar. You can still hide the list independently.
- **Narrow** keeps the radar and sliders. Click **Pilots** to pick someone or **Back** to return. The four settings tabs keep controls within reach.
- **Compact** shows flight status, follow controls and pilot instructions. Choose either of the other icons to return.

Drag an edge to resize. Full and Narrow use extra height for the radar and pilot list. Compact adjusts its height automatically. WingMan stops at the size needed for the controls. Settings, pilot instructions and longer dialogs make room as needed. Use the arrows to page through long lists or messages. With the list or dialog focused you can also use Page Up and Page Down. Press Tab to see keyboard focus.

On exit, WingMan remembers the monitor, position, view, each view’s size, the pilot list and whether settings were open. If the screen is unavailable, the window opens on the primary display. Restoring a view never starts a flight. Windows stores this layout under `HKCU\Software\WingMan\WindowLayout`.

Click **ⓘ** beside a setting for help. Hover over a toolbar control or focus it and press **F1** for details. To hide tips and info buttons, open the down arrow and turn off **Tips & info**. This choice is saved as `ShowTips`. General help remains available with **?** or **F1**, including **About Dev mode**.

1. Open **Pilot name**, enter a display name and save. WingMan connects to the relay automatically and reconnects after interruptions. MSFS does not supply the local Xbox gamertag.
2. **Pilots & traffic** lists connected WingMan pilots by name. **In app** means they are connected but you have no current position for them. They may still be loading MSFS, outside your range or keeping their aircraft private. Empty fields fill in when fresh flight data arrives. Select a **Live** lead within 100 NM. Use **+ Live MSFS** or **+ All MSFS** to include simulator traffic. Scans run every five seconds. The down arrow opens more settings including **Scan MSFS**.
3. Enable **Followable** to let others choose you. When it is off, your name is still visible to connected pilots. The relay still receives your position to find nearby aircraft. Other pilots cannot see it through WingMan. The bar shows followers and their range when data is fresh. On an updated relay, the star beside a pilot saves their installation ID as a favourite. Favourites appear first and survive display-name changes.
4. Choose **Formation** for a preset or adjust the sliders. **Behind** is in 0.1 NM steps. The sliders move 10 ft at a time through 500 ft and 50 ft at a time up to 2,000 ft on either side. Press 0 on a focused slider to centre it. Zero Behind with lateral offset places you alongside.
5. Select the axes to manage. Check the aircraft's AP, speed and heading modes, then choose **Follow user**. This requires fresh aircraft data, a compatible cockpit and at least 500 ft AGL at 1×.

### Want to fly yourself?

Open the down arrow and turn on **Read only**. Pick a pilot and click **Preview flight**. You fly the aircraft. WingMan sends no control commands.

Look for **You fly** below the button, even in Compact. The values are targets for the position you chose. Speed is in knots (IAS) or Mach. HDG is magnetic heading. ALT is altitude in feet. V/S is feet per minute. A plus means climb and a minus means descend. For example, **260 kt · 032° · 12,000 ft · +530 ft/min** suggests climbing towards 12,000 feet at 530 feet per minute.

Choose **Speed**, **Heading** and **Altitude** to show the values you need. Altitude includes V/S. If flight data goes stale, the values disappear. Click **AP** next to **Relay** for more details.

To let WingMan fly, stop the preview, turn off **Read only** and click **Follow user**. Read only resets when you close WingMan. You can use Dev mode without it.

### When the cockpit needs you

During automatic following or setup, look below the button for a flashing amber **Pilot action**. It tells you which control to check. For example, the stock 787 may show **Press the heading knob to select HDG SEL** if WingMan detects HDG HOLD. The prompt clears when WingMan reads HDG SEL. Aircraft differ in the feedback they provide. Always check the active mode on the flight display.

If the label says **Follow stopped**, check the cockpit and click **Follow user** when ready. Completing that step alone does not restart a stopped flight. With reduced motion enabled, the instruction stays steady.

### Check AP and V/S

The button next to **Relay** shows the autopilot (AP) and vertical speed mode (V/S) separately. Green means on. Red means off. A grey dash means the reading is missing, unavailable or more than three seconds old. A selected climb rate does not mean V/S is active. Click the button to see aircraft details. This does not change any cockpit setting.

## Formation and route

**Follow route** under **Formation** follows the recorded ground track through bends. Behind is measured along that track. Lateral offset uses the direction at the earlier point. Height remains relative to the current lead altitude. For an air train, select the pilot immediately ahead and set the desired spacing, for example 5 NM. WingMan waits for enough route history. A jump or gap over two seconds breaks the track. Stop guidance before changing modes.

The lead is in the centre of the dial. Yellow marks you, the dashed square is your requested position, and the green line shows the recorded route. The open circle projects ten seconds of relative movement. It disappears during turns, unstable conditions, slow closure and accelerated flight. Clicking **N ↑** switches to your own ground track up.

**Slot ETA** uses the slower of the horizontal and vertical arrival estimates. A tilde marks a planned vertical rate. A dash means a reliable estimate is missing. Click the time for details. **Not lined up yet** means you would pass beside the square at your current speed and direction. **Gap not closing** means you are approaching the square at less than 2 ft/s or moving away. Check the status beside the follow button to see whether guidance is active.

Click the **gap change** below the ETA to see why the ten-second forecast is hidden. WingMan can still show how fast the gap is changing while it records a route. The lead speed check compares two readings for the same aircraft. You can fly faster or slower than the lead.

**No 737 MCP data** means WingMan cannot read your autopilot panel. There is nothing to confirm in WingMan. For a PMDG 737, check that SDK data sharing is enabled and restart the simulator after your flight. Verify the panel values before using automatic control.

The rate indicator warns when the simulation is running at any rate other than 1×. WingMan never changes the clock. In steady, nearly level flight with both aircraft at least 10,000 ft AGL, the rate button can estimate a manual 2× segment from 10 NM, or 4× from 30 NM, if course and closure allow. Times are real seconds assuming the lead remains at 1×. The accelerated display counts down to 5 NM before the slot. Return to 1× and check the modes before restarting guidance. At 2× or 4× your position goes to the relay only for discovery.

**Flight analysis** shows time within 150 ft horizontally and 50 ft vertically of your selected slot. Orbit time is tracked separately. The chart retains 90 recent horizontal error samples. Session analysis and the route are cleared from memory on exit.

## Controls and limits

**Auto AP / A/T / V/S** is optional. On an explicit start WingMan can request AP, arm autothrottle for speed control and request vertical speed for height matching, checking cockpit feedback before proceeding. Arming alone does not ensure active speed control. Confirm the modes in the aircraft. WingMan can move the selected altitude to allow a height correction within the configured ceiling and adapter limit. Normal ALT capture is allowed. Unconfirmed commands stop guidance. WingMan does not perform takeoff, terrain avoidance or landing.

PMDG 737 NG3 needs SDK data broadcast. Other PMDG families are unsupported. Experimental Fenix and iniBuilds integrations require usable FCU data and selected modes. The iniBuilds A350 uses custom buttons and standard selector events with feedback. Other variants may need different events. First check a new aircraft in **Read only**. Pilot-set limits are stored by aircraft title and adapter.

Changing offsets or output checkboxes applies immediately without stopping a valid follow. Switching **Follow user** off (or pressing Escape) stops further autopilot commands and lets you select another pilot. The last settings remain in the aircraft. Sharing continues independently. You may lead and follow simultaneously, but circular follow chains are refused.

**Missing lead data** normally pauses commands or ends following. With **Auto-resume** and **Follow route** both off, **Last course** can continue an established WingMan follow on estimated data for at most 45 seconds. This is off by default. A predicted position cannot account for changes since the last sample.

**Auto-resume** suspends control during telemetry loss and resumes the same lead as soon as fresh, usable motion and autopilot data are available. A WingMan lead that disconnects or turns sharing off stays selected while WingMan waits for that pilot to return. Clicking **Cancel resume** during the wait cancels the request. An aircraft or target change, a switch between IAS and Mach, or an unsupported command requires a new follow request.

**Circling a grounded lead:** set **Above / Below** to a positive height and turn Follow user on. **Behind NM** becomes **Radius NM** and WingMan circles clockwise around the lead, following their location if they taxi. Your own aircraft must still be airborne at least 500 ft AGL. Height is relative to the lead's elevation; choose enough clearance for nearby terrain, because WingMan does not provide terrain avoidance. The Right offset is retained but disabled during the circle. **Circle IAS** is under the down arrow. Choose a fixed circling speed, including below the normal following minimum; configure flaps yourself. The active speed ceiling still applies. Until you choose a value, circle speed defaults to your following minimum plus ten knots. The choice is saved in the Registry, applies immediately, and does not change normal following speed limits. The calculated minimum circle radius decreases as your actual airspeed falls. A radius too small for current speed/wind widens automatically, with the actual radius shown in status and compact view. The size calculation assumes a nominal 20-degree turn; the aircraft's autopilot bank limit and response still affect the actual path. When the lead takes off, circling continues while the initial airborne samples establish motion, then the saved formation offsets apply automatically. Landing switches back to circling if Above / Below is positive; otherwise following stops with an explanation. Setting Above / Below to zero or negative during a circle also stops outputs. Optional Last course mode retains the last circle centre; own-telemetry, pause and command-confirmation checks remain active. This mode uses the lead's WingMan telemetry, not unreliable ground flags from the local multiplayer map.

**Circle below lead height:** in More settings, enable the checkbox and choose 500–20,000 ft AGL in 100 ft steps. When the lead is at or below this height, WingMan circles at that height above the terrain beneath the lead, temporarily ignoring Above / Below. It returns to following once the lead is above the threshold plus 100 ft and airborne motion is established. This requires the lead to send AGL telemetry (WingMan 1.1.7 or newer); missing height is explained rather than guessed from MSL altitude. It is off by default. Grounded leads use their ground elevation, so they also work with the selected height. This is not terrain avoidance or automatic landing; your own aircraft must still remain at least 500 ft AGL.

WingMan uses the upper redline reported by MSFS with a small buffer. Some aircraft supply a dynamic redline. **Manual maximum** starts off and lets you use your own **Max kt** and **Mach cap**. Those values also provide a fallback when MSFS reports no usable redline. **Max kt** is in indicated airspeed. **Mach cap** is a fraction of the local speed of sound. The lower equivalent ceiling applies in either selector mode. The main screen shows the effective cap and its source. A warning appears in **Messages** when your aircraft has reached the cap and the lead keeps pulling away for five seconds.

**Min kt** remains the selected minimum for following. The SDK provides design stall speeds for clean and full-flap configurations. The lower speed-tape band depends on the aircraft. WingMan only shows the clean-speed advisory when the flaps are up and measured IAS has remained below the reference for several seconds.

Heading writes are at most once per second, in steps up to five degrees. The speed selector normally moves by up to 3 kt or Mach 0.01 per second and can respond twice as fast to a difference of at least 8 kt along the course of the lead. WingMan can select the maximum directly when catching up from far behind. A smoothing setting of 3 uses a shorter position history.

With automatic V/S enabled, WingMan monitors indicated airspeed against the current speed selector. When the aircraft is near full throttle and losing speed, WingMan reduces climb rate in 200 ft/min steps and checks the response. It increases climb rate gradually as speed recovers. At the configured low-speed margin WingMan holds zero V/S. A simulator stall warning commands zero V/S immediately when WingMan is already controlling that mode.

**Hide list** hides only nearby aircraft. **Compact** reduces the entire window. Simulator contacts can include AI aircraft. Name-only and stale contacts cannot start a follow.

**Auto smoothing** selects 3, 5, 8 or 12 position samples using range bands at 0.5, 2 and 10 NM with a 10% margin. Turns use at most five. Slow sources retain at least three measurements. A separate recent history checks ground speed.

Far behind, WingMan requests faster catch-up within the active speed ceiling. It gradually reduces the speed difference as it approaches the chosen spacing, accounting for current closing speed and aircraft response lag. For example, following at 4 NM from 100 NM away means closing 96 NM, then matching the lead's speed at the requested slot. The former fixed +40 kt catch-up cap was removed in 1.1.5. The speed ceilings and your aircraft's actual performance can still prevent catching a faster lead.

If you overtake the lead, **AHEAD HOLD** keeps your current ground track and reduces speed within the configured range. WingMan returns to the formation slot once the lead is far enough ahead on a compatible course. If the lead has turned away, the status asks you to reposition. Take over manually as needed for separation.

WingMan checks for updates every five minutes. With automatic updates enabled, a new release starts a 60-second countdown next to the new version number in the status bar. **Update now** starts immediately. **Skip for now** suppresses that release for this session. Click the version to check manually. Downloads leave the application running. After verification, the updater replaces the executable and restarts WingMan. Only a previously active WingMan lead can resume, with matching aircraft, connection and usable data. Restart information is consumed once and expires. A normal launch never starts following. Changing the pilot name stops guidance and reconnects. Preferences and favourites are stored in `HKCU\Software\WingMan`. Update files are staged in `%LOCALAPPDATA%\WingMan\updates`. WingMan checks for leftover update files on exit.

## Nearby pilots and ground services

The pilot list shows a small amber triangle when a pilot reports an older version of WingMan. Hover over the triangle for their version. An unmarked pilot may use a client or relay that does not report versions. WingMan sends its version once when joining a room so the relay can include it in that room's pilot list.

On the ground, select a nearby WingMan pilot and click their ground status. The map works without GSX. Both pilots need sharing enabled and a compatible relay. Both must be on the ground, at normal simulator speed and at most 45 kt. Two updated clients exchange ground data within 4 NM. WingMan adds vehicles gradually within 2.5 NM and removes them beyond 2.8 NM. Older clients use the previous 1.5 NM range. You do not need to follow anyone. The relay shares service indicators, parking, jetway state and nearby vehicle types, model names, temporary IDs and relative positions.

To see matching vehicles in MSFS, install GSX Pro separately via the [FSDT Universal Installer](https://www.fsdreamteam.com/products_gsxpro.html). It includes Couatl. Keep the GSX package linked to your simulator. **Read only** keeps the map and prevents WingMan from placing vehicles. WingMan checks for the same bridge in local scenery. Its local state may differ from the other pilot. This release never operates a jetway.

Open **Traffic diagnostics** to check local GSX data and the vehicle package. The time in milliseconds measures how long it took to receive the first usable GSX data. This check also runs after restarting WingMan for an update. A package link cannot guarantee that every vehicle is available. These checks stay on your PC.

## Diagnostics and privacy

**Messages** shows up to 150 recent messages from this session. Compact technical event logs are separate JSONL files under the application's logs directory or the local WingMan data directory. They can contain identifying information. They are never uploaded automatically. WebView2 stores its browser profile under the local WingMan data directory.

At startup WingMan removes its own closed session logs after 14 days. It allows up to 30 days for logs without a normal end marker or with an error near the end. This leaves saved exports, open files and the Dev mode queue alone.

### Dev mode

Turn on **Dev mode · auto-send** under the down arrow. The switch sends diagnostics to the WingMan developer now and on future flights. It starts off, including on upgrade from 1.1.10. Turn it off to stop sharing and erase unsent data. Already received reports cannot be recalled.

Each pilot records their own cockpit. No lead is required. Open **ⓘ** to check panel reception, queued data or save recent samples. A PMDG 737 needs its NG3 SDK broadcast. Panel reception does not verify control. Try one selector at a time when checking a new aircraft.

WingMan saves a small part every 10 seconds or sooner. It tries gzip first. If compression fails, it sends the same data as ordinary JSON over HTTPS. It sends these parts through the official relay. Live traffic comes first. If your connection slows down, uploads wait. They speed up when you park. A private queue under `%LOCALAPPDATA%\WingMan\diagnostic-parts` keeps unconfirmed parts through updates. The limit is 128 MiB. WingMan warns at 96 MiB and reserves 1 MiB to finish recording. If the queue fills, new measurements pause. Old parts stay until the server confirms receipt or you turn Dev mode off. Recording resumes as space becomes available. A crash can lose the current unsaved interval. The optional local copy covers up to two hours of recent flight and panel data. It stays on your PC.

Reports include the app version, aircraft family, settings, flight and cockpit readings, selected lead motion, timing, responses and faults. A random recording number groups the parts. Reports omit names, pilot IDs, coordinates, IP addresses and raw files. Web access logs record the connection IP separately. The developer collects reports over SSH. Verified imports are removed from the relay. Reports expire after 14 days.

Discovery is public. Followable broadcasts your name and aircraft telemetry (including position and throttle position when available) to nearby WingMan pilots and your selected followers. When Followable is off, your position still goes to the relay to find nearby pilots, but is not forwarded to other pilots. Names are supplied by users and are not verified Xbox identities.

Server: https://wingman.rogiermaas.nl/
