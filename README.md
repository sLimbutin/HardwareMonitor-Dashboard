# Hardware Monitor Companion

A desktop companion app and an Android tablet app for PC hardware monitoring. The companion is a C# (.NET 8, WinForms) app; the tablet app is a standard Java Android app. They replace the old browser dashboard, the separate Windows bridge app, the layout editor and the old tablet app.

The companion app:

- reads the PC sensors (CPU, memory, GPU, storage, network, weather, FPS),
- serves the sensor data and layouts on your local network for the tablet,
- includes the dashboard editor with live values, charts, themes, game profiles and JSON import/export,
- has a system tray icon and closes to the tray, so the bridge keeps serving the tablet while the window is hidden,
- pairs with the Android tablet app (`android/`, Java), which shows the dashboard, has a connection status pill at the top center of the screen that opens the bridge IP popup, shows a first-launch tutorial that points at the pill, finds the bridge automatically on the local network, applies layouts pushed from the PC (colors, card style, background style, font, wallpaper and tablet settings), and reports the tablet model and screen so the companion matches the tablet 1:1.

![Dashboard](screenshots/dashboard.png)

![Android tablet app](screenshots/android.png)

![First-launch tutorial on the tablet](screenshots/tutorial.png)

## Features

- **C# companion app** – rewritten from Rust to C# on .NET 8 with WinForms. It uses the Windows drawing APIs directly and reads the sensors only when needed, so it uses less CPU and memory than the old version.
- **Built-in sensor bridge** – no separate bridge app is needed. The same program serves the tablet and feeds the editor.
- **Wide sensor support** – CPU package and core sensors through PawnIO, AMD GPU (ADL), NVMe and ATA SMART data, AMD RAID, motherboard Super I/O sensors, DIMM temperatures, memory and page file, network rates, WHEA error count, weather (Open-Meteo) and RTSS frame rate sensors.
- **Dashboard editor** – grid dashboard, stat cards, charts, sparklines, gauges, thresholds, color-by-value alerts, themes, backgrounds, pages and game profiles. Theme presets are picked from a dropdown list with color swatches and a live mini dashboard preview.
- **Custom-drawn UI** – buttons, dropdown lists, checkboxes, input boxes, number boxes, color chips and the hidden-sensor checklist are custom painted controls, so they follow the theme instead of the default Windows look.
- **Wallpaper sharing** – a chosen wallpaper image is served from the bridge (`/api/v1/wallpaper`) and downloaded by the tablet, so the tablet shows the same background picture.
- **Card editor** – edit a card's title, grid size, charts, sensors, colors, thresholds and more with a live card preview. The editor scrolls with the mouse wheel or the scrollbar, so all sensor settings and color rules are easy to reach.
- **Google Fonts** – 52 Google Font families are built into the companion and tablet apps. Pick a font in Settings → Appearance with a live preview; old system font names map to matching Google fonts. Text size scales from 50% to 200%.
- **Clock, weather and battery styles** – pick a clock style (Classic, Card, Minimal, Bold accent, Neon), a weather style (Inline, Compact, Card, Stacked, Text only) and a battery style (Icon, Pill, Bar, Text only, Segments) in Settings → Appearance. A small live preview shows the result before you close Settings. The tablet applies the same styles.
- **Customizable top bar** – edit the dashboard top bar in detail: height, side padding, background and bottom border, background opacity, brand text and size, two-color brand, profile pill and prefix, clock/weather size scales, and game pill visibility and style (Pill, Outline, Text only). All changes show in the live preview and are sent to the tablet.
- **Device language** – the companion and tablet apps follow the device language. English and Finnish are supported. You can override the language in Settings → Appearance.
- **Game profiles** – pick the game executable from running apps or browse for an .exe file. RTSS is used only to check when the profile's process is running full screen.
- **Hidden sensors** – hide any sensor from the editor and from the tablet in Settings → Connection.
- **Tablet sync** – the tablet polls the bridge for pending layouts and confirms them. The last tablet layout is stored in `tablet-layout.json`, the same file the old bridge used, so existing tablets keep working.
- **Device detection and 1:1 match** – the Android app reads the tablet model, Android version and screen resolution and posts them to the bridge (`/api/v1/device`, saved in `device.json`). The companion sets the layout canvas to the tablet resolution, shows the tablet in Settings → Connection, and scales its window to the tablet shape. The window stays resizable.
- **Tray icon and close to tray** – the tray icon shows or hides the window, and the app keeps running in the tray when you close the window. Left-click the tray icon or use **Open Hardware Monitor** to bring the window back; **Exit** in the tray menu quits for real. The sensor bridge keeps running while the window is hidden.
- **App icons** – the companion window, the exe, the installer, the tray icon and the Android launcher icon share the same monitor-and-pulse icon (adaptive icon on Android 8+).
- **FPS and game detection** – reads FPS, frame time and 1% low from RivaTuner Statistics Server when it is running, and detects the running game for game profiles.
- **Installer** – sets up the app, shortcuts, optional start with Windows and the PawnIO driver.

