# WingMan 1.1.16

- Short gaps in reception keep the pilot, aircraft, distance and current ground scene visible for up to 20 seconds. **Last known** marks delayed data. WingMan keeps this information in memory only. It cannot start a follow or supply autopilot commands.
- Existing vehicles wait in place until fresh data arrives. They disappear when the timeout expires, either pilot stops sharing, or the aircraft leave the ground service area. The ground map is easier to read in all four languages.
- The relay refreshes nearby ground positions twice per second when both pilots qualify. Flight guidance retains priority over discovery and ground traffic.
- WingMan recovers its clock after a delayed ping and checks for two-way communication. It reconnects automatically with a short initial delay and longer pauses after repeated failures.
