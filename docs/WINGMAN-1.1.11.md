# WingMan 1.1.11

- English is the default. Open the down arrow, click the flag and choose English, Nederlands, Deutsch or Français. WingMan remembers the language on this PC.
- **Dev mode · auto-send** is a single switch. Turn it on once to send flight diagnostics to the developer. It stays on through restarts and updates. No lead, exit prompt or separate upload button is required.
- Existing local-only Dev mode settings from 1.1.10 do not enable automatic sending. Save any current recording before upgrading from 1.1.10.
- Live traffic takes priority. WingMan pauses uploads when the connection slows down and sends more when you park.
- **Read only** now has a step-by-step example. Flight help explains the messages next to ETA and how to switch between flying yourself and letting WingMan follow.
- The information button shows panel reception, upload status and queued data. You can save recent samples separately.
- New recordings use compressed, numbered parts. If the relay is unavailable, the client stores unconfirmed parts locally and retries after reconnecting. Turning Dev mode off stops sending and clears unsent parts.
- New measurements cover flight settings, lead motion, sample timing and aircraft response. No names, pilot IDs, absolute coordinates or raw logs are included in these reports.
- The relay still accepts reports from 1.1.10. Flight guidance and relay protocol 1 are unchanged.

See the [pilot guide](WINGMAN-USAGE.md) and [validation notes](WINGMAN-VALIDATION.md).
