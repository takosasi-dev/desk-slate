# DeskSlate setup

[日本語](setup.ja.md) | English

DeskSlate is a work in progress. The features that actually act on the PC (key and mouse injection, volume, scripts, temperature readings, live earthquake data) have not been checked on real hardware yet. Read [security.en.md](security.en.md) before using it.

The PC app shows Japanese or English depending on the Windows display language (you can choose in Settings). Some texts that the PC generates for the tablet (earthquake tiles, monitor alerts) are Japanese only.

## Contents

1. [What you need](#1-what-you-need)
2. [Install the PC side](#2-install-the-pc-side)
3. [adb and USB debugging](#3-adb-and-usb-debugging)
4. [Install the tablet side](#4-install-the-tablet-side)
5. [Pairing](#5-pairing)
6. [Connecting day to day](#6-connecting-day-to-day)
7. [Connecting over the LAN](#7-connecting-over-the-lan)
8. [Start with Windows](#8-start-with-windows)
9. [Building the panel](#9-building-the-panel)
10. [Scanning and photos](#10-scanning-and-photos)
11. [Dashboard and monitors](#11-dashboard-and-monitors)
12. [Temperatures and fans (SensorHost and PawnIO)](#12-temperatures-and-fans-sensorhost-and-pawnio)
13. [Earthquakes](#13-earthquakes)
14. [Situations to watch for](#14-situations-to-watch-for)
15. [Where data is kept](#15-where-data-is-kept)
16. [Removing DeskSlate](#16-removing-deskslate)

## 1. What you need

| Item | Notes |
|---|---|
| PC | Windows 11 (x64). No administrator rights needed (only registering the temperature and fan reader asks for administrator approval) |
| Tablet | Android 7.0 or later. Without a camera (Scan tab) or vibration, the other tabs still work |
| USB cable | The first pairing works only over USB |
| adb | `adb.exe` from Android SDK Platform-Tools. Used to connect over USB |

There are two files to install (built by `tools\publish.ps1`; once a version is released they will be on [Releases](https://github.com/takosasi-dev/desk-slate/releases)).

| File | Content |
|---|---|
| `DeskSlate-v<version>-win-x64.zip` | PC side: the main app `DeskSlate.App.exe`, the temperature and fan reader `DeskSlate.SensorHost.exe` under `sensorhost\`, and the measurement tool `DeskSlate.Probe.exe` under `probe\`. The .NET 10 runtime is included, so you do not need to install .NET |
| `DeskSlate-v<version>-android.apk` | Tablet app |

## 2. Install the PC side

1. Right-click the zip and choose "Extract All". It can go under your own folders (for example, under Documents). However, to read temperatures and fans (section 12), it must be in a place only administrators can write to (for example `C:\Program Files\DeskSlate`). Moving it later means redoing "Start with Windows" and the firewall permission, so if you plan to use sensors, put it there from the start.
2. Start `DeskSlate.App.exe` in the extracted folder. The exe is not signed, so SmartScreen may ask for confirmation.
3. A window and a tray icon appear. The window's close button hides it to the tray; to quit, choose "Exit" in the tray menu.

Nothing is installed. Starting a second copy brings the running one to the front and the second one exits.

Pages in the list on the left of the window:

| Page | Content |
|---|---|
| Status | Connection, emergency stop, features shown on the device, paired devices (add and unpair) |
| Panel | Pages, buttons and actions; script approval; page switching rules; export and import |
| Mixer | Pinning rows to the top and hiding apps in the tablet's mixer |
| Dashboard | Pages and tiles, temperature and fan readings, earthquake display |
| Monitors | Monitor targets and their recent results |
| Scan and pad | Barcode delivery, key after the code, photo folder, cursor speed |
| Safety | Emergency stop and its hotkey, turning key, script and power actions on and off, apps that never receive input, run history |
| Settings | Port, USB and LAN, start with Windows, language |

## 3. adb and USB debugging

### Install adb

Either:

- winget: `winget install Google.PlatformTools`
- Download the Platform-Tools zip from the Android developer site and extract it anywhere

DeskSlate looks for `adb.exe` in this order:

1. `adbPath` in the settings file (skipped when empty)
2. Folders in the `PATH` environment variable
3. winget's default location (`%LOCALAPPDATA%\Microsoft\WinGet\Packages\Google.PlatformTools_*\platform-tools\`)

If it is not found, the bar at the top of the window says "adb was not found". If you extracted the zip yourself, add that folder to `PATH` or write the location of `adb.exe` into `adbPath` in the settings file (see [15. Where data is kept](#15-where-data-is-kept)).

### Enable USB debugging on the tablet

1. On the tablet, open Settings → About tablet (the name varies by model) and tap "Build number" 7 times. "Developer options" appears.
2. In Developer options, turn on "USB debugging".
3. Connect the tablet to the PC by USB. When the tablet asks "Allow USB debugging?", tap "Allow" (check "Always allow from this computer" to skip the question next time).

Until you allow it, the PC window says: On the device, tap "Allow" on "Allow USB debugging?".

While the tablet is connected by USB, DeskSlate forwards the port to the PC with adb (`adb reverse tcp:47816 tcp:47816`) and opens the tablet app. It removes the forwarding when it exits.

## 4. Install the tablet side

Either:

- From the PC (on a tablet that allows USB debugging):

```powershell
adb install -r DeskSlate-v<version>-android.apk
```

- On the tablet: copy the APK to the tablet, open it from a file manager, allow installing from unknown sources, and install it (where that setting lives depends on the Android version).

The APK is a **temporary build signed with a debug key**. Builds signed with the real key later will not install over it; when that happens, uninstall it, install the new one and pair again.

The app asks for four permissions: internet, network state, camera and vibration. The camera permission is asked the first time you open the Scan tab.

## 5. Pairing

The first pairing must be done over USB. Pairing does not work over the LAN.

1. On the PC's Status page, press "Add device". The remaining time is shown.
2. Connect the tablet by USB and tap "Add PC" in DeskSlate on the tablet.
3. A 6-digit number appears on both the PC and the tablet. Check that they match, then press "Allow" on the PC. If they differ, press "Deny".
4. The tablet shows "Added (PC name)." and the tabs appear.

- The PC remembers up to 10 tablets, but only one can be connected at a time.
- When you give away or lose a tablet, press "Unpair" for it on the PC's Status page. The tablet can also unpair the PC from its own Settings.
- If the tablet says "The PC's key has changed. Pair again.", the PC's key (`identity.bin`) has changed (for example after deleting the PC's data). Pair again.

## 6. Connecting day to day

- When the tablet is connected by USB, the PC opens the tablet app (`autoLaunchAndroidApp` in the settings file; on by default).
- Tap "Connect" on the tablet. With "Connect automatically on start" turned on in the tablet's Settings, it connects by itself when opened.
- If the connection drops, the tablet shows "Connection lost. Reconnecting…" and reconnects.

Tablet Settings:

| Item | Content |
|---|---|
| Switch panel pages to match the app in front | On by default. When an app listed in the PC's page switching rules comes to the front, show that page |
| Switch to the dashboard on alerts | On by default. When a monitor changes state or an Earthquake Early Warning arrives, move to that dashboard page. When off, only mark the tab |
| Vibrate when a button is pressed | On by default |
| Enter the address manually | Enter the PC's IP address when LAN discovery cannot find it |

## 7. Connecting over the LAN

The LAN listener is closed by default. If you only use USB, you do not need to do anything.

1. Pair over USB first.
2. On the PC's Settings page, turn on "Also connect over LAN" and save.
3. If Windows Firewall asks, allow **private networks** only. DeskSlate uses TCP 47816 (connection) and UDP 47816 (the tablet's discovery query). You can change the port with "Port" on the Settings page.
4. Put the tablet on the same network and tap "Connect". The tablet tries USB → the last address → the manually entered address → LAN discovery, in that order.

- The PC answers discovery queries only from paired tablets.
- Traffic is TLS and only paired tablets with the right key can connect. Even so, on school or office networks, check first that you are allowed to use it.
- Do not use the LAN connection on public Wi-Fi.

## 8. Start with Windows

Turn on "Start with Windows" on the PC's Settings page and save. DeskSlate then starts in the tray only every time you sign in (it writes the value `DeskSlate` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). Turning it off removes the value.

If you move the folder, start `DeskSlate.App.exe` from the new place, turn this setting off and save, then turn it on and save again (otherwise the old location stays registered).

## 9. Building the panel

Buttons are edited on the PC only. The tablet cannot edit them.

1. On the Panel page, add a page and press an empty cell to create a button. Choose a label (up to 20 characters), a color, a symbol and an action.
2. There are eleven kinds of action.

| Action | Content | Default |
|---|---|---|
| Open | Opens an app, file, folder or URL (`http://` or `https://` only) with the Windows default association. Apps can get the arguments you registered | Available |
| Keys | Sends up to 4 steps, each a set of modifiers (Ctrl, Shift, Alt, Win) and one main key. Ctrl+Alt+Delete and Win+L cannot be registered. With "Hold while pressed" on, the set (only one) is held down for as long as the tablet button is held ("Try" on the PC presses and releases it once) | **Off** |
| Type text | Types the registered text (up to 1,000 characters, with at most 20 line breaks and tabs in total) into the app in front. Line breaks are sent as Enter and tabs as Tab. The interval is "Typing interval" on the Scan and pad page | **Off** (on with "Use key actions") |
| Media | Play/pause, next, previous, volume up, volume down, mute | Available |
| Volume and mic | Toggle mute and raise or lower (by 1 to 25) the master volume or an exe's volume; toggle the microphone (default recording device) mute | Available |
| Script | Runs a registered and approved `.ps1`, `.bat`, `.cmd` or `.exe` | **Off** |
| Power | Lock the screen or sleep (not hibernate). There is no shutdown, restart or sign-out | **Off** |
| Toggle | Runs two actions, A and B, in turn on each press. It moves to the other side only when the action succeeds, and the tablet button shows the current side's look (you can set B's label, color and symbol). A and B cannot be toggles or multi-actions | Depends on the actions inside |
| Multi-action | Runs the registered actions once each, top to bottom (up to 8, with a 0 to 5,000 ms wait after each step). Cannot be nested. Stops at the first step that is refused or fails | Depends on the actions inside |
| Go to page | Moves the tablet's panel to another page (even when "Switch panel pages to match the app in front" is off on the tablet) | Available |
| DeskSlate | Opens a tab on the tablet, or turns on emergency stop (only the PC can resume; this button works even while stopped) | Available |

3. Key, type-text, script and power actions do nothing until you turn on "Use key actions", "Use script actions" and "Use power actions" on the Safety page (the tablet shows "Stopped"). Actions inside toggles and multi-actions follow the switch for their own kind.
4. "Try" runs the action once on the PC, with the same emergency stop and blocked-app checks as a press from the tablet.
5. With "Show a value on the button", the tablet shows the time, CPU, memory, the now-playing title, a monitor's state (`OK` / `NG`) or a mute state (`MUTE` / `ON`) under the button's label, updated every second. It can be added to a button of any kind.
6. Some values also light up: mute state (while muted), monitor (while failing), now playing (while playing) and "App is running" (while a process of that exe exists). While lit, the button's frame glows on the tablet. On a toggle button, these values make the tablet show the B look while lit and the A look while unlit, and the side run on a press also follows the current state (B while lit). Example: a recording toggle with "App is running" set to `obs64.exe`.
   - For "App is running", type the exe name (for example `discord.exe`) or use "Pick from apps" to choose from apps that have a window. It shows no value text; it only lights up.

### App icon buttons (Make from an app)

1. Set the button's action to "Open" and its type to "App", then press "Make from an app". Apps that are running with a window are listed with their exe name and window title.
2. Pressing one fills in the target (the exe location), the label (only when empty: the exe name without its extension), the symbol "App icon" and "Bring to front if running". Apps whose exe location cannot be read (such as ones running as administrator) cannot be picked. You can also choose the target with "Browse" (then set the symbol to "App icon" yourself).
3. With "Bring to front if running" on, if a window of that app already exists, DeskSlate brings it to the front instead of starting the app again (no keys are sent; if Windows refuses, the taskbar button flashes). If there is no window, the app starts.
4. The "App icon" symbol can only be used on buttons whose action opens an app. It cannot be picked for other actions or for a toggle's B side.
5. Only the icon picture (a 96×96 PNG) is sent to the tablet, never the exe location. Apps whose icon cannot be read are shown without a symbol.

### Now playing

- While "Show now playing on the device" under "Features" on the Status page is on (the default), the title, artist and cover art of the song shown in Windows' media controls are sent to the tablet. A band appears above the tablet's panel with previous, play/pause and next (the band can be hidden in the tablet's settings).
- Like media actions, the band's buttons are refused while a blocked app is in front and during emergency stop.
- It can also be shown as the button value "Now playing" and as the dashboard tile "Now playing" (title and artist as text only).
- When turned off, nothing is sent to the tablet (and the song is no longer read).

### Typing on the PC from the tablet

With "Text" on the tablet's Pad tab, you can send text written with the tablet's keyboard or voice input to the PC.

- "Type on the PC": types into the app in front (up to 1,000 characters). Works only while "Use key actions" is on in the Safety page. Refused while a blocked app is in front.
- Line breaks, tabs and "Press Enter after typing" work only while "Allow Enter in text typed on the device" (off by default) is on in the Safety page. While it is off, text containing a line break is refused without typing a single character. Turning it on is the same as being able to run commands on the PC from the tablet, so turn it on only when needed. While "Use key actions" is off, turning on only this switch does not make typing work.
- "Put on the PC clipboard": up to 4,096 characters. No switch is needed.
- "Show the PC clipboard": appears on the tablet only while "Let the device view the PC clipboard" (off by default) is on in the Safety page. The PC clipboard text (up to 4,096 characters) is sent only when it is pressed. Copied passwords and the like appear too, so be careful.
- All of these are refused during emergency stop. The PC log never records the typed text or clipboard text (only the number of characters).

### Using power actions

- Turning on "Use power actions" on the Safety page asks for confirmation (a paired tablet will be able to lock this PC or put it to sleep). After that, a paired tablet can lock the PC or put it to sleep at any time.
- Sleep interrupts unsaved work, downloads, calls and so on. Do not turn it on for a PC where that would cause trouble.
- After locking, you get back in with the normal Windows sign-in. DeskSlate cannot unlock the PC.
- It works even when an app that never receives input is in front (no keys are sent). It does not work during emergency stop.

### Registering and approving scripts

- Only paths on this PC's drives (for example `D:\tools\backup.ps1`) can be registered. Network paths starting with `\\` and network drives mapped to a drive letter cannot.
- `.ps1` runs as `powershell.exe -NoProfile -NonInteractive -File <path> <registered arguments>`. The execution policy is not changed; if the policy blocks the script, the result is a failure with an exit code.
- `.bat` and `.cmd` run as `cmd.exe /d /c <path>`. Arguments cannot be registered, and paths containing `& | < > ^ % " , ; = (` cannot be registered (`cmd.exe` treats them as separators and may run a different file).
- Scripts run with the rights of the user running DeskSlate, never as administrator. If DeskSlate itself was started with "Run as administrator", scripts are not started and the result is a launch failure. Scripts run without a window, in the script's own folder.
- Only one script runs at a time. It is stopped after 60 seconds (`scriptTimeoutSec` in the settings file, 5 to 600).
- "Approve" shows the path, size, modification time and the start of the SHA-256 before approving. Read the script yourself before approving it. If the file changes after approval, it does not run and the tablet shows "Needs approval (on the PC)".
- Approval covers only the registered file itself. If the script calls other files (other scripts, settings, DLLs and so on), changes to those are not detected. Keep those files in a place only you can write to.
- Standard output and standard error appear only in "Run history" on the Safety page (the first 4,000 characters, last 20 runs). They are not saved to a file or sent to the tablet.

### Page switching rules

Under "Page switching rules" on the Panel page, add an exe name (for example `code.exe`) and a page. When that app comes to the front, the tablet's panel moves to that page.

You can also fill in the exe name with "Pick from apps". It lists the games and apps that are running with a window, front window first. Press one to put its name in the box, then choose a page and press "Add". Apps closed to the tray are not listed; type the name instead. Microsoft Store apps all appear as `applicationframehost.exe`, so they cannot each have their own page.

### Using it with Discord

1. On the Safety page, turn on "Use key actions".
2. On the Panel page, choose "Discord" in "Add from template" next to the page list. One page named "Discord" is added, along with a rule that moves to it when `discord.exe` comes to the front (no rule is added if `discord.exe` already has one). The buttons are Push to talk (F13, hold while pressed), Mute (F14), Deafen (F15), Mic, Discord volume up and down, and Discord mute.
3. In Discord, open User Settings, then Keybinds. Add Push to Talk, Toggle Mute and Toggle Deafen; for each, click the field that records the key, then press the matching button on the tablet (Push to talk, Mute, Deafen). F13 to F15 are not on ordinary keyboards, so they do not clash with other keys.
4. In Discord's Voice & Video settings, set the input mode to Push to Talk.

The names of Discord's settings can change between versions.

### Export and import

The panel (pages, buttons, actions and switching rules) can be exported to one JSON file. Importing replaces the current panel and marks every script as not approved. The exported file contains the targets and script paths as they are; check it before giving it to anyone.

## 10. Scanning and photos

Set these on the "Scan and pad" page.

| Item | Content |
|---|---|
| Barcode delivery | "Type": types into the focused field (like a USB barcode reader). "Clipboard": puts the text on the clipboard and types nothing |
| Key after the code | Enter / Tab / None |
| Typing interval | 0 to 50 ms (default 2) |
| Save photos to | When empty, `Pictures\DeskSlate`. Created if missing |
| Also put photos on the clipboard | After saving, also put the image on the clipboard |
| Cursor speed | 0.5 to 3.0 (default 1.0) |
| Reverse scroll direction | Off by default (content moves the same way as your fingers) |

- Only printable ASCII (letters, digits, symbols and space), up to 256 characters, can be typed. Codes with Japanese or other characters, or longer codes, are not typed and the tablet shows "Cannot be typed". Digit-only codes are sent as digit keys; others are sent as characters.
- Up to 4,096 characters can go to the clipboard.
- The same content is not sent again until 2 seconds after it was last seen (holding a code in view sends it once).
- Photos are converted on the tablet to JPEG (long side 2,560 pixels or less, quality 85) before sending. Up to 20 MiB per photo. The file name is `DeskSlate_<yyyyMMdd_HHmmss>.jpg`, with `_2` and so on added if the name is taken.
- Choose a photo folder that the user running DeskSlate can write to. Otherwise the tablet shows "Could not save".

## 11. Dashboard and monitors

- On the Dashboard page, create pages (up to 10) and add tiles (up to 24 per page). Tile kinds: Clock, CPU, Memory, Disk, Network, Battery, GPU, CPU temp, GPU temp, Fan, Monitor, Recent quakes, Early warning banner and Now playing.
- Values that cannot be read show "—" (for example, battery on a PC without one, or GPU on a PC that does not report it).
- While the tablet shows the dashboard, its screen stays on. To avoid burn-in, the whole view shifts slightly every 60 seconds.
- On the Monitors page you can add up to 20 targets to check from outside: TCP connection, HTTP GET, ping and file modification time. After the set number of failures in a row the target becomes "down"; one success brings it back to "up". State changes are reported to the tablet and the PC.
- **Monitor addresses are stored in plain text in the settings file.** Do not register URLs that contain secrets such as tokens (the log omits everything after `?` in a URL, but the settings file keeps it). HTTP monitors send GET only, carry no credentials and do not read the body. Addresses that contain a user name or password cannot be registered.
- When the PC wakes from sleep, all monitors go back to "unknown" and are checked again, and no alerts are sent for 30 seconds.

## 12. Temperatures and fans (SensorHost and PawnIO)

Temperatures and fan speeds are read not by the main app but by a small administrator process, `DeskSlate.SensorHost.exe`. It is off by default.

### Turning it on

1. Put the DeskSlate folder in a place only administrators can write to (for example `C:\Program Files\DeskSlate`). Copying there asks for administrator approval. Make sure the `sensorhost\` folder is next to `DeskSlate.App.exe`.
   - If an administrator task started an exe that ordinary users can replace, the replacement would run as administrator. So SensorHost refuses to register the task when the exe or its folder can be written by anyone other than Administrators, SYSTEM or TrustedInstaller (or is owned by a regular user). It cannot be registered from under Documents or the Desktop.
2. Start `DeskSlate.App.exe` from that folder. On the Dashboard page, under "Sensor readings", turn on "Read temperatures and fans". Press "Register" in the confirmation.
3. One administrator prompt (UAC) appears. Press "Yes" and DeskSlate registers a task named `DeskSlate.SensorHost` in Task Scheduler (starts at sign-in with highest privileges and restarts up to 3 times, 1 minute apart, if it stops).
4. Sign out and sign back in. SensorHost starts and the temperature tiles show values. Until then they show "Not running (sign out and back in)".

If you press "No" in UAC, or the folder does not meet the condition above, nothing is registered, the switch goes back to off, and "Administrator approval is required." is shown. Turning the switch off removes the task (this also asks for administrator approval).

### Install PawnIO (the driver) yourself

- Motherboard fans and voltages, Intel CPU temperatures and similar readings are only available through the kernel driver **PawnIO**. Which sensors can be read depends on the PC.
- **DeskSlate does not bundle, install or remove PawnIO.** If you want it, install it yourself from its publisher. Whether to install it, and on which PCs, is your decision.
- Without it, every temperature and fan tile shows "The driver (PawnIO) is not installed" (the current version shows no values even on PCs where some sensors could be read without PawnIO).
- Games with anti-cheat may refuse to start just because this driver is installed. Leave it off PCs you play games on, or check first.

### Seeing which sensors can be read

From an elevated PowerShell in the extracted folder, this lists the hardware and sensors and whether PawnIO is installed (read-only):

```powershell
.\sensorhost\DeskSlate.SensorHost.exe --probe
```

## 13. Earthquakes

Off by default. The data is about earthquakes in Japan.

1. On the Dashboard page, under "Earthquakes", turn on "Show earthquakes". A confirmation says that DeskSlate connects to the P2P Quake server, does not save what it receives, and that safety decisions should be based on announcements from the Japan Meteorological Agency. Press "Show".
2. Add the "Recent quakes" tile (the last 5 earthquake reports) and the "Early warning banner" tile.

- DeskSlate opens one P2P Quake WebSocket (`wss://api.p2pquake.net/v2/ws`) and fetches the history once per connection (`https://api.p2pquake.net/v2/history`). It receives only earthquake information and Earthquake Early Warnings (warning level).
- The server closes connections after about 10 minutes, so reconnecting is normal. After repeated failures, the wait between attempts doubles from 5 seconds up to 300 seconds. While disconnected, the tiles show 「受信できていません」 (not receiving).
- The Earthquake Early Warning banner appears on the tablet only, as 「緊急地震速報(警報) time epicenter 参考の情報です」 ("for reference only"), and disappears after 180 seconds by default (`quakeBannerSec` in the settings file, 30 to 600). A cancellation changes it to 「緊急地震速報(警報)は取り消されました」 (cancelled). No PC notification is shown.
- Reports can be missing or late. Do not use them for safety decisions ([security.en.md](security.en.md)).
- For development and testing, start DeskSlate with the environment variable `DESKSLATE_QUAKE_SANDBOX=1` to connect to the sandbox (a test server that replays past reports) instead of the live service.

## 14. Situations to watch for

| Situation | What happens / what to do |
|---|---|
| A window running as administrator is in front | Keys, text and mouse input do not reach it. Windows blocks it, and DeskSlate cannot tell that it did not arrive; the tablet shows success. Assume it does not work while an administrator window (an elevated terminal, Task Manager and so on) is in front |
| The app in front changes in the middle of a key action | The remaining steps go to the new app in front. The blocked-app check is repeated for every step |
| The app in front changes while a barcode is being typed | The remaining characters go to the new app in front. The blocked-app check is done once, when typing starts (stopping halfway would leave partial text). Do not touch other windows while it types |
| Typing into a field with Japanese (IME) input on | Digits and letters may go in as unconverted IME text (the same happens with USB barcode readers). DeskSlate does not change the input mode. Turn the IME off before typing |
| The PC is locked | How injected keys and mouse input reach the lock screen has not been checked yet. Turn on emergency stop before locking the PC when you leave |
| A barcode was read while the tablet was not connected | The tablet history shows "Not sent". It is not sent after reconnecting (so that old input does not suddenly appear) |
| The tablet app went to the background while a pad button was held | The tablet sends a release before stopping. If that does not arrive, the PC releases it after 1 second |
| Emergency stop was turned on while a key or button was held | Every held key and button is released |
| The connection dropped in the middle of a photo | The partial file (`.part`) is deleted; no broken photo is left in the folder |
| The port cannot be used | The window says "Port 47816 cannot be used". Change the port on the Settings page |
| The hotkey cannot be registered | Another app uses the same combination. Change it on the Safety page or use the tray menu |
| The settings file cannot be read | DeskSlate starts with default values **and with operations from the tablet stopped**, and keeps the old file as `settings.broken-<date-time>.json` |
| There is no audio device | The tablet's mixer shows "No playback device." |

## 15. Where data is kept

| Item | Location |
|---|---|
| Settings | `%APPDATA%\DeskSlate\settings.json` |
| The PC's key | `%APPDATA%\DeskSlate\identity.bin` (protected with DPAPI so only that user can read it) |
| Paired tablets | `%APPDATA%\DeskSlate\devices.json` (only the SHA-256 of each token is kept) |
| Logs | `%LOCALAPPDATA%\DeskSlate\logs\deskslate-<yyyyMMdd>.log` (a new file every 5 MB; deleted after 14 days) |
| Photos | "Save photos to" (default `Pictures\DeskSlate`) |

- Starting with the environment variable `DESKSLATE_DATA_DIR` puts settings and logs under that folder (useful for trying things without touching your real settings).
- Items not on any page (`adbPath`, `autoLaunchAndroidApp`, `scriptTimeoutSec`, `mixerPollMs`, `quakeBannerSec`) are changed by editing `settings.json` directly after quitting DeskSlate. Write `\` as `\\` in JSON (for example `"adbPath": "D:\\platform-tools\\adb.exe"`). Out-of-range values are reset to their defaults.
- The log records only the kind of action and its result. It never records the opened target's path, key contents, typed text, barcode contents, clipboard or photo contents, script output, or anything after `?` in a monitor URL.

## 16. Removing DeskSlate

1. If you used temperatures and fans, first turn off "Read temperatures and fans" to remove the task (this asks for administrator approval).
2. Turn off "Start with Windows" and save.
3. Choose "Exit" in the tray menu.
4. Delete the extracted folder, `%APPDATA%\DeskSlate` and `%LOCALAPPDATA%\DeskSlate` (deleting from under `C:\Program Files` asks for administrator approval). Photos stay in their folder.
5. Uninstall DeskSlate from the tablet.
6. If you installed PawnIO and no longer need it, remove it following its publisher's instructions (DeskSlate does not remove it).
