# WingMan 1.1.20

## Gate and jetway detection

- WingMan can now find the airport and read jetway status directly from MSFS when GSX provides no airport code. GSX service messages and vehicles still depend on GSX.
- A parked pilot can appear as **At gate** when the parking position and heading match one gate in the scenery. If the match is uncertain, WingMan keeps **Parked**. Gate labels can differ between scenery packages.
- WingMan can also identify the gate of an older client from its position. The pilot at the gate needs this update to share a previously missing jetway connection.
- A connection shown on the WingMan ground map describes the other pilot’s simulator. Automatic movement of the matching 3D jetway on your PC remains disabled.

## Arrival test

Use 1.1.20 on each PC, enable Followable and stay at normal sim speed. Select each pilot while parked. Check the gate indication before connecting the jetway. Connect and disconnect one jetway at a time and check the ground map on the other two PCs. A free local jetway can coexist with a connected one on the other PC.

Flight guidance and the relay protocol are unchanged. [Previous changes](WINGMAN-1.1.19.md)
