# WingMan 1.1.8

- **Auto-resume** reacquires the same lead after telemetry loss. With it enabled, WingMan holds commands while data is missing and resumes after validating the lead's motion and the aircraft's autopilot state.
- Heading changes use the shortest turn, at most five degrees per write and one write per second. Normal IAS and Mach changes are also gradual. Distant catch-up can use the configured maximum immediately. The cap alert waits until the aircraft has reached the cap and the lead has continued to pull away.
- With **Automatic V/S**, WingMan reduces climb rate in steps while airspeed is falling and restores it gradually after recovery. An MSFS stall warning commands zero V/S when WingMan has control of that mode. With compatible clients, the relay forwards optional throttle position of the lead as an additional input.
- **Nearby aircraft** has three MSFS display modes, an independent list collapse button, and a relative-position graphic. Guidance notices appear in the separate **Messages** window.
- WingMan can stage a signed SimConnect runtime supplied with an approved release or published separately. This release uses a compatible installed runtime, with SDK 1.7.3 available as the existing download fallback. [SimConnect and deployment details](WINGMAN-DEPLOYMENT.md)

Relay protocol 1 remains compatible with WingMan 1.1.6 and 1.1.7. New telemetry fields are optional.
