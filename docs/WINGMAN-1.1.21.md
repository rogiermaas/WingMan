# WingMan 1.1.21

## Ground vehicles

Vehicles at another pilot's stand now move and turn between measured positions. This also applies beyond half a nautical mile. A short playback delay (about 0.46 seconds) absorbs uneven packet timing. WingMan stops at the last known position when reports stop arriving.

The extra steps run on the viewing PC. They require no extra relay messages. Nearby moving vehicles can update up to 20 times a second. Distant vehicles update less often, and parked vehicles need no repeated position commands.

## Jetways

The ground map still shows connections reported by other pilots. A test at ESSA confirmed that placing a temporary A321 at the correct coordinates did not register it as parked at that stand. The simulator accepted the request but left the local jetway disconnected. Automatic 3D jetway control remains off.

Flight guidance, passenger animation and the relay protocol are unchanged. [Previous changes](WINGMAN-1.1.20.md)
