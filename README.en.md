# DeskSlate

![DeskSlate banner: a tablet on a stand showing a 3x3 grid of glowing buttons, cabled to a PC](docs/hero.png)

Turns an Android tablet on your desk into a side panel for a Windows PC.

[日本語](README.md) | English

> **Work in progress.** The tablet app and the PC tray app are both in place, but the parts that actually act on the PC (key and mouse injection, volume, scripts, temperature readings, live earthquake data and so on) have not been checked on real hardware yet. See [Status](#status) for what has and has not been checked.

## Contents

- [What it does](#what-it-does)
- [Status](#status)
- [Getting started](#getting-started)
- [Safety](#safety)
- [Building from source](#building-from-source)
- [Repository layout](#repository-layout)
- [Documents](#documents)
- [License](#license)

## What it does

DeskSlate is a pair of apps: one Android app (Kotlin, Jetpack Compose) and one Windows tray app (C# / .NET 10 / WPF). The tablet connects to the PC over USB (adb) or the LAN and has five tabs. Tabs for features turned off on the PC are not shown on the tablet.

| Tab | What it does | PC page |
|---|---|---|
| Panel | Buttons that open apps, files, folders or URLs on the PC, send key combinations, type registered text, send media keys (play/pause, next, previous, volume, mute), change the master volume, an app's volume or the microphone mute, run scripts you registered and approved on the PC, or lock the PC or put it to sleep. You can also make toggles (two actions in turn), multi-actions (up to 8 actions in order), buttons that move to another page or tab on the tablet, and a button that turns on emergency stop. Buttons can show the time, CPU, memory, a monitor's state, a mute state or the song now playing, and light up while muted, while a monitor fails, while music plays or while an app is running (a toggle shows its B look while lit). Buttons with an app's icon can be made from a running app (bringing its window to the front if it is already running). A now-playing band (cover, title, artist, previous/play/next) sits above the panel. Pages switch to match the app in front | Panel |
| Mixer | Per-app volume and mute on vertical faders, plus the master volume and system sounds. Pick a volume preset saved on the PC (a playback device plus volumes) from the dropdown at the top to switch the playback device and restore the volumes (the faders glide; presets can also go on panel buttons) | Mixer |
| Dashboard | Keeps showing the clock, CPU, memory, disk, network, battery, GPU, temperatures and fans (optional), up/down state of things you monitor, and recent earthquakes with an Earthquake Early Warning banner (optional) | Dashboard, Monitors |
| Scan | Reads barcodes with the camera (EAN-13, EAN-8, UPC-A, UPC-E, Code 128, Code 39, ITF, QR) and types them into the focused field on the PC or puts them on the clipboard. Takes photos and saves them to a folder on the PC | Scan and pad |
| Pad | Touchpad (move, tap to left-click, two fingers to scroll and right-click, left/right buttons) and a numeric keypad. "Text" types text written on the tablet into the PC, puts it on the PC clipboard, or shows the PC clipboard (showing it and Enter are off by default) | Scan and pad, Safety |

The panel also has buttons that hold a key down only while pressed (for example, Discord push to talk) and a page template for Discord (see "Using it with Discord" in the [setup guide](docs/setup.en.md#using-it-with-discord)).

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

- **The tablet only sends things like "button N was pressed".** What to open, which keys to send and which script to run are looked up from the PC-side settings only. Besides each button's label, color and symbol and the values shown on screen, the tablet receives app icon pictures, the song now playing (title, artist and cover art; on by default, can be turned off) and the PC clipboard text when it asks for it (off by default). Actions, exe locations and scripts are never sent.
- **Scripts run only while their content matches what you approved on the PC.** If the file changes by even one byte after approval, it does not run and asks to be approved again. Scripts never run as administrator.
- **Key, type-text, script and power actions are off by default.** Those buttons do nothing until you turn them on in the PC's Safety page. Enter in text typed on the tablet and viewing the PC clipboard on the tablet are off by default too.
- **The main app never runs as administrator.** Only temperatures and fans are read, by a separate read-only process (SensorHost). This is also off by default.
- **The PC can stop everything at any time.** Emergency stop (default hotkey Ctrl+Alt+P) and "apps that never receive input" (while a listed exe is in front, no keys, text or mouse input is sent). Both can only be released on the PC.
- **Only two things talk to the outside.** The earthquake feed (P2P Quake) when you turn it on, and the monitors you register yourself. There is no update check and no usage reporting.

Details are in [docs/security.en.md](docs/security.en.md).

## Status

There are three levels of checking. "Unit tests" are the PC and tablet unit tests. "Tablet + test PC side" means the real tablet connected to a test receiver that never acts on the PC (`DeskSlate.Probe serve`; its runners are fakes that only print what they received). "Real PC" means the real PC app actually acting on the PC.

| Feature | Unit tests | Tablet + test PC side | Real PC |
|---|---|---|---|
| Connection, pairing, tabs, emergency stop banner | Done | Done | Pairing and USB connection done. Tray and the real hotkey not yet |
| Panel (open, keys, media, scripts, page switching, blocked apps) | Done | Done | **Not yet** (real key sending, opening and script execution have never been run) |
| Additional panel actions (type text, toggle, multi-action, go to page, volume and mic, power, emergency stop button, values on buttons) | Done | Done for text, toggle, multi, page, mic, volume, power lock, the emergency stop button and button values | **Not yet** (real typing, volume, mic, lock and sleep) |
| Mixer | Done | Done | **Not yet** (real volume) |
| Pad | Done | Done | **Not yet** (real cursor and clicks, scroll speed) |
| Scan (type, clipboard, photos) | Done | Camera opens; a photo arrives and is saved | **Not yet** (real barcode reads, real typing and clipboard) |
| Dashboard, monitors | Done | Done (values and monitor results from the test fakes) | **Not yet** (real values and monitors) |
| The four headline features (lit buttons, now playing, app icon buttons, typing on the PC from the tablet) | Done (the PC edit and Safety pages only in the windowless checks) | **Not yet** | **Not yet** (real song reading, icons, bringing windows forward, typing, clipboard; not yet checked with the real PC app running either) |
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

0.1.0 has not been tagged or released yet. [Releases](https://github.com/takosasi-dev/desk-slate/releases) only has the measurement tools used for the design (the v0.0.1 probes). To use the current version, build it as described in [Building from source](#building-from-source).

The app screens and messages are in Japanese and English on the PC. Some texts generated on the PC for the tablet (earthquake tiles, monitor alerts) are in Japanese only.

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
.\gradlew.bat :app:assembleDebug
.\gradlew.bat test
```

The APK ends up in `android\app\build\outputs\apk\debug\`.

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
| `pc\src\DeskSlate.Probe` | Measurement console (`audio` `metrics` `foreground` `keys` `pipe`) and the test receiver `serve` |
| `pc\tests` | Unit tests (xUnit) and windowless UI checks |
| `android\app` | Tablet app |
| `android\link` | Tablet-side connection |
| `android\probe` | Tablet-side measurement app (v0.0.1) |
| `docs` | Documents and test vectors shared by the PC and the tablet (`docs\test-vectors\`) |
| `tools` | Packaging script and icon script |

## Documents

| Document | Content |
|---|---|
| [docs/setup.en.md](docs/setup.en.md) | Setup (zip and APK, adb, pairing, LAN, start with Windows, photos, sensors, earthquakes) and situations to watch for |
| [docs/security.en.md](docs/security.en.md) | What a paired tablet can do, how to stop it, administrator rights and the driver, earthquake data source |
| [docs/protocol.md](docs/protocol.md) | Messages between the tablet and the PC (Japanese) |
| [docs/measurements.md](docs/measurements.md) | Non-functional measurement table (Japanese; results pending) |
| [CHANGELOG.md](CHANGELOG.md) | Change log (Japanese) |

How to use the measurement tools (probes) is in the v0.0.1 manual (`DeskSlate-Probe-manual-ja.pdf` on Releases, Japanese; source in [`docs/manual/`](docs/manual/)).

## License

MIT ([LICENSE](LICENSE)). Licenses of the libraries used and of the .NET runtime bundled in the zip are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
