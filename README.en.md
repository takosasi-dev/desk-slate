# DeskSlate

![DeskSlate banner: a tablet on a stand showing a 3x3 grid of glowing buttons, cabled to a PC](docs/hero.png)

Turns an Android tablet on your desk into a side panel for a Windows PC.

[日本語](README.md) | English

> **Work in progress.** The tablet app and the PC tray app are both in place. The parts that actually act on the PC (key and mouse injection, volume, scripts and so on) were checked on real hardware in the version before the redesign (0.1.0), but not yet in this one. Temperature readings and live earthquake data have never been checked on real hardware. See [Status](#status) for what has and has not been checked.

## Contents

- [Screens](#screens)
- [What it does](#what-it-does)
- [Status](#status)
- [Getting started](#getting-started)
- [Safety](#safety)
- [Building from source](#building-from-source)
- [Repository layout](#repository-layout)
- [Documents](#documents)
- [License](#license)

## Screens

| Tablet: Panel | Tablet: Mixer |
|---|---|
| ![Buttons in 3 rows and 5 columns. Lit buttons have a glowing frame. The strip below has the song, previous, pause, next and the master volume](docs/images/tablet-panel.en.png) | ![Faders for the master volume and each app, with level meters. Sound output and volume presets at the top, microphone mute on the right](docs/images/tablet-mixer.en.png) |

| Tablet: Dashboard | PC: Panel editor |
|---|---|
| ![Tiles with charts for CPU and network, the song, memory, clock, a monitor result and CPU temperature](docs/images/tablet-dashboard.en.png) | ![Page list on the left, a board that looks like the tablet in the middle, and the fields of the selected button on the right](docs/images/pc-panel.en.png) |

The names, song and values in these pictures are samples.

## What it does

DeskSlate is a pair of apps: one Android app (Kotlin, Jetpack Compose) and one Windows tray app (C# / .NET 10 / WPF). The tablet connects to the PC over USB (adb) or the LAN and has five tabs. Tabs for features turned off on the PC are not shown on the tablet.

| Tab | What it does | PC page |
|---|---|---|
| Panel | Press buttons you made on the PC to open apps, send keys, change volumes or run scripts. Control the music from the strip below | Panel |
| Mixer | Per-app volume and mute, sound output, microphone, volume presets | Mixer |
| Dashboard | Keeps showing PC values, monitor results, earthquakes and values from your own tools. Tap a tile for a chart of up to 30 minutes | Dashboard, Monitors |
| Scan | Reads barcodes with the camera and types them on the PC. Takes photos and saves them to a folder on the PC | Scan and pad |
| Pad | Touchpad and numeric keypad. Types text written on the tablet on the PC | Scan and pad, Safety |

**Panel**

- Button actions: open (app, file, folder or URL), key combinations, type registered text, media keys, volume and mic, scripts approved on the PC, lock and sleep, a toggle that runs two actions in turn, a multi-action that runs up to 8 in order, pick one of several at random, close an app, go to another page, and open a tab on the tablet or turn on emergency stop.
- Buttons can play sounds (a soundboard). Each sound has its own loudness and output.
- Timers, stopwatches and counters show their value large on the button.
- A volume dial changes the volume as you slide up or down on the button, and mutes when tapped. A voice/game balance dial leans toward the voices of a call or toward everything else. A key dial sends keys as you slide (zoom in and out, move along a timeline and so on).
- Buttons can control OBS: stream, record, replay buffer, scenes and mute (optional). When a replay is saved, the button shows the time and how many there are.
- A folder keeps another page inside one button.
- Buttons you use all the time can be pinned. On pages with the same rows and columns they stay in the same place, so you can press them without looking (they do not appear on a page that has another button in that slot).
- A button can hold a key down only while pressed (for example, Discord push to talk; see "Using it with Discord" in the [setup guide](docs/setup.en.md#using-it-with-discord)).
- Ready-made pages put the buttons in place for you: Discord, Recording (OBS), Sound, KANADE DAW, and "Try it out", which lets you try the newer kinds of button one by one. Buttons that send keys or control OBS work once you have allowed that on the PC (see "Ready-made pages" in the [setup guide](docs/setup.en.md#ready-made-pages)).
- A button can have a second action for a long press. It can also be made to work only on a long press, to prevent accidental taps.
- Buttons can show the time, CPU, memory, a monitor's state, a mute state or the song now playing. They light up while muted, while a monitor fails, while music plays or while an app is running.
- Buttons with an app's icon can be made from a running app (bringing its window to the front if it is already running). There are 57 symbols, and you can use your own pictures.
- The edit page on the PC shows the buttons as they look on the tablet. Drag to rearrange, copy and paste, and undo.
- The tablet's screen switches to match the app in front. For example, it can show the CPU and GPU dashboard when you start a game and go back to your buttons when you leave it.
- The strip below the panel shows the song now playing (cover, title, artist), previous, play/pause, next and the master volume. Tap the song to see it large and jump to any position. Even while an app that never receives input (such as a game) is in front, you can stop the music, without any key being sent.

**Mixer**

- Faders for the master, each app and system sounds, with moving sound levels. Switch the sound output and mute the microphone here too. The PC page is the same console.
- Save a volume preset (a playback device plus volumes) under a name and restore it in one tap. The faders glide, and "Undo" goes back right after applying. Presets can also go on panel buttons, and can be applied automatically when the playback device changes (off by default).

**Dashboard**

- Shows the clock, CPU, memory, disk, network, battery, GPU, temperatures and fans (optional), up/down state of things you monitor, the weather (optional), recent earthquakes with an Earthquake Early Warning banner (optional) and the song now playing.
- Values from your own tools can become tiles too: a tool only has to put a JSON file in a folder (external tiles; see the [guide](docs/ext-tiles.md), in Japanese).
- Tap a tile to open it large. Values that change over time show a chart of the last 3 or 30 minutes with the minimum, mean and maximum.

**Scan and pad**

- Reads EAN-13, EAN-8, UPC-A, UPC-E, Code 128, Code 39, ITF and QR, and types them into the focused field or puts them on the clipboard.
- The pad moves the cursor, taps to left-click, scrolls and right-clicks with two fingers, and has left/right buttons and a numeric keypad. "Text" types text written on the tablet on the PC, puts it on the PC clipboard, or shows the PC clipboard (showing it and Enter are off by default).

**Connection**

- When the connection drops, the last screen stays, dimmed, and the tablet keeps looking for the PC. When the PC wakes from sleep, you continue without touching the tablet.
- While waiting for the PC without a touch, the tablet turns into a full-screen clock. It can also show a large clock, the song and running timers after a while without a touch when connected (off by default).

**On the PC**

- The Status page shows the connection and, when there is none, what to do next. "Recent actions" lists the results of the buttons pressed on the tablet, with the reason and the fix when one did nothing (kept in memory only).
- DeskSlate backs up its settings by itself and keeps the latest 10. If you delete a panel by mistake, you can go back to the layout from when a backup was taken (when DeskSlate started, for example). A restore never loosens the permissions on the Safety page.

Overview:

```mermaid
flowchart LR
    subgraph Tablet["Android tablet"]
        Tabs["DeskSlate app<br/>five tabs"]
    end
    subgraph PC["Windows PC"]
        Gate["Input gate<br/>emergency stop, blocked apps"]
        App["DeskSlate main app<br/>tray, not administrator"]
        Sensor["SensorHost<br/>administrator, read-only, optional"]
    end
    Tabs -- "button number, volume value<br/>scanned text, finger movement" --> Gate
    Gate --> App
    App -- "button looks and icons, values to show<br/>now playing, clipboard text on request" --> Tabs
    Sensor -- "temperatures and fans" --> App
```

Design rules:

- **The tablet only sends things like "button N was pressed".** What to open, which keys to send and which script to run are looked up from the PC-side settings only. Besides each button's label, color and symbol and the values shown on screen, the tablet receives app icon pictures, shrunken copies of the pictures you chose for buttons, the song now playing (title, artist and cover art; on by default, can be turned off) and the PC clipboard text when it asks for it (off by default). Actions, exe locations and scripts are never sent.
- **Scripts run only while their content matches what you approved on the PC.** If the file changes by even one byte after approval, it does not run and asks to be approved again. Scripts never run as administrator.
- **Key, type-text, script and power actions are off by default.** Those buttons do nothing until you turn them on in the PC's Safety page. Enter in text typed on the tablet and viewing the PC clipboard on the tablet are off by default too.
- **The main app never runs as administrator.** Only temperatures and fans are read, by a separate read-only process (SensorHost). This is also off by default.
- **The PC can stop everything at any time.** Emergency stop (default hotkey Ctrl+Alt+P) and "apps that never receive input" (while a listed exe is in front, no keys, text or mouse input is sent). Both can only be released on the PC.
- **Only three things talk to the outside.** The earthquake feed (P2P Quake) and the weather (Open-Meteo; it gets rounded coordinates, and the place name you type when you search) when you turn them on, and the monitors you register yourself. There is no update check and no usage reporting. OBS control, when turned on, connects only inside this PC.

Details are in [docs/security.en.md](docs/security.en.md).

## Status

There are three levels of checking. "Unit tests" are the PC and tablet unit tests. "Tablet + test PC side" means the tablet connected to a test receiver that never acts on the PC (`DeskSlate.Probe serve`; its runners are fakes that only print what they received). "Real PC" means the real PC app actually acting on the PC. "(emulator)" marks what was checked on an Android 7.0, 2560×1600 emulator instead of the real tablet. In the "Real PC" column, "earlier version" means 0.1.0, before the redesign, checked on 2026-11-27. This version (0.5.0) has not been checked on real hardware yet.

| Feature | Unit tests | Tablet + test PC side | Real PC |
|---|---|---|---|
| Connection, pairing, tabs, emergency stop banner | Done | Done | Earlier version: pairing, USB connection and emergency stop done. The real hotkey not yet |
| Coming back after a drop (USB unplugged, PC asleep, moving to the LAN) | Done | Done (emulator; sleep by freezing the test receiver) | **Not yet** |
| Panel (open, keys, media, scripts, page switching, blocked apps) | Done | Done | Earlier version: open (apps and URLs), keys (also press-and-hold keys), play and pause, approving and running scripts, and blocked apps done. Automatic page switching not yet |
| Additional panel actions (type text, toggle, multi-action, go to page, volume and mic, power, emergency stop button, values on buttons, long press, own pictures) | Done | Done for text, toggle, multi, page, mic, volume, power lock, the emergency stop button, button values, and long press and own pictures (emulator) | Earlier version: text, toggle, multi-action, go to page, volume, mic, open a tablet tab and the emergency stop button done. Lock and sleep, long press and own pictures not yet |
| Mixer (also sound output, microphone, sound levels and volume presets) | Done | Done (output, microphone and levels on the emulator) | Earlier version: volume and mute of each app done. Switching the output, volume presets and sound levels not yet |
| Pad | Done | Done | Earlier version: cursor movement and the number pad done. Clicks and scroll speed not yet |
| Scan (type, clipboard, photos) | Done | Camera opens; a photo arrives and is saved | Earlier version: photos done. Real barcode reads, typing the scanned text and the clipboard not yet |
| Dashboard, monitors | Done | Done (values and monitor results from the test fakes) | **Not yet** (real values and monitors) |
| External tiles | Done (including running the three examples from the guide) | Done (emulator) | **Not yet** |
| The four headline features (lit buttons, now playing, app icon buttons, typing on the PC from the tablet) | Done (the PC edit and Safety pages only in the windowless checks) | Done (emulator) | **Not yet** (real song reading, icons, bringing windows forward, typing, clipboard; not yet checked with the real PC app running either) |
| Sounds, timers / stopwatches / counters, dials, folders, random, closing an app | Done (sound up to a fake player and reading the files) | Done (emulator; sound up to the play command arriving) | **Not yet** |
| OBS control, weather tile, key dial | Done (OBS and the weather service are fakes) | Done (emulator; OBS and weather are fakes) | **Not yet** |
| Pinned buttons, ready-made pages, switching the whole screen, voice/game balance dial, saved-replay mark, clock while not touched | Done (sound and OBS are fakes) | Done (emulator; sound and OBS are fakes) | **Not yet** |
| Temperatures and fans (SensorHost) | Done (main-app side) | Done (values from a fake SensorHost) | **Not yet** (task registration, values on a PC with PawnIO) |
| Earthquakes | Done (with made-up reports) | Recent quakes and the Early Warning banner done (made-up reports) | **Not yet** (connecting to the live P2P Quake service) |

Also not done yet:

- Non-functional measurements (responsiveness, traffic, CPU and memory, long runs). Only the table is in [docs/measurements.md](docs/measurements.md); the results are empty.
- The APK is a **temporary build signed with a debug key**. Builds signed with the real key later will not install over it; uninstall it first when that happens.
- Supported: Windows 11 (x64) and Android 7.0 or later. Only one Android 7.0 tablet has been tried.

## Getting started

Step-by-step instructions are in [docs/setup.en.md](docs/setup.en.md). In short:

1. PC: extract the zip and start `DeskSlate.App.exe` (nothing is installed; the .NET 10 runtime is in the zip).
2. Tablet: install the APK (enable USB debugging and use `adb install`, or install it on the tablet directly).
3. Connect the tablet by USB and pair with "Add device" on the PC and "Add PC" on the tablet. If the 6-digit numbers on both match, press "Allow" on the PC.
4. Build the panel buttons and dashboard tiles on the PC. Nothing is edited on the tablet.

The zip and the APK are attached to v0.5.0 (a pre-release) in [Releases](https://github.com/takosasi-dev/desk-slate/releases). v0.0.1 only has the measurement tools used for the design.

The app screens and messages are in Japanese and English on the PC. The earthquake texts on the tablet are in Japanese only.

## Safety

DeskSlate gives a tablet a way to act on the PC. Whoever holds a paired tablet can press every button action registered on the PC, and with the pad and typing can operate the PC much like a keyboard and mouse.

- If you lose the tablet, unpair it on the PC's Status page.
- Using it with games is not recommended. Anti-cheat software may object to input injection or to the sensor driver. Put game executables in "Apps that never receive input".
- Turning on "Allow Enter in text typed on the device" is the same as being able to run commands on the PC from the tablet. Turning on "Let the device view the PC clipboard" means copied passwords and the like appear on the tablet when "Show the PC clipboard" is pressed there. Both are off by default; turn them on only when needed.
- The song now playing (title, artist, cover art) is sent to the tablet by default. To stop that, turn off "Show now playing on the device" on the Status page.
- The earthquake display is for reference only. Base safety decisions on announcements from the Japan Meteorological Agency.

What a paired tablet can do, how to stop it, why sensor readings need administrator rights and a driver, and where the earthquake data comes from are covered in [docs/security.en.md](docs/security.en.md).

## Building from source

### PC side

Requirements: Windows 11 (x64), .NET 10 SDK.

```powershell
dotnet build pc\DeskSlate.sln -c Release
dotnet test pc\DeskSlate.sln -c Release
```

The main app ends up at `pc\src\DeskSlate.App\bin\Release\net10.0-windows10.0.19041.0\win-x64\DeskSlate.App.exe`. To use temperatures and fans, copy the contents of `pc\src\DeskSlate.SensorHost\bin\Release\net10.0-windows10.0.19041.0\win-x64\` into a `sensorhost\` folder next to the main app, and put that folder somewhere only administrators can write to (such as under `C:\Program Files`). The main app registers `sensorhost\DeskSlate.SensorHost.exe` next to it, and SensorHost refuses to register its task from a place ordinary users can write to.

### Android side

Requirements: JDK 17, Android SDK (compileSdk 35). Put the SDK location in `android\local.properties` (this file is not committed):

```properties
sdk.dir=<Android SDK folder, using \\ or / as separators>
```

```powershell
cd android
.\gradlew.bat :app:assembleRelease
.\gradlew.bat test
```

The APK ends up in `android\app\build\outputs\apk\release\` (signed with the debug key for now). `:app:assembleDebug` also builds one, but it is noticeably less smooth on older tablets.

### Release package

`tools\publish.ps1` builds the PC folder and zip with .NET bundled, and the tablet APK, into `dist\` (the version comes from `versionName` in `android\app\build.gradle.kts`).

## Repository layout

| Path | Content |
|---|---|
| `pc\src\DeskSlate.App` | PC tray app (WPF, tray, editing and settings pages) |
| `pc\src\DeskSlate.Core` | OS-independent parts (messages, input gate, panel, mixer, pad, scan, dashboard, monitor and earthquake logic) |
| `pc\src\DeskSlate.Link` | Connection (TLS listener, pairing, LAN discovery, adb) |
| `pc\src\DeskSlate.Platform` | Parts that call the OS (key and mouse injection, volume, foreground app, basic metrics, monitors, earthquake feed, sensor pipe) |
| `pc\src\DeskSlate.SensorHost` | Administrator process that only reads temperatures and fans and writes them to a pipe |
| `pc\src\DeskSlate.Probe` | Measurement console (`audio` `metrics` `foreground` `keys` `pipe` `monitors` `ocr` `lock`) and the test receiver `serve` |
| `pc\tests` | Unit tests (xUnit) and windowless UI checks |
| `android\app` | Tablet app |
| `android\link` | Tablet-side connection |
| `android\probe` | Tablet-side measurement app (v0.0.2) |
| `docs` | Documents and test vectors shared by the PC and the tablet (`docs\test-vectors\`) |
| `tools` | Packaging script and icon script |

## Documents

| Document | Content |
|---|---|
| [docs/setup.en.md](docs/setup.en.md) | Setup (zip and APK, adb, pairing, LAN, start with Windows, panel, mixer, photos, dashboard, sensors, earthquakes) and situations to watch for |
| [docs/security.en.md](docs/security.en.md) | What a paired tablet can do, how to stop it, administrator rights and the driver, earthquake data source |
| [docs/ext-tiles.md](docs/ext-tiles.md) | How to write external tiles (file format, with PowerShell, Python and C# examples; Japanese) |
| [docs/protocol.md](docs/protocol.md) | Messages between the tablet and the PC (Japanese) |
| [docs/measurements.md](docs/measurements.md) | Non-functional measurement table (Japanese; results pending) |
| [CHANGELOG.md](CHANGELOG.md) | Change log (Japanese) |

How to use the measurement tools (probes) is in the v0.0.1 manual (`DeskSlate-Probe-manual-ja.pdf` on Releases, Japanese; source in [`docs/manual/`](docs/manual/)).

## License

MIT ([LICENSE](LICENSE)). Licenses of the libraries used and of the .NET runtime bundled in the zip are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), with the full texts in [licenses/](licenses/). The Windows zip also contains two Windows SDK DLLs (not MIT) and PawnIO modules under the LGPL.

Weather data by [Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0); place names by [GeoNames](https://www.geonames.org/) (CC BY 4.0). The free Open-Meteo service is limited to personal, non-commercial use.
