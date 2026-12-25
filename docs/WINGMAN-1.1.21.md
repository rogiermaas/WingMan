# WingMan 1.1.21

## Ground vehicles

WingMan also checks nearby GSX objects outside the vehicle category. On busy stands it keeps carts and vehicles ahead of towbars. If a white operator variant is missing it can try the same vehicle's installed base model. The number of visible crew and passengers depends on GSX, local model availability and the simulator. The existing caps of 12 people or equipment samples per sender and 48 simultaneous replicas per viewer still apply.

## Aircraft doors

Open Ground services to see green markers for open doors and grey markers for closed doors. Hover over a marker to see its index and opening percentage. Amber means the simulator reported a jetway contact without a usable opening percentage. The count excludes unknown readings. The aircraft outline is schematic.

WingMan reads up to 24 interactive points on the sending PC, including on Fenix aircraft. Each usable door has a position relative to that aircraft. Support depends on the add-on exposing these values. The client never opens a door. Both pilots need 1.1.21, ground sharing, a distance of at most 0.35 NM and speeds below 1.5 kt. Older clients keep their existing ground detail.

Vehicles at another pilot's stand now move and turn between measured positions. This also applies beyond half a nautical mile. A short playback delay (about 0.46 seconds) absorbs uneven packet timing. WingMan stops at the last known position when reports stop arriving.

The extra steps run on the viewing PC. They require no extra relay messages. Nearby moving vehicles can update up to 20 times a second. Distant vehicles update less often, and parked vehicles need no repeated position commands.

## Jetways

The ground map still shows connections reported by other pilots. A test at ESSA confirmed that placing a temporary A321 at the correct coordinates did not register it as parked at that stand. The simulator accepted the request but left the local jetway disconnected. Automatic 3D jetway control remains off.

A separate test using the MSFS developer parking tool connected a bridge to the second left door of a temporary passive A321 in 28 seconds. The helper was displaced by 7.3 m. This manual test does not provide automatic stand assignment in WingMan.

Flight guidance is unchanged. [Previous changes](WINGMAN-1.1.20.md)
