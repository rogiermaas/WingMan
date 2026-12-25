# WingMan 1.1.22

Click the selected pilot's aircraft type for live aircraft status.

- Fenix A32x clients read the external light switches locally. NOSE shows TAXI or T.O., NAV & LOGO shows the selector and STROBE shows AUTO when selected. The switch setting does not guarantee a powered lamp. An unavailable panel falls back to MSFS.
- PMDG NG3 clients report both runway turnoff switches and both flap gauges when fresh SDK data is available. The LE FLAPS indicators take precedence over a contradictory zero slat reading. MSFS extension percentages and flap gauge positions are different measurements.
- The optional panel word travels with fresh shared exterior data. Previous clients can still exchange motion and ground data. No changes to cockpit controls or native multiplayer models.

Sources include the installed PMDG NG3 SDK, [Fenix switch documentation](https://support.fenixsim.com/hc/en-us/articles/12466468901135-Example-of-How-to-Bind-Switches-Knobs-and-Buttons-on-FenixSim-Aircraft-to-External-Hardware) and [Microsoft SimVars](https://docs.flightsimulator.com/msfs2024/retail/programming-apis/simvars/aircraft-simvars/aircraft-system-variables/).
