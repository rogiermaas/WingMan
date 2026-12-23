# WingMan 1.1.19

## Test at the gate

- Enable Followable on both PCs and use normal sim speed. For 3D objects, install GSX separately. WingMan does not distribute Couatl or GSX. Read only shows the map.
- This build reads the 160-byte jetway records measured at Dubai and retains support for complete 172-byte records. WingMan compares the reported bridge pivot with the local scenery. A bridge connected on the other PC may still be free on yours. Automatic docking is disabled by default.
- Two updated clients can share some passengers, ground crew and equipment within 0.35 NM while both aircraft are below 1.5 kt. Movement comes from each pilot's simulator. GSX settings stay local. Very fast boarding may skip people or animation frames. Up to 12 extra objects are shared per pilot, within 48 visible replicas overall. Vehicles take priority.
- The ground map uses the aircraft's heading while parked. Conflicting baggage direction reports are filtered. A separate low-priority relay queue keeps most scenery work off the flight data path. Busy connections may skip ground frames.
- Flight guidance is unchanged. Follow needs fresh data, normal sim speed and at least 500 ft AGL. Dev mode stays optional and sends numeric reports automatically.

## Dev mode

At the gate the report includes GSX and jetway status, relative door geometry, how many scenes were queued, received or rejected, and how many objects were shown. No pilot IDs, airport or stand names, absolute positions, simulator object IDs or GSX menus are sent in these new events.

Schema 3 event 14 is sent only to a relay advertising apronDiagnostics. After elapsed milliseconds, aircraft family and event type, the numeric fields are as follows.

| Index | Meaning |
| --- | --- |
| 3 | Flags for GSX ready, known airport, known local aircraft ID, fresh bridge data, stand known, exchange enabled, queue busy (bits 0 through 6) |
| 4–7 | Record size, bridge count, local bridge count, local stage mask (bit per stage) |
| 8–11 | Local door index and relative side, up and forward offsets in mm. Missing geometry is -99999 |
| 12–14 | Last queued service flags, vehicle and extra object counts |
| 15–17 | Frames queued with a bridge, incoming frames, rejected incoming frames |
| 18–21 | Fresh remote bridges, stage mask, local pivot matches, confirmed requests |
| 22–26 | Remote extra objects, replicas drawn, unavailable models, fresh scenes, skipped outbound frames |

Frame counters describe the last sampling interval. A queued frame is not an acknowledgement from the other PC. Sampling runs at most once per second while sharing ground scenes. Unchanged rows repeat after five seconds.