## Download and install

1. Download `HardwareMonitorCompanion-Setup.exe` from the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases).
2. Run the installer. It asks for administrator rights.
3. Keep the default options and click **Install**.

The installer:

- copies the app to `C:\Program Files\Hardware Monitor Companion`,
- stops the old sensor app and removes its logon task, so the companion can use port 8765,
- installs the PawnIO driver when it is missing (needed for CPU, motherboard and DIMM sensors),
- creates a Start Menu shortcut, an optional desktop shortcut and an optional "Start with Windows" task,
- adds an uninstall entry to Windows.

There is also a portable zip (`HardwareMonitorCompanion-<version>-win64.zip`). Extract it and run `HardwareMonitorCompanion.exe` as administrator.

### Requirements

- Windows 10 or 11, 64-bit.
- Administrator rights. The app needs them for PawnIO hardware access; the manifest asks for them at start.
- Optional: RivaTuner Statistics Server (RTSS) for FPS sensors.
- Optional: the tablet app on the same local network.

### Notes

- The app listens on TCP port **8765** and answers UDP discovery on port **48765**. Allow these ports in Windows Firewall when asked, or run the old firewall helper if the tablet cannot connect.
- If the old bridge app is still running, close it first, or let the installer stop it for you.
- CPU, motherboard and DIMM sensors stay empty when the app does not run as administrator.
- Closing the window with **X** hides the app to the tray. To stop the bridge and exit, right-click the tray icon and choose **Exit**.

## How it works

```
PC sensors ──► HardwareMonitorCompanion (C# / .NET 8)
                 ├─ sensor engine (PawnIO, GPU, SMART, RTSS, weather ...)
                 ├─ HTTP bridge on 127.0.0.1:8765  ◄──►  tablet (LAN)
                 └─ dashboard editor (WinForms, GDI+) ── connects to its own bridge
```

| Item | Value |
| --- | --- |
| Tablet / bridge address | `http://<PC IP>:8765` (shown in Settings → Connection) |
| Default port | `8765` (saved port in `port.txt` is used when present) |
| UDP discovery | port `48765`, message `HWMON_BRIDGE_DISCOVER` |
| Bridge data | `%LOCALAPPDATA%\HardwareMonitorBridge` (`tablet-layout.json`, `hidden-sensors.json`, `device.json`, `port.txt`) |
| Editor cache | `%APPDATA%\HardwareMonitorEmulator\layout-cache.json` (same as before) |

Bridge HTTP routes: `/`, `/status`, `/api/v1/sensors` (also `/sensors`), `/api/v1/games`, `/api/v1/layout` (GET, POST), `/api/v1/layout/ack` (POST), `/api/v1/layout/state` (POST), `/api/v1/editor/state?rev=<n>` (includes the last reported `device` and the wallpaper version), `/api/v1/wallpaper` (JPEG of the shared wallpaper), `/api/v1/device` (GET, POST).

## Android tablet app

The tablet app in `android/` is a standard Android app written in Java. It uses only the Android framework (no NDK, no external libraries, no AndroidX) and draws the dashboard with the Android canvas.

