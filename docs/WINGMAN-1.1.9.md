# WingMan 1.1.9

- **Auto-resume** keeps the selected pilot while the connection or sharing is interrupted and reacquires the same lead when fresh motion data becomes available.
- **AHEAD HOLD** keeps the follower on its current ground track and reduces speed after it overtakes the lead. Formation guidance resumes once the lead is far enough ahead on a compatible course.
- Close formation guidance responds more closely to changes in the lead's groundspeed and small altitude differences. The smoothing control accepts as few as three samples.
- The maximum airspeed follows the MSFS redline when available. **Manual max** replaces it with the chosen IAS and Mach caps. The minimum IAS remains configurable. The clean-speed advisory uses measured IAS and flap position. Climb rate reduction due to limited power requires high throttle.
- The position graphic centers the follower. Height and lateral offsets use feet, with limits of 2,000 ft in each direction. Both window sizes show the app version and update status.

The Windows app uses relay protocol 1. The existing SimConnect 1.7.3 fallback remains available.
