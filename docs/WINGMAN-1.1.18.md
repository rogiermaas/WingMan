# WingMan 1.1.18

## At the gate

- Enable **Followable** on both PCs. Select a nearby WingMan pilot and click their ground status to see their gate, services, vehicles and jetway information. You do not need to follow the pilot.
- Ground data is only exchanged when both pilots are on the ground at normal sim speed and up to 45 kt. Two updated clients prepare the scene within 4 NM and add vehicles in small groups inside 2.5 NM. They keep the scene until 2.8 NM to avoid flicker. Older clients keep the 1.5 NM range.
- Only observed vehicles are shared. WingMan sends short movement updates between complete snapshots. Close vehicles update more frequently. A missing operator livery can use the same local model in its default colours.
- With compatible local scenery, WingMan compares the reported jetway with the bridge at the same physical position. The local bridge may still be free. This release shows jetway status and never connects or disconnects a bridge.
- Install GSX Pro separately via the FSDT Universal Installer for the matching 3D models. **Read only** keeps the map. **Traffic diagnostics** checks the GSX package and the local Couatl connection, including custom ports. No GSX models or Couatl software are supplied with WingMan.

## Other changes

- Hover over an amber triangle to see which pilot reported an older version. Clients before 1.1.18 do not report their version.
- On startup WingMan removes completed local session logs after 14 days. Interrupted sessions or logs with recent errors have a 30-day retention period. Active files, exports and queued Dev reports are preserved.
- The interface is available in English, Dutch, German and French. The relay continues to accept existing protocol 1 clients.
