# DeskSlate setup

[日本語](setup.ja.md) | English

DeskSlate is a work in progress. The features that actually act on the PC (key and mouse injection, volume, scripts) have not been checked on real hardware in this version yet. Temperature readings and live earthquake data have never been checked on real hardware (details in the [README](../README.en.md#status)). Read [security.en.md](security.en.md) before using it.

The PC app shows Japanese or English depending on the Windows display language (you can choose in Settings). The earthquake texts on the tablet are Japanese only.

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
10. [Mixer](#10-mixer)
11. [Scanning and photos](#11-scanning-and-photos)
12. [Dashboard and monitors](#12-dashboard-and-monitors)
13. [Temperatures and fans (SensorHost and PawnIO)](#13-temperatures-and-fans-sensorhost-and-pawnio)
14. [Earthquakes](#14-earthquakes)
15. [Situations to watch for](#15-situations-to-watch-for)
16. [Where data is kept, and backups](#16-where-data-is-kept-and-backups)
17. [Removing DeskSlate](#17-removing-deskslate)

## 1. What you need

| Item | Notes |
|---|---|
| PC | Windows 11 (x64). No administrator rights needed (only registering the temperature and fan reader asks for administrator approval) |
| Tablet | Android 7.0 or later. Without a camera (Scan tab) or vibration, the other tabs still work |
| USB cable | The first pairing works only over USB |
| adb | `adb.exe` from Android SDK Platform-Tools. Used to connect over USB |

There are two files to install. They are on [Releases](https://github.com/takosasi-dev/desk-slate/releases) (to build them yourself, use `tools\publish.ps1`).

| File | Content |
|---|---|
| `DeskSlate-v<version>-win-x64.zip` | PC side: the main app `DeskSlate.App.exe`, the temperature and fan reader `DeskSlate.SensorHost.exe` under `sensorhost\`, and the measurement tool `DeskSlate.Probe.exe` under `probe\`. The .NET 10 runtime is included, so you do not need to install .NET |
| `DeskSlate-v<version>-android.apk` | Tablet app |

## 2. Install the PC side

1. Right-click the zip and choose "Extract All". It can go under your own folders (for example, under Documents). However, to read temperatures and fans (section 13), it must be in a place only administrators can write to (for example `C:\Program Files\DeskSlate`). Moving it later means redoing "Start with Windows" and the firewall permission, so if you plan to use sensors, put it there from the start.
2. Start `DeskSlate.App.exe` in the extracted folder. The exe is not signed, so SmartScreen may ask for confirmation.
3. A window and a tray icon appear. The window's close button hides it to the tray; to quit, choose "Exit" in the tray menu.

Nothing is installed. Starting a second copy brings the running one to the front and the second one exits.

Pages in the list on the left of the window:

| Page | Content |
|---|---|
| Status | Connection (response time, how long it has been connected, and what to do next when it is not), emergency stop, recent actions, features shown on the device, paired devices (add and unpair) |
| Panel | Pages, buttons and actions; script approval; apps that show a page; export and import |
| Mixer | The same console as on the tablet (volume, mute, sound levels), sound output, microphone, volume presets, pinning and hiding apps |
| Dashboard | Pages and tiles, external tiles (values from your own tools), temperature and fan readings, earthquake display |
| Monitors | Monitor targets, their recent results, and why a target is down |
| Scan and pad | Barcode delivery, key after the code, photo folder, cursor speed |
| Safety | Emergency stop and its hotkey, turning key, script and power actions on and off, apps that never receive input, run history |
| Settings | USB and LAN, this PC's address, port, start with Windows, language, folders of the settings and logs, version, backups of the settings |

- Switches and choices take effect right away, and text fields when you leave them. The port under Settings, the hotkey under Safety and the monitors change when you press "Save". The language changes the next time DeskSlate starts.
- The window can be made as small as 720×460; the list on the left then shows symbols only. The size is remembered, and the window opens at that size in the middle of the screen.

### Recent actions

"Recent actions" on the Status page lists the results of operations from the tablet, newest first, up to 50. When a button did nothing, the reason (such as "Off on the PC" or "Not sent to this app") and how to fix it appear here.

- Pointer, scroll and number pad input from the pad is not listed, even when it is refused (there is too much of it).
- The same operation repeated in a row (a fader, for example) becomes one line with a count.
- Only the kind of operation, the name of the button or app, and the result are shown. Scanned barcodes, typed text, clipboard contents, photos and song titles never appear.
- The list is kept in memory only and disappears when DeskSlate exits. "Clear" empties it at any time.

## 3. adb and USB debugging

### Install adb

Either:

- winget: `winget install Google.PlatformTools`
- Download the Platform-Tools zip from the Android developer site and extract it anywhere

DeskSlate looks for `adb.exe` in this order:

1. `adbPath` in the settings file (skipped when empty)
2. Folders in the `PATH` environment variable
3. winget's default location (`%LOCALAPPDATA%\Microsoft\WinGet\Packages\Google.PlatformTools_*\platform-tools\`)

If it is not found, the bar at the top of the window says "adb was not found". If you extracted the zip yourself, add that folder to `PATH` or write the location of `adb.exe` into `adbPath` in the settings file (see [16. Where data is kept, and backups](#16-where-data-is-kept-and-backups)).

### Enable USB debugging on the tablet

1. On the tablet, open Settings → About tablet (the name varies by model) and tap "Build number" 7 times. "Developer options" appears.
2. In Developer options, turn on "USB debugging".
3. Connect the tablet to the PC by USB. When the tablet asks "Allow USB debugging?", tap "Allow" (check "Always allow from this computer" to skip the question next time).

Until you allow it, the PC window says: On the device, tap "Allow" on "Allow USB debugging?".

While the tablet is connected by USB, DeskSlate forwards the port to the PC with adb (`adb reverse tcp:47816 tcp:47816`; if you change "Port" on the PC, only the second number changes) and opens the tablet app. It removes the forwarding when it exits.

## 4. Install the tablet side

Either:

- From the PC (on a tablet that allows USB debugging):

```powershell
adb install -r DeskSlate-v<version>-android.apk
```

- On the tablet: copy the APK to the tablet, open it from a file manager, allow installing from unknown sources, and install it (where that setting lives depends on the Android version).

The APK is a **temporary build signed with a debug key**. Builds signed with the real key later will not install over it; when that happens, uninstall it, install the new one and pair again.

To make the screen run more smoothly, run this once from the PC after installing (optional; run it again after reinstalling the app). Android does this optimization by itself while the tablet is idle, but on a tablet that stays on all the time that moment may never come.

```powershell
adb shell cmd package compile -m speed -f io.github.takosasidev.deskslate
```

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
- With "Connect automatically on start" on in the tablet's Settings (the default), the app connects by itself when opened. When it is off, tap "Connect".
- If the connection drops, the tablet keeps the last screen, dimmed, and shows "Reconnecting to (PC name)". Buttons cannot be pressed during that time. Once connected, you continue where you left off.
- While the app is in front, it keeps looking for the PC until it connects (every 2 seconds for the first 5 minutes, then every 10 seconds). It comes back without touching the tablet when the PC wakes from sleep or DeskSlate is restarted. If the tablet's screen may be off at that moment, also turn on "Turn this screen on when the PC wakes the tablet" below.
- When the tablet has been waiting for the PC for 1 minute without a touch, it turns into a full-screen clock. Touch it to go back to the screen; it also goes back by itself when connected. To see a clock while connected too, choose a time for "Show a clock while the screen is not touched" below.
- The tablet app fills the whole screen. The first time, Android shows a full-screen notice once. Press its OK button (nothing else can be pressed until then).

Tablet Settings:

| Item | Content |
|---|---|
| Connect automatically on start | On by default |
| Turn this screen on when the PC wakes the tablet | Off by default. A PC connected by USB opens this app when it wakes up or when DeskSlate starts; this turns the screen on at that moment. A PIN or other secure lock stays locked |
| Use the whole screen | On by default. Hides the bars of the tablet. Swipe from the edge of the screen to show them for a moment |
| Dim the screen while it is not touched | "Never" by default; 1, 5 or 15 minutes can be chosen. The first touch only brightens the screen and presses nothing. Alerts from monitors and earthquakes, the end of a timer, and a switch to match an app brighten it too (for panel pages, only those with "Go back when you leave the app" on) |
| Show a clock while the screen is not touched | "Never" by default; 1, 5 or 15 minutes can be chosen. Shows a large clock with the song being played and the running timers. The first touch only brings the screen back and presses nothing. The clock also goes away by itself on alerts from monitors and earthquakes, at the end of a timer, and whenever the screen switches to match an app or goes back. The clock does not cover the dashboard or the scanner. While a time is chosen, the panel, mixer and pad stay lit as long as the PC is connected (except during an emergency stop or with the keyboard left open) |
| Switch the screen to match the app in front | On by default. When an app chosen under "Apps that show this page" on the PC comes to the front, show that page ([Switching the screen to match an app](#switching-the-screen-to-match-an-app)). "Auto" above the panel turns it on and off too |
| Switch to the dashboard on alerts | On by default. When a monitor changes state or an Earthquake Early Warning arrives, move to that dashboard page. When off, only mark the tab |
| Vibrate when a button is pressed | On by default |
| Show what is playing and the master volume below the panel | On by default ([Now playing](#now-playing)) |
| Show moving sound levels | On by default. The PC sends the sound level of each app only while the mixer is on the screen |
| Enter the address manually | Enter the PC's IP address when LAN discovery cannot find it |

## 7. Connecting over the LAN

The LAN listener is closed by default. If you only use USB, you do not need to do anything.

1. Pair over USB first.
2. On the PC's Settings page, turn on "Also connect over LAN" (it takes effect right away). "Address of this PC" appears below it.
3. If Windows Firewall asks, allow **private networks** only. DeskSlate uses TCP 47816 (connection) and UDP 47816 (the tablet's discovery query). "Port" on the Settings page changes only the connection port (TCP).
4. Put the tablet on the same network and tap "Connect". The tablet tries USB → the last address → the manually entered address → LAN discovery, in that order. If it cannot find the PC, enter the address from step 2 in "Enter the address manually" in the tablet's settings.

- The PC answers discovery queries only from paired tablets.
- After you change "Port", connect once over USB and the tablet remembers the new number (it also does when LAN discovery finds the PC).
- Traffic is TLS and only paired tablets with the right key can connect. Even so, on school or office networks, check first that you are allowed to use it.
- Do not use the LAN connection on public Wi-Fi.

## 8. Start with Windows

Turn on "Start with Windows" on the PC's Settings page. DeskSlate then starts in the tray only every time you sign in (it writes the value `DeskSlate` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`). Turning it off removes the value.

If you move the folder, start `DeskSlate.App.exe` from the new place, turn this setting off, then turn it on again (otherwise the old location stays registered).

## 9. Building the panel

Buttons are edited on the PC only. The tablet cannot edit them.

The Panel page has the list of pages on the left, a board that looks like the tablet in the middle, and the fields of what you selected on the right (in a narrow window the list moves above the board, and in an even narrower one the fields move below it). Changes are saved right away and appear on the tablet at once. There is no Save button.

### Making pages

1. Press "+ Page" and choose "Blank page" or one of the [ready-made pages](#ready-made-pages). While there are no pages yet, press "Add page" (a blank page) just below the page title, or one of the buttons next to "Add a ready-made page". You can have up to 20 pages.
2. Press a page in the list to see its "Page settings" on the right. Set the name and the number of rows (2 to 6) and columns (2 to 8). You cannot reduce them while a button would fall outside.
3. Drag pages to reorder them (or press Alt+arrows). Double-click a page or press F2 to rename it in place. To duplicate or delete it, use the page's "…" button or right-click it.

### Ready-made pages

Choosing one from "+ Page" adds a page with its buttons in place. After that it is an ordinary page, so change or delete it as you like. If you have [pinned buttons](#pinned-buttons), their slots are left free. Only when the buttons would not fit that way, a pinned button whose slot is taken does not appear on that page.

| Name | Buttons | Needs |
|---|---|---|
| Discord | Push to talk, Mute, Deafen, Mic, Discord's volume | "Use key actions" and Discord's keybinds ([Using it with Discord](#using-it-with-discord)) |
| Recording (OBS) | Record and pause, Save replay, Replay buffer, Stream (long press only, to prevent accidents), Virtual camera, Mute mic, master volume dial | "Control OBS" ([Controlling OBS](#controlling-obs)) |
| Sound | Master volume dial, voice/game balance, Mute mic, Hold to mute mic, Previous, Play, Next, Mute all | Sound from Discord, for the voice/game balance only (you can choose another voice app) |
| KANADE DAW | To start, Stop, Play, Record, Loop, Metronome, undo and redo dial, Save, Timeline, Piano roll, Mixer, master volume dial | "Use key actions". The keys are the default ones of [KANADE DAW](https://github.com/takosasi-dev/kanade-daw) |
| Try it out | 10 of the newer kinds of button, numbered in the order to try them (see the table below) | "Use key actions", for number 3 only |

The Discord, Recording and KANADE DAW pages appear in the Panel on the tablet when their app (`discord.exe`, `obs64.exe`, `kanade daw.exe`) comes to the front. If the app already shows another page, that stays as it is. Only the KANADE DAW page goes back to the previous page when you leave the app (you can change this for each page in "Page settings").

The buttons of "Try it out":

| Button | What to do | What happens |
|---|---|---|
| 1 Volume dial | Slide up and down, then tap | The master volume of the PC changes. A tap mutes, and another tap unmutes |
| 2 Game ↔ Voice | During a Discord call, slide up and down, then tap | Sliding up lowers everything else, and sliding down lowers the voices. A tap returns to the middle |
| 3 Undo / redo | Type something in Notepad, then slide up and down | Sends Ctrl+Z as you slide down and Ctrl+Y as you slide up |
| 4 1-minute timer | Tap | The time left counts down. After 1 minute the button blinks and a band appears at the top. Tap to stop it |
| 5 Stopwatch | Tap, tap again, then hold | It starts, stops, and returns to 0 |
| 6 Counter | Tap, then hold | It goes up by 1 on each tap, and returns to 0 |
| 7 Mute mic | Tap | The microphone is muted and the button lights up. Tap again to unmute |
| 8 Hold to mute mic | Hold it, then let go | The microphone is muted only while you hold it |
| 9 Play (hold: next) | Play some music, tap, then hold | It pauses or continues. A long press goes to the next track |
| 10 Open a random tab | Tap, go back to the Panel, and tap again | The tablet moves to the dashboard, the mixer or the pad |

### Placing buttons

1. Press an empty slot on the board. "Create here" and "Actions" appear on the right. Choose an action to make a button in that slot. You can also drag an action from the list to the board.
2. Then set what the action does (which app to open, which keys to press and so on) and how the button looks. Use "Change" to turn it into a different action later.
3. While something is missing or cannot be registered, the field shows a red message and "Some changes are not saved yet" appears. Fix the red field ("Take me there" moves to it) and the action and the look are saved together. Until then, the button on the tablet works as last saved (a button you just made does nothing). If you exit DeskSlate without fixing it, the unsaved changes are lost (a half-made button stays as a button that does nothing).
4. "Try" runs the action once on the PC, with the same emergency stop and blocked-app checks as a press from the tablet.
5. When a button on the board has a warning mark, point at it to see why (not approved, off on the PC, the page it opens is gone, it opens the page it is on, and so on).

You can also drop files and folders from Explorer, or an address (`http://` or `https://`) from a browser, on an empty slot of the board to make a button that opens it. Drop several at once to make that many buttons. A dropped `.ps1`, `.bat` or `.cmd` becomes a "Run script" button instead, and does not run until you have checked and approved it.

### Kinds of action

| Name in the list | Content | Default |
|---|---|---|
| Open app, Open file, Open folder, Open web page | Opens it with the Windows default association. Apps can get the arguments you registered. Web pages are `http://` or `https://` only. A script such as a `.bat` set as "Open file" runs without approval ("Run script" is safer) | Available |
| Press keys | Sends up to 4 steps, each a set of modifiers (Ctrl, Shift, Alt, Win) and one main key. Ctrl+Alt+Delete and Win+L cannot be registered | **Off** |
| Hold a key | Holds the set (only one) down for as long as the tablet button is held ("Try" on the PC presses and releases it once) | **Off** |
| Key dial | Sends keys as you slide up or down on the button (see "Key dial" below) | **Off** |
| Type text | Types the registered text (up to 1,000 characters, with at most 20 line breaks and tabs in total) into the app in front. Line breaks are sent as Enter and tabs as Tab. The interval is "Typing interval" on the Scan and pad page | **Off** (on with "Use key actions") |
| Close an app | Asks every window of that exe to close (the same as pressing the window's ×). If something is not saved, the app asks you. It never forces an app to end. Microsoft Store apps that appear in the window of `applicationframehost.exe`, such as Settings and Calculator, cannot be chosen | Available |
| Mute, Volume up, Volume down | Toggles mute and raises or lowers (by 1 to 25) the master volume or an exe's volume | Available |
| Volume dial | Slide up or down on the tablet button to change the master volume or an exe's volume. A tap toggles mute | Available |
| Voice/game balance | Leans toward the voices of a calling app or toward everything else (see "Voice/game balance" below) | Available |
| Set the volume | Sets the master volume or an exe's volume to a fixed value (0 to 100) | Available |
| Switch output | Switches where sound comes out (the default playback device). With two devices chosen, each press switches between them | Available |
| Mute mic | Toggles mute of the microphone (default recording device) | Available |
| Hold to mute mic | Mutes the microphone only while the button is held, then puts it back as it was (for a cough, for example) | Available |
| Play a sound, Stop all sounds | Plays a sound file on the PC (see "Playing sounds" below) | Available |
| The 8 actions under OBS (stream and record) | Controls OBS on this PC (see "Controlling OBS" below) | **Off** (on with "Control OBS" on the Settings page) |
| Timer, Stopwatch, Counter | Counts time or numbers on the button (see "Timer, stopwatch and counter" below) | Available |
| Volume preset | Applies a saved volume preset ([§10](#10-mixer)) | Available |
| Play/pause, Next track, Previous track | The same as the media keys of a keyboard | Available |
| Go to page | Moves the tablet's panel to another page (even while "Auto" is off on the tablet) | Available |
| Folder | Keeps another page inside this button (see "Folders" below) | Available |
| Open a tab | Shows the mixer, dashboard and so on on the tablet | Available |
| Emergency stop | Stops operations from the tablet (only the PC can resume; this button works even while stopped) | Available |
| Run script | Runs a registered and approved `.ps1`, `.bat`, `.cmd` or `.exe` | **Off** |
| Lock screen, Sleep | Locks this PC or puts it to sleep (not hibernate). There is no shutdown, restart or sign-out | **Off** |
| Toggle | Runs two actions, A and B, in turn on each press. It moves to the other side only when the action succeeds, and the tablet button shows the current side's look (you can set B's label, color and symbol). A and B cannot be toggles or multi actions | Depends on the actions inside |
| Multi action | Runs the registered actions once each, top to bottom (up to 8, with a 0 to 5,000 ms wait after each step). Cannot be nested. Stops at the first step that is refused or fails | Depends on the actions inside |
| Pick one | Runs just one of the registered actions (up to 8), chosen at random on each press. The same one never comes up twice in a row | Depends on the actions inside |

Key, type-text, script and power (lock and sleep) actions do nothing until you turn on "Use key actions", "Use script actions" and "Use power actions" on the Safety page (the tablet shows "Off on the PC", and the list of actions shows "Off on this PC"). Actions inside toggles and multi actions follow the switch for their own kind.

### Setting the look

- A label can have up to 20 characters. There are 8 colors.
- Press "Change" to choose a symbol from the list (57 of them). "Find a symbol" searches by name.
- "Choose picture…" uses your own picture as the symbol (png, jpg, webp, gif, bmp, ico or tif, up to 32 MB). Dropping a picture from Explorer on a button of the board does the same. DeskSlate keeps a small copy (up to 192×192), so you can delete the original file.
- A button that opens an app can also use the app's own icon (see "App icon buttons" below).
- With an empty label and no value, the tablet shows the symbol or picture large.
- "When lit" under the board shows how the button looks while it is lit (lit and unlit are explained in the next part, "Showing a value on a button").

### Showing a value on a button

- With "Show a value on the button", the tablet shows the time, CPU, memory, the now-playing title, a monitor's state (`OK` / `NG`) or a mute state (`MUTE` / `ON`) on the button, updated every second. It can be added to a button of any kind.
- Some values also light up: mute state (while muted), monitor (while failing), now playing (while playing) and "App is running" (while a process of that exe exists). While lit, the button's frame glows on the tablet. On a toggle button, these values make the tablet show the B look while lit and the A look while unlit, and the side run on a press also follows the current state (B while lit). Example: a recording toggle with "App is running" set to `obs64.exe`.
- For "App is running", type the exe name (for example `discord.exe`) or use "Pick from apps" to choose from apps that have a window. It shows no value text; it only lights up.

### Playing sounds

1. Choose "Play a sound" from the list of actions, or drop a sound file from Explorer on an empty slot. You can use wav, mp3, m4a, aac and flac files on a drive of this PC.
2. Choose what pressing the button again does while the sound plays: stop it, start it over, play it on top, or repeat it until you press again.
3. The loudness is for that sound only. The volume of the PC and of apps does not change.
4. Sound normally comes out of the Windows default playback device. If you add a second output, it plays from both at once.

While a sound plays, the button is lit and shows the time left. Up to 8 sounds play at once (beyond that, the one pressed earliest stops). Sounds stop with "Stop all sounds", and also on emergency stop, when the tablet disconnects, when the button is changed and when DeskSlate exits.

To let the people on a call hear a sound too, install a virtual audio cable yourself, choose it as the second output, and choose the same cable as the microphone in the calling app. DeskSlate does not include one.

### Timer, stopwatch and counter

- Press to start and press again to stop. A counter goes up (or down) by the number you set on each press. A long press returns it to the start.
- A timer can run from 1 second to 23:59:59. A line along the edge of the button shows how much is left.
- When time is up, the button blinks for 1 minute and a band appears at the top of the tablet on every tab. The PC shows a notification too. If you chose a sound file, it plays (for at most 1 minute). Press the button or the band to stop it.
- A counter keeps its number after DeskSlate exits. Timers and stopwatches return to the start.

### Folders

Placing a "Folder" button also makes the page inside it. Use "Open the folder" to put buttons there. To turn a page you already have into a folder, use "Make this page a folder" in the page settings.

On the tablet, pressing the button opens the folder, and "Back" at the top left (or Android's back) returns to the page you came from. Folder pages do not appear in the tablet's row of pages.

### Key dial

Choose "Key dial" from the list of actions and set the keys for sliding up and down. The common sets (zoom, arrows, undo and redo, tabs) fill both in at once. A key for a tap is optional.

Keys are sent once for each step you slide. They stop when your finger stops, and nothing keeps turning after you let go. Like other key actions, the dial works only while "Use key actions" on the Safety page is on.

### Voice/game balance

One dial leans between the voices of a calling app (such as Discord) and everything else you hear.

1. Choose "Voice/game balance" from the list of actions, then choose the app on the voice side (for example `discord.exe`).
2. On the tablet, slide up to lower everything else and keep the voices. Slide down to lower the voices. A tap returns to the middle, where both are at their own volume.

- It only lowers volumes, so nothing gets louder than it was. It does not touch the master volume, mutes or the microphone.
- It cannot be moved until the voice app has made some sound, or while that app plays through a device other than the Windows default playback device. If you close that app while the dial is leaning (with some apps, also when a call ends), the dial returns to the middle after a few seconds.
- Only one of these dials can lean at a time. Moving a dial with a different voice app returns the other one to the middle.
- Returning to the middle puts the volumes back. So does exiting DeskSlate. If the PC loses power while the dial is leaning, the volumes are put back the next time DeskSlate starts (also those you turned down yourself in the meantime). An app that is closed at that time gets its volume back the next time it makes sound while DeskSlate is running.
- The dial also returns to the middle when you switch the output device, apply a volume preset, delete the dial's button or turn off "Control panel" under "Features" on the Status page. If you switch the output device in Windows, the volumes lowered on the previous device are put back when it becomes the output again while DeskSlate is running.
- If you change an app's volume yourself while the dial is leaning, returning to the middle keeps your change in proportion. It never goes above the larger of the original volume and the one you set last.
- Sounds that DeskSlate plays itself (the end of a timer and "Play a sound" buttons) are not lowered.
- While the dial is leaning, nothing is saved to volume presets automatically. The Mixer page on the PC says so, and its "Back to the middle" button also puts the volumes back.
- Together with a feature that raises and lowers other apps by itself, such as Discord's "Attenuation", the volumes may not come back to where they were. Use only one of the two.

### Controlling OBS

You need OBS Studio 28 or later.

1. In OBS, open the WebSocket server settings (under Tools) and turn the server on.
2. On the Settings page of DeskSlate, under "OBS", turn on "Control OBS". Enter the password from OBS and the status changes to "Connected". Leave the port as it is unless you changed it in OBS.
3. Choose from "OBS (stream and record)" in the list of actions: stream, record, pause recording, replay buffer, save replay, virtual camera, switch scene and mute an OBS input. While OBS is connected, scenes and inputs can be picked from a list.

Buttons are lit while streaming or recording, while that scene is live, or while the input is muted. Stream and record also show the elapsed time. When OBS has finished writing a replay, the "Save replay" button lights up for 5 seconds and shows the time and how many were saved since the replay buffer started (for example "23:41 · 3 saved"). For buttons that must not be pressed by accident, such as the stream, make them work only on a long press. Pressing one while OBS is not connected shows "OBS is not connected", and it never runs later.

### Long press

A button can have another action for a long press. Choose it under "When held down" on the right.

- "Another action": a short press runs the usual action, and a long press runs this one.
- "Long press only": a short press does nothing, and the tablet shows "Press and hold to run". This suits buttons that would cause trouble when pressed by mistake, such as lock or sleep.

A long press runs once, before you lift your finger (the usual action does not run). How long to hold is the same as the long-press time in the tablet's Android settings. Buttons that can be held have a "…" mark at the top right on the tablet. On the PC, check it with "Try long press".

Toggles and "Hold a key" cannot be the action for a long press, and a "Hold a key" button cannot have one. Timers, stopwatches and counters (where a long press returns to the start), volume, key and voice/game dials and "Hold to mute mic" cannot have one either.

### Pinned buttons

A button with "Show on every page (pinned)" on appears in the same slot on every page, and inside folders too. It suits buttons you may need at any moment, such as Mute mic.

1. Select a button and turn on "Show on every page (pinned)" on the right. You can also right-click the slot. Pinned buttons have a pin mark on the board.
2. On the board of the other pages, the slot shows the button faintly. You can still put another button there (that page then shows the one you put). Select the faint slot and press "Open the original button" to go to the original. Anything you add without choosing a slot (from the list of actions, Duplicate, paste, or several files dropped at once) skips the faint slots. A faint slot is used only when no other slot is empty.

A pinned button does not appear on pages that have another button in that slot, or on pages without such a slot. On pages with other rows or columns it does appear, but in a different spot. The fields on the right tell you which pages those are. To press it without looking, give the pages the same rows and columns under "Page settings". Copies of a pinned button are not pinned, and neither is a pinned button after you cut and paste it (turn it on again if you need it).

You can also pin a button that opens a folder. The "Back" button placed inside the folder always goes to the page where you made the folder. To return to the page you came from, use "Back" at the top left of the tablet.

### Moving, copying and undoing

| To do this | Do this |
|---|---|
| Move a button (it swaps places if the target has a button) | Drag it, or select it and press Ctrl+arrows |
| Place a copy | Drag it while holding Ctrl, or use "Duplicate" or Ctrl+D |
| Copy or move to another page | Press Ctrl+C (copy) or Ctrl+X (cut), change the page (Ctrl+PageUp or PageDown also works), then press Ctrl+V |
| Delete | "Delete", or the Delete key |
| Undo or redo | The arrows at the top right, or Ctrl+Z and Ctrl+Y (up to 50 steps) |

You can also work with the keyboard only: arrows select a slot and Enter moves to the fields on the right. Right-clicking a slot offers copy, cut, paste and delete.

### App icon buttons

1. Press an empty slot, then "Create from an open app". Apps that are running with a window are listed with their exe name and window title.
2. Choosing one makes a button that opens the app. Its label is the exe name without the extension, its symbol is "App icon", and "Bring to front if running" is on. Apps whose exe location cannot be read (such as ones running as administrator) cannot be chosen. For a button you already have, choose the target again with "Make from an app" or "Browse" (with "Browse", set the symbol to "App icon" yourself).
3. With "Bring to front if running" on, if a window of that app already exists, DeskSlate brings it to the front instead of starting the app again (no keys are sent; if Windows refuses, the taskbar button flashes). If there is no window, the app starts.
4. The "App icon" symbol can only be chosen on buttons that open an app. It cannot be chosen for a toggle's B side.
5. Only the icon picture (a 96×96 PNG) is sent to the tablet, never the exe location. Apps whose icon cannot be read are shown without a symbol.

### Now playing

- While "Show now playing on the device" under "Features" on the Status page is on (the default), the title, artist and cover art of the song shown in Windows' media controls are sent to the tablet. The strip below the tablet's panel shows the song, previous, play/pause, next and the PC's master volume (it can be hidden in the tablet's settings).
- Tap the song on the strip to see a large cover and a position bar. Tap or drag the bar, or use "−10 s" and "+10 s", to jump within the song. For apps that cannot jump, the bar is only for looking.
- The buttons normally send the same thing as the media keys of a keyboard. While a blocked app (such as a game) is in front, no key is sent; DeskSlate asks the app that plays the song directly through Windows' media controls, so you can stop the music in the middle of a game. Jumping within a song always uses this route. It is refused when the app does not accept it, and during emergency stop.
- It can also be shown as the button value "Now playing" and as the dashboard tile "Now playing" (title and artist as text only; tapping the tile opens the same large song view).
- With "Show now playing on the device" off, nothing is sent to the tablet (and the song is no longer read).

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
- `.bat` and `.cmd` run as `cmd.exe /d /c <path>`. Arguments cannot be registered, and paths containing `& | < > ^ % " , ; = ( ) @` cannot be registered (`cmd.exe` treats them as separators and may run a different file).
- Scripts run with the rights of the user running DeskSlate, never as administrator. If DeskSlate itself was started with "Run as administrator", scripts are not started and the result is a launch failure. Scripts run without a window, in the script's own folder.
- Only one script runs at a time. It is stopped after 60 seconds (`scriptTimeoutSec` in the settings file, 5 to 600).
- "Approve" shows the path, size, modification time and the start of the SHA-256 before approving. Read the script yourself before approving it. If the file changes after approval, it does not run and the tablet shows "Needs approval (on the PC)".
- Approval covers only the registered file itself. If the script calls other files (other scripts, settings, DLLs and so on), changes to those are not detected. Keep those files in a place only you can write to.
- Standard output and standard error appear only in "Run history" on the Safety page (the first 4,000 characters, last 20 runs). They are not saved to a file or sent to the tablet.

### Switching the screen to match an app

Under "Apps that show this page" in "Page settings", add an exe name (for example `code.exe`). When that app comes to the front, the tablet switches to this page. The Dashboard page has the same list (at the top of the right side while no tile is selected). Add a game there, and the tablet shows your CPU and GPU when you start it.

- A dashboard page is shown whatever tab the tablet is on (while the tablet's Settings are open, you see it when you close them). A panel page is shown while the tablet is on the Panel. On any other screen nothing moves, and the page is there the next time you open the Panel.
- With "Go back when you leave the app" on, the tablet returns to the screen from before shortly (1.5 seconds) after you leave the app. If you come back sooner, nothing changes. If you moved to another screen by hand, it stays there. It starts on for apps added on the Dashboard page, and off for apps added on the Panel page.
- One exe can show one panel page and one dashboard page. If you add it to another page, it moves there. With both, the tablet shows the dashboard, and the panel page changes behind it.
- Nothing switches while your finger is on the tablet's screen or while the tablet's keyboard is open. The switch happens when you lift the finger or close the keyboard. If you move to another screen by hand in the meantime, you stay there.
- If the app is already in front when the tablet connects, a page with "Go back when you leave the app" on is shown right away. With it off, the page is shown the next time the app comes to the front.
- Folder pages are never shown this way.
- Nothing switches while "Auto" is off on the tablet (above the panel, or "Switch the screen to match the app in front" in the tablet's Settings).

You can also fill in the exe name with "Pick from apps". It lists the games and apps that are running with a window, front window first. Press one to put its name in the box, then press "Add". Apps closed to the tray are not listed; type the name instead. Some Microsoft Store apps, such as Settings and Calculator, all appear as `applicationframehost.exe`, so they cannot each have their own page. Those listed under their own name work like any other app.

### Using it with Discord

1. On the Safety page, turn on "Use key actions".
2. On the Panel page, press "+ Page" and choose "Discord". One page named "Discord" is added, and the Panel on the tablet switches to it when `discord.exe` comes to the front (if `discord.exe` already shows another page, that stays as it is). The buttons are Push to talk (F13, hold while pressed), Mute (F14), Deafen (F15), Mic, Discord volume up and down, and Discord mute.
3. In Discord, open User Settings, then Keybinds. Add Push to Talk, Toggle Mute and Toggle Deafen; for each, click the field that records the key, then press the matching button on the tablet (Push to talk, Mute, Deafen). F13 to F15 are not on ordinary keyboards, so they do not clash with other keys.
4. In Discord's Voice & Video settings, set the input mode to Push to Talk.

The names of Discord's settings can change between versions.

### Export and import

The "…" button at the top right of the Panel page exports the panel (pages, buttons, actions, the apps that show each page and the pictures you chose for buttons) to one JSON file. Importing replaces the current panel and marks every script as not approved. Before it does, it shows how many actions of each kind run on a press and on a long press, and how many are removed; check them, then press "Replace". You can go back to the previous panel with "Undo" right after, or later with the backups on the Settings page.

The exported file contains the targets, the text to type, the script paths and the pictures as they are; check it before giving it to anyone. After importing a file from someone else, check what the buttons do before you use them. Buttons with changes that are not saved yet are exported as last saved (the number is shown).

## 10. Mixer

The Mixer tab on the tablet and the Mixer page on the PC are the same console. Whichever one you move, the other follows.

- Faders change the volume and the key below each fader mutes it. The strips are the master, the apps (up to 16), system sounds and the microphone. Apps are listed in this order: pinned ones, ones that made a sound within the last 5 minutes, then the others.
- "Output" at the top chooses where the sound goes. It switches Windows' default playback device (including the one used for calls).
- The microphone key toggles the mute of Windows' default recording device.
- The current sound level is shown next to each fader (only while the mixer is on the screen).
- On the PC, "…" on a strip pins the app to the front or hides it. Hidden apps can be brought back from "Hidden apps" at the bottom of the page.

### Volume presets

A preset remembers a playback device together with the master and per-app volumes and mutes under a name (up to 8). Use it when you want different volumes for headphones and speakers.

- Make one: "Save current volumes..." on the PC, or "Save" at the top of the tablet's mixer.
- Apply it: "Apply" on the PC, or "Presets" at the top of the tablet's mixer. A panel button can do it too (action "Volume and mic", "Apply a volume preset"); the button lights up while that preset is in use. The playback device is switched first, then volumes and mutes are restored.
- The preset applied or saved last is "In use", and volume changes after that are saved to it automatically. Nothing is saved while a different playback device is the default, or while the [voice/game balance dial](#voicegame-balance) is leaning.
- For 60 seconds after applying, "Undo" goes back to the playback device and volumes from before.
- With "When the playback device changes, apply that device's preset automatically" (off by default) turned on, the preset is applied by itself, for example when you plug in headphones. It works even when no tablet is connected.

## 11. Scanning and photos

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

## 12. Dashboard and monitors

- On the Dashboard page, create pages (up to 10) and add tiles (up to 24 per page). Tile kinds: Clock, CPU, Memory, Disk, Network, Battery, GPU, CPU temp, GPU temp, Fan, Monitor, Recent quakes, Early warning banner, Now playing, Weather and External.
- Press a kind in the list on the right to add it, then drag tiles on the preview, which looks the same as the tablet, to reorder them (Ctrl+arrow keys with the keyboard). Select a tile to change its title, target and size (small, wide or large). Changes can be undone with "Undo" (Ctrl+Z). On the tablet, tiles fill the screen without gaps.
- Add games or other apps under "Apps that show this page", and the tablet switches to that dashboard page when one of them comes to the front ([Switching the screen to match an app](#switching-the-screen-to-match-an-app)).
- The kind "External" shows a value from a file written by your own tool ([how to write external tiles](ext-tiles.md), in Japanese).
- Tap a tile on the tablet (other than the clock) to open it large. For values that change over time, such as CPU and network, it shows a chart of the last 3 or 30 minutes with the minimum, mean and maximum; put a finger on the chart to read the value at that moment. The tablet collects these values in its memory only while it is connected, so they are gone when the app is closed.
- The kind "Weather" works after you turn on "Show weather" under "Weather" on the Dashboard page, then search for a place and pick it (off by default). The approximate latitude and longitude of that place (rounded to about 1 km) is sent to Open-Meteo every 30 minutes. The size decides how much is shown: small shows the current weather, wide adds the next hours, large adds the next 3 days. Tap the tile on the tablet to see everything. If the weather cannot be fetched, the last one stays for 3 hours, then the reason is shown.
- Values that cannot be read show "—" (for example, battery on a PC without one, or GPU on a PC that does not report it).
- While the tablet shows the dashboard, its screen stays on. To avoid burn-in, the whole view shifts slightly every 60 seconds.
- On the Monitors page you can add up to 20 targets to check from outside: TCP connection, HTTP GET, ping and file modification time. After the set number of failures in a row the target becomes "down"; one success brings it back to "up". Select a target that is down to see what its reason code (`timeout`, `refused` and so on) means, below its last 60 results. State changes are reported to the tablet and the PC.
- **Monitor addresses are stored in plain text in the settings file.** Do not register URLs that contain secrets such as tokens (the log omits everything after `?` in a URL, but the settings file keeps it). HTTP monitors send GET only, carry no credentials and do not read the body. Addresses that contain a user name or password cannot be registered.
- When the PC wakes from sleep, all monitors go back to "unknown" and are checked again, and no alerts are sent for 30 seconds.

## 13. Temperatures and fans (SensorHost and PawnIO)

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

## 14. Earthquakes

Off by default. The data is about earthquakes in Japan.

1. On the Dashboard page, under "Earthquakes", turn on "Show earthquakes". A confirmation says that DeskSlate connects to the P2P Quake server, does not save what it receives, and that safety decisions should be based on announcements from the Japan Meteorological Agency. Press "Show".
2. Add the "Recent quakes" tile (the last 5 earthquake reports) and the "Early warning banner" tile.

- DeskSlate opens one P2P Quake WebSocket (`wss://api.p2pquake.net/v2/ws`) and fetches the history once per connection (`https://api.p2pquake.net/v2/history`). It receives only earthquake information and Earthquake Early Warnings (warning level).
- The server closes connections after about 10 minutes, so reconnecting is normal. After repeated failures, the wait between attempts doubles from 5 seconds up to 300 seconds. While disconnected, the tiles show "Not receiving".
- The Earthquake Early Warning banner appears on the tablet only, as 「緊急地震速報(警報) time epicenter 参考の情報です」 ("for reference only"), and disappears after 180 seconds by default (`quakeBannerSec` in the settings file, 30 to 600). A cancellation changes it to 「緊急地震速報(警報)は取り消されました」 (cancelled). No PC notification is shown.
- Reports can be missing or late. Do not use them for safety decisions ([security.en.md](security.en.md)).
- For development and testing, start DeskSlate with the environment variable `DESKSLATE_QUAKE_SANDBOX=1` to connect to the sandbox (a test server that replays past reports) instead of the live service.

## 15. Situations to watch for

| Situation | What happens / what to do |
|---|---|
| A window running as administrator is in front | Keys, text and mouse input do not reach it. Windows blocks it, and DeskSlate cannot tell that it did not arrive; the tablet shows success. Assume it does not work while an administrator window (an elevated terminal, Task Manager and so on) is in front |
| The app in front changes in the middle of a key action | The remaining steps go to the new app in front. The blocked-app check is repeated for every step |
| The app in front changes while a barcode is being typed | The remaining characters go to the new app in front. The blocked-app check is done once, when typing starts (stopping halfway would leave partial text). Do not touch other windows while it types |
| Typing into a field with Japanese (IME) input on | Digits and letters may go in as unconverted IME text (the same happens with USB barcode readers). DeskSlate does not change the input mode. Turn the IME off before typing |
| The PC is locked | How injected keys and mouse input reach the lock screen has not been checked yet. Turn on emergency stop before locking the PC when you leave |
| The connection dropped right when a barcode was read | The tablet history shows "Not sent". It is not sent after reconnecting (so that old input does not suddenly appear). The camera is closed while disconnected, so nothing can be read then |
| The tablet app went to the background while a pad button was held | The tablet sends a release before stopping. If that does not arrive, the PC releases it after 1 second |
| Emergency stop was turned on while a key or button was held | Every held key and button is released |
| The connection dropped in the middle of a photo | The partial file (`.part`) is deleted; no broken photo is left in the folder. The photo stays on the tablet's screen until the PC has saved it, so you can press "Send" again after reconnecting |
| The port cannot be used | The window says "Port 47816 cannot be used". Change the port on the Settings page |
| Another app uses UDP 47816 (with LAN on) | Only finding the PC by itself stops working. USB still connects, and so does the LAN with the last address or the address you entered. A note appears under "Address of this PC" on the Settings page, and it recovers by itself once the port is free |
| The hotkey cannot be registered | Another app uses the same combination. Change it on the Safety page or use the tray menu |
| The settings file cannot be read | DeskSlate starts with default values **and with operations from the tablet stopped**, and keeps the old file as `settings.broken-<date-time>.json`. The panel and the rest can be restored from "Backups" on the Settings page |
| There is no audio device | The tablet's mixer shows "No playback device." |
| "Something went wrong in the window" appears | The DeskSlate window hit an unexpected error. The tablet keeps working. If the window looks wrong, choose "Exit" in the tray menu and open DeskSlate again. The log keeps only the kind of the error and where it happened |

## 16. Where data is kept, and backups

| Item | Location |
|---|---|
| Settings | `%APPDATA%\DeskSlate\settings.json` |
| Backups of the settings | `%APPDATA%\DeskSlate\backup\` (up to 10) |
| The PC's key | `%APPDATA%\DeskSlate\identity.bin` (protected with DPAPI so only that user can read it) |
| Paired tablets | `%APPDATA%\DeskSlate\devices.json` (only the SHA-256 of each token is kept) |
| Logs | `%LOCALAPPDATA%\DeskSlate\logs\deskslate-<yyyyMMdd>.log` (a new file every 5 MB; deleted after 14 days; the oldest are deleted when they exceed 50 MB in total) |
| Photos | "Save photos to" (default `Pictures\DeskSlate`) |
| Pictures chosen for buttons | `%APPDATA%\DeskSlate\icons\` (small PNG copies) |
| Files for external tiles | `%APPDATA%\DeskSlate\ext\` (written by your own tools; DeskSlate only reads them) |
| Window size | `%APPDATA%\DeskSlate\window.json` |

- "Open folder" on the Settings page opens the folder of the settings and backups, or the folder of the logs.
- Starting with the environment variable `DESKSLATE_DATA_DIR` puts settings and logs under that folder (useful for trying things without touching your real settings).
- Items not on any page (`adbPath`, `autoLaunchAndroidApp`, `scriptTimeoutSec`, `mixerPollMs`, `quakeBannerSec`) are changed by editing `settings.json` directly after quitting DeskSlate. Write `\` as `\\` in JSON (for example `"adbPath": "D:\\platform-tools\\adb.exe"`). Out-of-range values are reset to their defaults.
- The log records only the kind of action and its result. It never records the opened target's path, key contents, typed text, barcode contents, clipboard or photo contents, script output, or anything after `?` in a monitor URL.

### Backups of the settings

In case you delete something by mistake or the settings file breaks, DeskSlate backs up the settings by itself: when it starts (once a day, and after an update), just before a restore, and just before a panel import. It keeps the latest 10.

1. "Backups" on the Settings page lists them with the date and what is inside (pages, buttons, tiles, monitors, presets).
2. Press "Restore", check what is restored and what is kept, then press "Restore" again. If it was the wrong one, press "Undo" right after to go back to the layouts from before (until you leave the Settings page).

| Restored | Kept as it is |
|---|---|
| Panel, dashboard, monitors, mixer pins, hidden apps and volume presets, scanner and pad settings | Emergency stop, everything on the Safety page, how to connect, features on and off, earthquakes and sensors, weather settings, how to connect to OBS, language, photo folder, paired tablets, items not on any page (listed above) |

- A restore removes every script approval. Approve the scripts again on the Panel page before you use them.
- It also removes the "In use" mark of the volume preset. Until you apply a preset again, volume changes are not saved to it.
- A backup holds the same content as the settings file and is not encrypted (it includes registered text and monitor addresses). Only the OBS password is kept in a form that just this user on this PC can read (enter it again if you copy the settings to another PC).
- Pictures chosen for buttons are not in the backups (they stay in the `icons` folder, so they still appear after a restore on the same PC). To copy your settings to another PC, copy the `icons` folder together with `settings.json`.

## 17. Removing DeskSlate

1. If you used temperatures and fans, first turn off "Read temperatures and fans" to remove the task (this asks for administrator approval).
2. Turn off "Start with Windows".
3. Choose "Exit" in the tray menu.
4. Delete the extracted folder, `%APPDATA%\DeskSlate` and `%LOCALAPPDATA%\DeskSlate` (deleting from under `C:\Program Files` asks for administrator approval). Photos stay in their folder.
5. Uninstall DeskSlate from the tablet.
6. If you installed PawnIO and no longer need it, remove it following its publisher's instructions (DeskSlate does not remove it).