- Shows the dashboard from the bridge layout (pages, cards, live values, line charts, gauges, bars, sparklines, min/max, weather, clock and an optional battery indicator) with the monitor-and-pulse launcher icon. The top bar uses the brand, clock, weather, battery and game pill settings from the companion. Weather text is larger for easy reading on the tablet screen. The app follows the device language (English and Finnish).
- **Full look support** – applies the theme colors, card style (solid, glass, liquid, HUD, material, outline), card transparency, background style (solid, gradient, glow, aurora, tonal, wallpaper image), font family (52 bundled Google Fonts), font size (50%–200%) and page rotation of the main dashboard and of each game profile. The custom wallpaper from the companion is downloaded and cached on the tablet.
- **Tablet settings** – battery indicator, screensaver (large clock with pixel shift after the bridge has been offline for the set time, tap to wake), active / screensaver / night-schedule brightness, alert beep when a sensor crosses its alert threshold, and start on tablet boot.
- **Connection status pill** – the pill at the top center of the header shows the connection status (Searching…, Connecting…, Connected · N sensors, No bridge). The pill is also the dashboard IP setting: tap it to open the small **Bridge connection** popup with the PC bridge address (IP:port), **Save & Connect**, **Find bridge**, **Refresh**, **Close**, live connection status and the tablet device info.
- **First-launch tutorial** – on the first start, an overlay dims the dashboard, highlights the connection pill at the top center and shows a short card: "Set the dashboard IP address". **Set IP address** opens the connection popup; **Later** closes the tutorial. The tutorial is shown once.
- **Automatic bridge detection** – on first start, and again when the saved bridge stops answering, the app sends a UDP discovery probe (`HWMON_BRIDGE_DISCOVER` on port 48765) and connects to the bridge that answers. The address is saved in `config.json`; manual entry is in the connection popup.
- Polls the bridge for sensor data, editor state and pending layout pushes; applies a pushed layout and sends the ack back. If the bridge has no tablet layout yet, the app uploads its cached layout (`layout-cache.json`).
- Reports the device (`Build.MANUFACTURER`, `Build.MODEL`, `Build.DEVICE`, Android version, SDK, screen pixels and dpi) to `/api/v1/device` on every connect. The companion sets the layout resolution to the tablet screen and scales its window to match.
- Runs full screen in landscape, keeps the screen on, hides the system bars, and switches pages by tap or by `pageRotateSec` in the layout.

Download `HardwareMonitorAndroid-1.7.3.apk` from the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases) and install it.

- Android 7.0 (API 24) or newer; target SDK 34.
- One universal APK (no native code).
- Signed with the standard debug key (sideload install).

### Build the Android app

You need JDK 17 and the Android SDK (platform 34, build-tools 34.0.0):

```bash
cd android
./gradlew assembleRelease
```

The APK is written to `android/app/build/outputs/apk/release/app-release.apk`. Set `sdk.dir` in `android/local.properties` if the Android SDK is not in `C:\Android\Sdk`.

## Build from source

You need the .NET 8 SDK (Windows x64). The companion has no NuGet package dependencies.

```powershell
cd companion
dotnet build -c Release
```

Or publish a self-contained single-file exe:

