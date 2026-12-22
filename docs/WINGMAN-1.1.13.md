# WingMan 1.1.13

- **Title bar** matches the selected theme. Drag the logo or an empty space to move the window. Use the minus sign to minimise or the cross to close. The pin stands upright and fills in when WingMan stays on top.
- **Pilots & traffic** shows connected WingMan pilots even before they load a flight. **In app** means no current position is available to you. The row changes to **Live** when fresh data arrives.
- **Your window** reopens on the same screen in compact, normal or expanded view. WingMan also remembers whether the nearby list was visible. The view falls back to the primary screen if needed.
- **Tips & info** adds small ⓘ buttons next to settings, including Smoothing. Turn them off under the down arrow. You can still open **?** or use **F1** for help. English, Dutch, German and French are available.
- **Read only** keeps the **You fly** guidance visible in Compact during **Preview flight**, as in [1.1.12](WINGMAN-1.1.12.md).
- **Dev mode** can keep up to 128 MiB of unsent parts through restarts and updates. If compression fails, WingMan sends the same data over HTTPS as ordinary JSON. A full queue pauses new measurements. Turning Dev mode off clears pending uploads.
- **Server operators** can monitor CPU, memory, network traffic and the number of connected pilots in a private local dashboard. Upgrade the relay and its service unit before releasing the Windows client.

See the [pilot guide](WINGMAN-USAGE.md) and [deployment guide](WINGMAN-DEPLOYMENT.md#linux-resource-monitor).
