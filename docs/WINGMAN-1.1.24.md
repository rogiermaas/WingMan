# WingMan 1.1.24

## Route recovery

Once Route is engaged, WingMan can use Formation while recording a replacement trail. It keeps the requested spacing and resumes Route as soon as the track covers that distance. Initial route recording still waits for the requested length. Signal loss still pauses commands until fresh motion returns for the same pilot. Auto-resume must be enabled to resume after a full outage.

## PMDG 737 NG3 speedbrakes

In the simulator, Speed and Auto AP / A/T / V/S together enable automatic braking. WingMan checks both thrust levers and uses actual closure to anticipate arrival. With sustained excess speed and idle thrust it requests 50%, then FLT DET only if the first position is confirmed and the aircraft is still too fast. It verifies handle position and both wings. A confirmed brake cycle permits moderately faster catch-up on straight, level legs within the existing speed limits.

WingMan eases automatic V/S if FLT DET is insufficient. Moving the lever manually takes priority. Disabling Speed or assistance releases WingMan control. Automatic deployment is inhibited with the lever armed, gear down, flaps beyond 1, at or below 3,500 ft AGL, at or below 200 KIAS, with approach selected, during large banks, or without fresh feedback. Check the lever after a simulator or connection failure. No ground deployment or UP command is used.

The 737-800 live test measured handle travel of 59.13% at the half detent and 76.44% at FLT DET. Both spoilers returned to zero after DOWN. These are measurements from one PMDG installation. The automatic trigger, release and route recovery were tested with replayed values and simulated traffic. Other aircraft retain their existing controls.
