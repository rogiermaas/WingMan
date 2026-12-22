# WingMan 1.1.14

- **Flight display** keeps position and height times in place. A dash means a reading is unavailable. Click the ETA or gap change to find out why. Check the status beside the follow button to see who is flying.
- **Lead tracking** checks speed against several seconds of movement, filters backward jumps and accounts for differences in position timestamps. Brief corrections can preserve a verified route. Gaps longer than two seconds still break the trail.
- **Turns** use a short look ahead on the recorded route. In formation, WingMan anticipates a consistent turn. Close crossings retain the heading hold.
- **737 cockpit** shows when panel data is missing, including during route recording. PMDG automatic control still requires a working SDK connection. The new steering logic was tested in a simulator model. Live handling with your specific add-on may vary.
- **Dev mode** distinguishes interrupted data, rejected positions and empty panel packets. Connection recovery avoids repeated technical messages. English, Dutch, German and French are included.

See the [pilot guide](WINGMAN-USAGE.md) for details.