```powershell
cd companion
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

The app looks for the PawnIO module files in `pawnio\modules` next to the exe. In the source tree they are in `pawnio\modules`; copy them next to the built exe, or run the installer build from the repository root:

```powershell
.\build-installer.ps1
```

This publishes the companion, packs the payload and compiles `HardwareMonitorCompanion-Setup.exe` with the .NET Framework compiler that ships with Windows. It also creates the portable zip.

### Command-line options

| Option | Effect |
| --- | --- |
| `--port <n>` | Bridge port (default 8765 or the saved `port.txt`) |
| `--bridge-only` | Run only the sensor bridge, without the editor window |
| `--demo-sensors` | Use demo sensors instead of real hardware |
| `--demo-game <name>` | Report a game name with demo sensors (profile testing) |
| `--no-embedded` | Do not start the built-in bridge |
| `--bridgehost <ip:port>` | Connect the editor to an external bridge |
| `--bridge-datadir <dir>` | Use a different bridge data folder |
| `--datadir <dir>` | Use a different editor data folder |
| `--probe <log>` | Run the sensor readers once and write a log (diagnostics) |
| `--screenshot <file>` | Save a screenshot of the window and exit |
| `--screenshot-delay <ms>` | Wait before the screenshot (default 2500) |
| `--screenshot-size <WxH>` | Window client size for the screenshot |
| `--settings-tab <0-4>` | Open a Settings tab at start |
| `--card <n>` | Open a card in the Card Editor at start |

## Project status

- **v1.7.3** – added update checking to the companion and tablet apps. The companion checks on startup and from Settings → Connection → Updates; the tablet checks on startup and from the connection popup. Both show the current version, say when a newer release is available, and open the GitHub release page.
- **v1.7.2** – top bar redesign: items are measured and spaced evenly, battery no longer reserves empty space, and clock, weather and battery each have 8 styles. You can reorder clock, weather, battery and game from the companion settings, and set a separate battery scale and item gap. On the tablet, tap the weather in the top bar to open full details with feels-like temperature, humidity, wind, rain, pressure, hourly forecast and daily forecast.
- **v1.7.1** – game profiles now select the executable from running apps or a file browser; RTSS only checks whether the profile's process is running full screen. Fixed the profile editor not opening, finished Finnish translations in the companion and tablet apps, and fixed truncated buttons in Finnish.
- **v1.7.0** – overhauled dashboard top bar with detailed settings (height, padding, background, brand text and size, profile pill, clock/weather scales, game pill styles); the companion and tablet apps follow the device language (English and Finnish).
- **v1.6.0** – live preview of the header clock, weather and battery styles in Settings → Appearance; battery indicator styles (Icon, Pill, Bar, Text only, Segments); larger weather text on the tablet.
- **v1.5.0** – clock styles (Classic, Card, Minimal, Bold accent, Neon) and weather styles (Inline, Compact, Card, Stacked, Text only) in Settings → Appearance; the companion and tablet apps draw the selected styles.
- **v1.4.1** – mouse wheel scrolling works over dropdown menus, the hidden sensors list, Settings and the Card Editor; dropdowns and the hidden sensors list have a draggable scrollbar.
- **v1.4.0** – 52 Google Fonts with a live preview in the companion and tablet apps; font size range 50%–200%; theme previews and color swatches; larger Settings text; scrollable Card Editor.
- **v1.3.0** – the companion app has a custom-drawn UI (dropdown menus, checkboxes, input and number boxes, color chips) with theme presets in a dropdown list; the tablet applies all dashboard and profile look settings plus the shared custom wallpaper; the connection pill moved to the top center of the screen; the tablet gets battery, screensaver, brightness schedule, alert beep and start-on-boot support; paint and network optimizations on both apps.
- **v1.2.0** – the companion app is rewritten in C# (.NET 8, WinForms) with a tray icon; the Android app has a connection status pill that opens the bridge IP popup, and a first-launch tutorial that points to the pill; fresh screenshots and website.
- **v1.0.1** – the Android tablet app is now a standard Java Android app: automatic UDP bridge detection, device reporting, cached layout upload, full screen dashboard with pages, charts, gauges and bars.
- **v1.0** – first release of the companion app and the Android tablet app: desktop app, embedded sensor bridge, dashboard editor, hidden sensors, close to tray, device detection with 1:1 tablet match, app icons and installer.

## Credits

- [PawnIO](https://pawnio.eu/) – signed driver and modules for low-level hardware access. The module files in `pawnio/modules` are redistributed with their license (`pawnio/modules/COPYING`).
- [Google Fonts](https://fonts.google.com/) – bundled font families (SIL Open Font License, see `companion/assets/fonts/OFL.txt`).
- Open-Meteo – weather data.
- RTSS (RivaTuner Statistics Server) – frame rate data.
- .NET 8 and Windows Forms – desktop UI toolkit.

## License

MIT – see [LICENSE](LICENSE).
