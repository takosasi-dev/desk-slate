# DeskSlate security

[日本語](security.ja.md) | English

DeskSlate gives a tablet a way to act on the PC. Tablet buttons can open apps on the PC, send keys, run scripts, type text and move the mouse. This document covers what that makes possible, how to stop it, where administrator rights and a driver are used, and where the earthquake data comes from.

DeskSlate is a work in progress. The mechanisms below are covered by automated tests. Real key injection, approving and running scripts, blocked apps and emergency stop were checked on real hardware in the version before the redesign (0.1.0), but not yet in this one.

## Contents

1. [What DeskSlate guarantees](#1-what-deskslate-guarantees)
2. [What a paired tablet can do](#2-what-a-paired-tablet-can-do)
3. [How to stop it](#3-how-to-stop-it)
4. [Not recommended for games](#4-not-recommended-for-games)
5. [Sensor readings use administrator rights and a driver](#5-sensor-readings-use-administrator-rights-and-a-driver)
6. [Where the earthquake data comes from](#6-where-the-earthquake-data-comes-from)
7. [Outgoing connections](#7-outgoing-connections)
8. [What is not kept](#8-what-is-not-kept)
9. [Tablet permissions and signing](#9-tablet-permissions-and-signing)
10. [Accepted risks](#10-accepted-risks)

## 1. What DeskSlate guarantees

| Rule | Details |
|---|---|
| Paired tablets only | Traffic uses TLS (1.2 or later). The first pairing works only over USB: you compare a 6-digit number shown on both the PC and the tablet and allow it on the PC. The PC stores only the SHA-256 of each tablet's token. The LAN listener is closed by default |
| Actions live only on the PC | The tablet only sends "the ID of the button pressed", "a volume value", "scanned text" and "finger movement". What to open, which keys to send and which script to run are looked up from the PC's settings only. Values from the tablet are never used as paths, commands, arguments or URLs. The tablet receives each button's label, color, symbol and picture plus the values shown on screen; never the kind or content of an action, the location of an exe or picture file, or a script (see "What is sent to the tablet" below) |
| Risky actions are off by default | Key actions, type-text actions, script actions and power actions do nothing until you turn them on in the PC's Safety page (type-text is turned on with "Use key actions", power with "Use power actions"). Text typed on the tablet is typed on the PC only while "Use key actions" is on; its line breaks, tabs and Enter need "Allow Enter in text typed on the device", and viewing the PC clipboard on the tablet needs "Let the device view the PC clipboard" (both off by default) |
| Scripts run only as approved | The SHA-256 is recorded at approval and recomputed right before each run; if it differs, the script does not run. Only the arguments registered with it are passed. Scripts never run as administrator (if DeskSlate itself runs as administrator, scripts are not started). One at a time, with a timeout. This covers the "Run script" action; a `.bat` or similar registered under "Open file" skips the approval and runs through its Windows association (the edit page says so, and a script dropped on the board becomes a "Run script" button that is not approved yet) |
| Strangers get very little | While LAN is on, a peer that has not authenticated can send frames of up to 64 KiB only, for 10 seconds in total, over at most 8 connections per address. Anything beyond that is closed |
| URLs are restricted | "Open" accepts only `http://` and `https://` URLs and uses only the `open` verb |
| No repetition | No key repeat, no timed repetition, no macro recording. A key action sends at most 4 steps per press. The one exception is the multi-action, which runs up to 8 registered actions once each, in order (each wait at most 5 seconds, no nesting, the gate re-checked before every step). The other is the key dial, which sends the registered keys once for each 12 dp the finger moves (at most 30 times a second; it stops when the finger stops, and nothing repeats on a timer). The no-repetition rule is relaxed only by these two |
| Power is lock and sleep only | There are no shutdown, restart or sign-out actions |
| The main app is not administrator | `DeskSlate.App.exe` does not ask for administrator rights (`asInvoker`). The only administrator process is `DeskSlate.SensorHost.exe`, which only reads temperatures and fans (off by default) |
| The PC can stop it | Emergency stop and apps that never receive input. Both can only be released on the PC |
| A restore loosens nothing | Restoring a backup of the settings leaves emergency stop, the permissions and blocked apps on the Safety page, how to connect, features on and off, and pairing as they are now. Every script approval is removed |

### What is sent to the tablet

The PC sends only the following to the tablet.

| What | When | How to stop it |
|---|---|---|
| Button labels, colors and symbols, and marks for buttons that work while held, dials, buttons with a long-press action and folder pages (not what the actions do) | On connecting and when the panel changes | Turn the Panel feature off |
| Notices to switch the screen and to go back (only the ID of the page; the name of the app in front is not sent) | When an app chosen under "Apps that show this page" comes to the front, and when you leave it. While "Go back when you leave the app" is on for any of them, also when the tablet connects | Remove the app from that list. While "Auto" is off on the tablet, the notices are ignored |
| App icon pictures (96×96 PNG, up to 64 KiB each) | When an "Open" button uses "App icon" as its symbol, and for the mixer strips. Only the picture; the exe location is not sent | Change that button's symbol; turn the Mixer feature off |
| Pictures you chose as button symbols (PNG shrunk to at most 192×192, up to 64 KiB each; not the name or location of the original file) | When a button uses that picture | Change that button's symbol |
| Button values and lit/unlit state (time, CPU, memory, monitors, mute state, now-playing title, whether an app is running, timer and counter values, the time left of a sound, the volume or balance of a dial, the state and elapsed time of OBS buttons, the time and number of saved replays) | Every second, only what changed | Set the button's "Show a value on the button" to None. For timers, counters, sounds, dials and OBS buttons, delete the button |
| Now playing (title, artist, cover art as a JPEG of at most 256 px on the long side and 64 KiB) and the playback position | When the Panel feature is on and the song changes | Turn off "Show now playing on the device" on the Status page (on by default) |
| Text on the PC clipboard (up to 4,096 characters) | Only when "Show the PC clipboard" is pressed on the tablet | "Let the device view the PC clipboard" on the Safety page (off by default) |
| Dashboard values (for a weather tile, also the name you gave the place), mixer app names and volumes, earthquake data, notice texts | While connected, on change or every second | Turn the feature off |
| Title, text and number of external tiles (from files written by your own tools; the file location is not sent) | When the dashboard has such a tile | Turn off "Use external tiles" |
| Names of the available playback devices, volume preset names with the playback device each one switches to (not the device IDs, nor the volumes inside a preset), and whether the microphone is muted | With the mixer state | Turn the Mixer feature off |
| How loud the master and each app are right now (a number from 0 to 255 only, never the sound itself) | Only while the tablet shows the mixer | Turn off "Show moving sound levels" on the tablet, or turn the Mixer feature off |

Never sent: the kind and content of actions (what to open, keys, text to type, script paths and arguments), the location of exe and picture files, script output.

## 2. What a paired tablet can do

Whoever holds a paired tablet (or software misbehaving on it) can do the following.

| Feature | What becomes possible |
|---|---|
| Panel "Open" | Open the apps, files, folders and URLs registered on the PC. If the file is a script or a program, it runs |
| Panel "Keys" (if turned on) | Send the registered key combinations to the app in front. Depending on that app, this can delete, close or send things |
| Panel "Key dial" (if "Use key actions" is on) | Keep sending the registered keys to the app in front as the finger slides |
| Panel "Type text" (if "Use key actions" is on) | **Type** the registered text (up to 1,000 characters; line breaks are sent as Enter) **into the app in front**. If a terminal is in front, text containing a line break is the same as typing and running a command |
| Panel "Multi-action" | Run up to 8 registered actions (open, keys, text, script, power and so on) one after another. Each action inside is re-checked by the rules for its kind (on/off, apps that never receive input, emergency stop) |
| Panel "Close an app" | Ask the windows of the registered exe to close. What happens to unsaved work is up to that app (some close without asking) |
| Panel "Play a sound" | Play the registered sound file at the registered loudness and output. If that output is a virtual audio cable, the people on a call hear it too |
| Panel "Media", "Volume and mic" | Play, pause, change volume, mute. Lean between the voices of a call and everything else (this only lowers the volume of apps, never above what it was). Switch the sound output to a registered device. Toggle the microphone mute (which can also turn your microphone on during a meeting) |
| Panel "Power" (if "Use power actions" is on) | Lock the PC or put it to sleep. Sleep interrupts unsaved work, downloads and calls |
| Panel "OBS" (if "Control OBS" is on) | Start and stop the stream or a recording, switch scenes and mute inputs, as registered. **It does not ask first, so a wrong tap can start or cut a stream** (making the button work only on a long press helps) |
| Panel "DeskSlate" | Open a tab on the tablet, or turn on emergency stop (it cannot turn it off) |
| Panel "Script" (if turned on) | Run approved scripts with the rights of the user running DeskSlate. Whatever that user can do, a script can do (delete files, send data out, and so on) |
| Mixer | Change per-app volume and mute. Switch the sound output (Windows' default playback device). Toggle the microphone mute (which can also turn your microphone on during a meeting). Apply a volume preset saved on the PC (this also switches the default playback device) and undo it. Add the current volumes to the PC's settings as a new preset (up to 8; the tablet names it) |
| Scan "Type" | **Type** a printable ASCII string (up to 256 characters) plus Enter or Tab **into the focused field**. If a terminal is in front, that is the same as typing and running a command |
| Scan "Clipboard" | Replace the clipboard contents (up to 4,096 characters) |
| Pad "Text": type on the PC (if "Use key actions" is on) | **Type** text written on the tablet (up to 1,000 characters) **into the app in front**. If "Allow Enter in text typed on the device" is also on, line breaks and tabs (up to 20 in total) and a final Enter can be typed too. If a terminal is in front, that is the same as typing and running a command |
| Pad "Text": put on the PC clipboard | Replace the clipboard contents (up to 4,096 characters) |
| Pad "Text": view the PC clipboard (if "Let the device view the PC clipboard" is on) | Show the PC clipboard text (up to 4,096 characters) on the tablet. **Copied passwords and the like appear on the tablet as they are** |
| Now playing (the strip below the panel and the large song view) | Send play/pause, next and previous, and jump within the song. This keeps working while a blocked app is in front, because DeskSlate then asks the app that plays the song directly (no keys are sent) |
| Photos | Put JPEG files into the photo folder (up to 20 MiB each) |
| Pad | Move the cursor, click, scroll, press keypad keys. The app in front can be operated with the mouse and keypad |

In other words, treat a paired tablet as **part of a keyboard plus a mouse, in addition to the registered button actions**. Typing and the pad in particular can operate the app in front regardless of what is registered.

What it cannot do:

- Specify what to open, which keys to send, or which script to run. The PC accepts nothing but the ID of a registered button.
- Change button actions. The tablet never receives them, so it cannot even see what is registered.
- Use a "Run script" button to run a script that is not approved or that changed after approval.
- Run anything as administrator.
- Reach a window running as administrator with keys, text or mouse input (Windows blocks it; see also section 10).

Things to keep in mind:

- **If you lose the tablet, unpair it right away on the PC's Status page.** Until you do, it can still connect.
- **Do not scan barcodes or QR codes from unknown sources in "Type" mode.** A QR code can hold any string. If a terminal or an important input field is in front, that string and Enter get typed. Use "Clipboard" for unknown codes, or add your terminal to "Apps that never receive input".
- When you leave your desk, turn on emergency stop or lock the PC.
- Turn on key (including type-text), script and power actions only when you need them.
- **When you register text that ends with a line break as a "Type text" action, think about what will be in front.** If a terminal is in front, the text runs as a command. In other important windows (a send box, for example), Enter may mean "send".
- **A multi-action runs several actions from a single press.** If you turn on emergency stop partway, it stops before the next step, but steps already run are not undone. When you mix in risky actions (scripts, power, text that ends up sending something), pay attention to the order and the waits.
- A power "Sleep" button can be pressed from the tablet at any time. Do not turn power actions on for a PC where sleeping would cause trouble.
- **"Allow Enter in text typed on the device" is as strong as running commands on the PC from the tablet.** Turn it on only when needed, and add your terminals to "Apps that never receive input".
- **While "Let the device view the PC clipboard" is on, text copied from a password manager and the like appears on the tablet when "Show the PC clipboard" is pressed there.** Turn it off before handing the tablet to someone else.

## 3. How to stop it

There are two stop mechanisms. Both can only be switched on the PC; the tablet cannot release them.

### Emergency stop

- How to toggle: the hotkey (default `Ctrl+Alt+P`, changeable on the Safety page), "Stop input" in the tray menu, or the switch on the Status and Safety pages.
- While it is on, **every operation** from the tablet (buttons, volume, typing and clipboard, photos, pad) is refused. Only the dashboard keeps updating. The exception is the "Stop operations" button, which can still be pressed (it only stops things).
- If you put a "Stop operations" button on the tablet's panel, the tablet can stop things too. Only the PC can resume.
- Turning it on releases every held key and mouse button.
- Every tab on the tablet shows "Control from this tablet is stopped on the PC." and the Panel, Mixer, Scan and Pad tabs are dimmed.
- The state is saved in the settings, so it stays on after the PC app restarts.

### Apps that never receive input

- On the Safety page, type an exe name or pick one from "Add from running apps".
- While a listed app is in front, **key actions, type-text actions, media actions, typing, the pad and text typed on the tablet** are refused. The tablet shows "Not sent to this app". Actions inside toggles and multi-actions are refused by their own kind as well.
- Only the now-playing controls below the tablet's panel are not refused. Instead of sending a key, DeskSlate asks the app that plays the song directly through Windows' media controls (nothing reaches the app in front).
- "Open", scripts, volume and mic, power, clipboard (put and view) and photos are not refused (they do not deliver keys or mouse input to the app in front). "Bring to front if running" on an "Open" button only brings a window forward; it sends no keys.
- When the exe name of the app in front cannot be read (protected processes and so on), DeskSlate errs on the side of stopping.
- As soon as a listed app (or an app whose exe name cannot be read) comes to the front, every held key and mouse button is released.
- Key actions and multi-actions re-check the app in front at every step; typing checks once, when it starts; type-text actions re-check before every character.

### Other ways

- On the Status page, each feature (panel, mixer, dashboard, scan, pad) can be turned off. Tabs for features that are off are not shown on the tablet, and their operations are refused.
- With "Use key actions", "Use script actions" and "Use power actions" off on the Safety page (the default), those buttons do nothing ("Use key actions" also covers type-text actions).
- Quitting DeskSlate with "Exit" in the tray menu stops everything. On exit it stops running scripts, releases held keys and buttons, and removes the USB port forwarding.

## 4. Not recommended for games

Using DeskSlate while playing games is not recommended.

- To anti-cheat software, key and mouse injection (`SendInput`) looks the same as automation or cheating tools. DeskSlate cannot take responsibility for account bans or other consequences.
- The driver used for temperature and fan readings (PawnIO) can make anti-cheat refuse to start a game just by being installed (see section 5).
- Put game executables in "Apps that never receive input". Turning on emergency stop before playing is the safe choice.

## 5. Sensor readings use administrator rights and a driver

Temperature and fan readings are off by default. Turning them on does the following.

- **It registers a process that runs as administrator.** Turning it on (and off) shows one UAC prompt and registers the task `DeskSlate.SensorHost` in Task Scheduler. The task starts `DeskSlate.SensorHost.exe` at sign-in **with highest privileges**.
- **It checks where the exe is.** If an administrator task started an exe that ordinary users can replace, the replacement would run as administrator. So the task is not registered when the exe or its folder can be written by anyone other than Administrators, SYSTEM or TrustedInstaller (or is owned by a regular user). To use it, put DeskSlate somewhere only administrators can write to, such as under `C:\Program Files`. The pipe reader is also limited to a user account SID.
- All SensorHost's own code does is read sensor values with LibreHardwareMonitorLib and write one line to a named pipe every 2 seconds.
  - Only the user who registered the task can read the pipe.
  - It takes no commands from the pipe (it reads nothing).
  - It does not use the network.
  - It writes no files.
  - It does not change hardware settings and does not control fans.
  - This describes SensorHost's own code. What happens inside LibreHardwareMonitorLib (for example, whether it writes files) has not been checked yet.
- The main app does not become administrator. Only the main app receives operations from the tablet, so there is no path from the tablet to administrator rights.
- **It uses a driver (PawnIO).** Motherboard fans and voltages, Intel CPU temperatures and similar readings are only available through the kernel driver PawnIO. A kernel driver runs at the deepest level of the PC, so decide carefully whether to install it.
  - **DeskSlate does not bundle, install or remove PawnIO.** Users install it themselves from its publisher.
  - Without it, every temperature and fan tile shows "The driver (PawnIO) is not installed".
  - Games with anti-cheat may refuse to start just because PawnIO is installed.
- When you no longer need it, turn the switch off to remove the task. Whether to remove PawnIO is your decision.

## 6. Where the earthquake data comes from

**Base safety decisions on announcements from the Japan Meteorological Agency (JMA).** DeskSlate's earthquake display is for reference only. Reports can be missing or late, and it can be hard to notice that they stopped arriving.

### Source

- Earthquake data comes from the [P2P Quake](https://www.p2pquake.net/) (P2P地震情報) JSON API v2. It is based on JMA announcements; DeskSlate does no calculation or prediction of its own.
- Only "earthquake information" and "Earthquake Early Warning (warning level)" reports are received. There are no Earthquake Early Warnings at forecast level, no tsunami information, no maps, and no arrival-time or intensity calculations.
- DeskSlate opens one live WebSocket (`wss://api.p2pquake.net/v2/ws`) and fetches the history once per connection (`https://api.p2pquake.net/v2/history`). Reconnection waits start at 5 seconds and double up to 300 seconds.
- It is off by default. Turning it on shows a confirmation that DeskSlate connects to the P2P Quake server, does not save what it receives, and that safety decisions should be based on JMA announcements.
- The tablet tiles always show the source line 「情報: P2P地震情報(気象庁の発表を元にした情報。無保証)」 ("Source: P2P Quake (based on JMA announcements; no warranty)").

### Earthquake Early Warnings are for reference only

- The P2P Quake API specification says that using its Earthquake Early Warning (warning level) data as an actual early warning is not recommended, and that reports may be missing and are not redelivered.
- For that reason, DeskSlate's banner reads 「緊急地震速報(警報) time epicenter 参考の情報です」 ("for reference only"). The banner appears only on the tablet; there is no PC notification or sound. Drill and test reports do not produce a banner.
- Decide how to protect yourself from official channels that carry JMA announcements, such as TV, radio and mobile emergency alerts.

### Reading of the terms of use

As read on 2026-11-25, the P2P Quake terms for secondary use (https://www.p2pquake.net/secondary_use/) said the following. This is the author's reading, and the terms can change; check the original text yourself.

- The data can be used free of charge, commercially or not, and secondary use is allowed. No wording was found that forbids including it in a published app.
- There is no required format for crediting P2P Quake. Attribution is required for JMA information up to 2021-04-04 (stating that it is JMA information) and when using Geospatial Information Authority of Japan maps (DeskSlate uses no maps).
- They take no responsibility for damages and do not guarantee accuracy.

## 7. Outgoing connections

Only these three make outgoing connections, and only when you enable them.

| Destination | When | What |
|---|---|---|
| P2P Quake | While "Show earthquakes" is on | As in section 6 |
| [Open-Meteo](https://open-meteo.com/) (weather) | Every 30 minutes while "Show weather" is on, a place is set and there is a Weather tile (after failures, 1 to 30 minutes apart). A place search is sent only when you press "Search" | Latitude and longitude rounded to 2 decimals (about 1 km). For a search, the text you typed and the display language. The name you gave the place, details about this PC and identifiers are not sent |
| Monitor targets | Targets you registered on the Monitors page | TCP connection, HTTP GET, ping, file modification time |

- HTTP monitors send GET only. They carry no credentials (headers, cookies, user names or passwords in the URL), do not read the body, follow at most 3 redirects, and never turn off TLS certificate validation.
- Weather goes only to `api.open-meteo.com` and `geocoding-api.open-meteo.com`; this cannot be changed. Redirects are not followed and at most 256 KiB of a reply is read. As with any web request, the service can see the IP address you connect from. Open-Meteo is free for personal, non-commercial use.
- There is no update check, no usage reporting and no crash reporting.

### OBS on this PC

Only while "Control OBS" on the Settings page is on (off by default), DeskSlate connects to OBS inside this PC (`127.0.0.1`). Only the port number can be changed; it cannot connect to OBS on another PC.

- It can only start and stop the stream, recording, replay buffer and virtual camera, pause recording, save a replay, switch scenes and mute inputs.
- The OBS password is stored in the settings under Windows protection (DPAPI; only this user on this PC can read it). It is never shown on screen, written to the log or sent to the tablet.
- A button pressed while OBS is not connected is refused. It is never kept and run later.
- The tablet connects over USB (port forwarded by adb) or the LAN (only when turned on). It never connects over the internet.

## 8. What is not kept

- The log records only the kind of action and its result (for example `button script ok exit=0`). It never records the opened target's path, key contents, typed text, barcode contents, clipboard or photo contents, script output, or anything after `?` in a monitor URL. Text typed on the tablet, PC clipboard text, now-playing titles, window titles and the content of external tiles are not recorded either (only counts and lengths; for external tiles, the file name and the result of the check).
- Script output is kept only in memory, in "Run history" on the PC (last 20 runs). It disappears when DeskSlate exits.
- The kind of each operation from the tablet, the name of its button or app, and its result are kept only in memory, in "Recent actions" on the PC's Status page (last 50). Scanned barcodes, typed text, clipboard contents, photos and song titles are not included. The list disappears when DeskSlate exits.
- Photos are kept only in the photo folder. Interrupted photos are deleted.
- Earthquake and weather data is not saved. The weather location (rounded coordinates and the name you gave it) is stored in plain text in the settings file. The log never records the weather location or the names of OBS scenes and inputs.
- While the voice/game balance dial is leaning, the settings file holds the exe name and original volume of each app on the side being lowered (hidden apps and system sounds too), marks that tell apart different apps or sounds with the same exe name (never the folder itself) and the ID of the playback device (so the volumes can be put back if DeskSlate stops halfway). They are removed once the volumes are back. The entry of an app that was closed while lowered stays until the app makes sound again and gets its volume back (beyond 128 entries, the oldest are dropped). None of this is written to the backups of the settings.
- Monitor addresses are stored in plain text in the settings file (`%APPDATA%\DeskSlate\settings.json`). Do not register URLs that contain secrets. Exported panel files contain the targets and script paths as they are. **Text registered for "Type text" is also stored in plain text in the settings file and in exported files. Do not register passwords.**
- Backups of the settings (`%APPDATA%\DeskSlate\backup\`, up to 10) hold the same plain text as the settings file. Things you delete from the settings stay in them until newer backups push them out. If you registered a secret by mistake, delete it from the settings and then delete the backups in that folder too.

## 9. Tablet permissions and signing

- The tablet app asks for four permissions: `INTERNET`, `ACCESS_NETWORK_STATE`, `CAMERA` and `VIBRATE`.
- In addition, a library (androidx.core) automatically adds `io.github.takosasidev.deskslate.DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION`. It is a signature permission held only by this app and grants nothing to other apps, so it is kept by the author's decision.
- The camera is open only while the Scan tab is shown.
- The tablet keeps only the paired PCs and its screen settings. The history of scanned barcodes (last 20), the dashboard charts (30 minutes) and a photo that the PC has not saved yet are kept in memory only.
- The current APK is a **temporary build signed with a debug key**. There is no way yet to tell an official build from its signature. Install only builds from this repository's Releases or ones you built yourself.

## 10. Accepted risks

The following cannot be prevented by design, so avoid them in how you use DeskSlate.

- Whoever holds a paired tablet can press every registered action and operate the PC with typing and the pad (section 2).
- If an approved script calls other files, changes to those files are not detected. Keep them in a place only you can write to.
- Keys and mouse input do not reach windows running as administrator, and DeskSlate cannot tell (the tablet shows success).
- How injected keys and mouse input reach the lock screen while the PC is locked has not been checked yet. Turn on emergency stop when you leave.
- Monitor addresses are stored in plain text in the settings file.
- DeskSlate does not check who wrote an external tile. Any software that can write to that folder (running with that user's rights) can show any text on the tablet. It cannot make the PC do anything.
- It can be hard to notice that earthquake reception has stopped. Tiles show "Not receiving", but do not use the display for safety decisions.
