# Hardware Monitor Companion

A desktop companion app (Windows and Linux) and an Android tablet app for PC hardware monitoring. The Windows companion is a C# (.NET 8, WinForms) app; the Linux companion is a .NET 8 console app with a local web dashboard. The tablet app is a standard Java Android app. They replace the old browser dashboard, the separate Windows bridge app, the layout editor and the old tablet app.

The companion app:

- reads the PC sensors (CPU, memory, GPU, storage, network, weather, FPS),
- serves the sensor data and layouts on your local network for the tablet,
- includes the dashboard editor with live values, charts, themes, game profiles and JSON import/export,
- has a system tray icon and closes to the tray, so the bridge keeps serving the tablet while the window is hidden,
- runs on Linux x64 as a console service with the same bridge and tablet protocol, reads sensors from `/proc` and `/sys`, and serves a local web dashboard and layout editor at `http://127.0.0.1:8765/`,
- pairs with the Android tablet app (`android/`, Java), which shows the dashboard, has a connection status pill at the top center of the screen that opens the bridge IP popup, shows a first-launch tutorial that points at the pill, finds the bridge automatically on the local network, applies layouts pushed from the PC (colors, card style, background style, font, wallpaper and tablet settings), and reports the tablet model and screen so the companion matches the tablet 1:1.

![Dashboard](screenshots/dashboard.png)

![Android tablet app](screenshots/android.png)

![First-launch tutorial on the tablet](screenshots/tutorial.png)

## Features

- **C# companion app** – rewritten from Rust to C# on .NET 8 with WinForms. It uses the Windows drawing APIs directly and reads the sensors only when needed, so it uses less CPU and memory than the old version.
- **Built-in sensor bridge** – no separate bridge app is needed. The same program serves the tablet and feeds the editor.
- **Linux companion** – a headless .NET 8 companion for Linux x64 with the same HTTP bridge and UDP discovery as the Windows app. It reads CPU usage and clock, memory, GPU (sysfs and `nvidia-smi`), storage, network, hwmon temperatures, fans and power, battery, and top CPU/RAM processes from `/proc` and `/sys`. The local web dashboard shows live cards, charts and top processes, fills free grid space, lets you drag cards by the `≡ Drag` handle to reorder them, has an Edit button at the bottom center of each card that opens that card in the layout JSON, lists every sensor ID with a copy button, and edits and saves layout JSON; saved layouts and card order sync to the Android tablet.
- **LAN access key** – an optional key in Settings → Connection. When set, tablets and other LAN devices must send the same key (`X-Api-Key` header or `?key=` query). Requests from 127.0.0.1 (this PC) are always allowed. The Android app has an Access key field in the connection popup. The key is saved in `access-key.txt` in the bridge data folder. It is sent as plain text over local HTTP, so it blocks casual LAN access but is not encryption.
- **Linux start at login** – run `./HardwareMonitorCompanion --install-service` to install and enable a systemd user service that starts the companion at login. `--uninstall-service` stops and removes it.
- **Wide sensor support** – CPU package, core, clock, voltage and power sensors through PawnIO for AMD Ryzen (Family 17h/19h), AMD Family 10h–16h and Intel Core CPUs; AMD GPUs (ADL); NVIDIA GPU memory and hot-spot temperatures (PawnIO Nvidia); GPU usage and memory for AMD, NVIDIA and Intel adapters (DXGI/PDH); motherboard Super I/O sensors for Nuvoton NCT677x/679x, ITE IT87xx, Fintek F718xx and Winbond W836xx; Intel PCH temperature; DDR4/DDR5 DIMM temperatures and PMIC values; NVMe and ATA SMART data; AMD RAID; memory and page file; network rates; WHEA error count; weather (Open-Meteo) and RTSS frame rate sensors.
- **Dashboard editor** – grid dashboard, stat cards, charts, sparklines, gauges, thresholds, color-by-value alerts, themes, backgrounds, pages and game profiles. Theme presets are picked from a dropdown list with color swatches and a live mini dashboard preview.
- **Custom-drawn UI** – buttons, dropdown lists, checkboxes, input boxes, number boxes, color chips and the hidden-sensor checklist are custom painted controls, so they follow the theme instead of the default Windows look.
- **Wallpaper sharing** – a chosen wallpaper image is served from the bridge (`/api/v1/wallpaper`) and downloaded by the tablet, so the tablet shows the same background picture.
- **Card editor** – edit a card's title, grid size, charts, sensors, colors, thresholds and more with a live card preview. The editor scrolls with the mouse wheel or the scrollbar, so all sensor settings and color rules are easy to reach. The sensor selector is searchable and shows the full sensor name, unit and hardware group.
- **Top processes in usage graphs** – CPU Usage, RAM Usage and GPU Usage charts show the top 5 processes for that type of usage, grouped by process name. The GPU list uses the same adapter as the GPU graph. Choose Auto, Off, CPU, Memory (RAM) or GPU in the Card Editor, and set the top-process font size from 50% to 200%.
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
- **Installer** – sets up the app, shortcuts, optional start with Windows (starts in the tray at sign-in) and the PawnIO driver.
- **Start with Windows and tray start** – Settings → Connection has a Start with Windows switch that creates or removes the Windows logon task and shows the current status. The task starts the companion in the tray with administrator rights, so the bridge serves the tablet at sign-in. If Windows refuses to create the task, the app shows the error. `--tray` starts the app hidden in the tray.
- **Diagnostics** – Settings → Connection shows a status report with bridge, sensors, tablet, update and Start with Windows status, plus the last log lines. Copy it to the clipboard or open the log folder (`companion.log` in the app data folder).
- **Full backup** – Settings → Import / Export can save and restore one ZIP file with the layout, wallpaper, hidden sensors, tablet layout, device info, LAN access key and port.
- **Automatic updates** – the installed Windows companion checks GitHub on startup and from Settings → Connection → Updates. When a newer release is available, it downloads `HardwareMonitorCompanion-Setup.exe`, verifies its SHA-256 checksum, installs it silently and starts the new version. The Android app downloads the new APK and opens the Android installer (allow app installs for Hardware Monitor the first time). The Linux companion checks GitHub at startup, downloads the Linux x64 tarball, verifies its size and SHA-256 checksum, replaces its binary and restarts. Use `--no-auto-update` or `HWM_NO_AUTO_UPDATE=1` to disable automatic Linux updates, or `--check-update` to check manually.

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

### Linux (x64)

1. Download `HardwareMonitorCompanion-<version>-linux-x64.tar.gz` from the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases).
2. Extract it and start the companion:

   ```bash
   tar -xzf HardwareMonitorCompanion-1.9.0-linux-x64.tar.gz
   ./HardwareMonitorCompanion
   ```

3. Open `http://127.0.0.1:8765/` in a browser for the live dashboard, sensor list and layout editor. The Android tablet connects to the same address and port as on Windows.

Useful options:

```bash
./HardwareMonitorCompanion --port 8765 --bridge-datadir ~/.local/share/HardwareMonitorBridge
./HardwareMonitorCompanion --layout hardware-monitor-layout.json --wallpaper wallpaper.jpg
./HardwareMonitorCompanion --print-sensors
./HardwareMonitorCompanion --check-update
./HardwareMonitorCompanion --no-auto-update
```

Linux requirements:

- Linux x64 with glibc (Ubuntu 20.04+, Debian 11+, Fedora 33+ or newer).
- Read access to `/proc` and `/sys` for the sensors. A normal user account is enough; root is not needed.
- NVIDIA GPU usage, temperature and memory use `nvidia-smi` when it is installed. AMD and Intel GPU data come from `/sys/class/drm` and hwmon.
- The Linux build is a console service with a browser dashboard. It does not use PawnIO, RTSS or the Windows WinForms editor. Automatic updates run only when the companion is a writable file named `HardwareMonitorCompanion` (for example, an extracted tarball or a copy in `/opt/hardwaremonitor`). Development builds and read-only copies are not changed automatically. Set `HWM_NO_AUTO_UPDATE=1` or use `--no-auto-update` to disable automatic updates.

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

Linux /proc + /sys ──► HardwareMonitorCompanion (C# / .NET 8, companion-linux/)
                 ├─ Linux sensor engine (CPU, memory, GPU, storage, network, hwmon ...)
                 ├─ HTTP bridge + web dashboard on 127.0.0.1:8765  ◄──►  tablet (LAN)
                 └─ browser dashboard and layout editor at http://127.0.0.1:8765/
```

| Item | Value |
| --- | --- |
| Tablet / bridge address | `http://<PC IP>:8765` (shown in Settings → Connection) |
| Default port | `8765` (saved port in `port.txt` is used when present) |
| UDP discovery | port `48765`, message `HWMON_BRIDGE_DISCOVER` |
| Bridge data (Windows) | `%LOCALAPPDATA%\HardwareMonitorBridge` (`tablet-layout.json`, `hidden-sensors.json`, `device.json`, `port.txt`) |
| Bridge data (Linux) | `$XDG_DATA_HOME/HardwareMonitorBridge` or `~/.local/share/HardwareMonitorBridge` |
| Editor cache | `%APPDATA%\HardwareMonitorEmulator\layout-cache.json` (same as before) |

Bridge HTTP routes: `/`, `/status`, `/api/v1/sensors` (also `/sensors`), `/api/v1/games`, `/api/v1/layout` (GET, POST), `/api/v1/layout/ack` (POST), `/api/v1/layout/state` (POST), `/api/v1/editor/state?rev=<n>` (includes the last reported `device` and the wallpaper version), `/api/v1/wallpaper` (JPEG of the shared wallpaper), `/api/v1/device` (GET, POST).

## Android tablet app

The tablet app in `android/` is a standard Android app written in Java. It uses only the Android framework (no NDK, no external libraries, no AndroidX) and draws the dashboard with the Android canvas.

- Shows the dashboard from the bridge layout (pages, cards, live values, line charts, gauges, bars, sparklines, min/max, weather, clock and an optional battery indicator) with the monitor-and-pulse launcher icon. The top bar uses the brand, clock, weather, battery and game pill settings from the companion. Weather text is larger for easy reading on the tablet screen. The app follows the device language (English and Finnish).
- **Full look support** – applies the theme colors, card style (solid, glass, liquid, HUD, material, outline), card transparency, background style (solid, gradient, glow, aurora, tonal, wallpaper image), font family (52 bundled Google Fonts), font size (50%–200%) and page rotation of the main dashboard and of each game profile. The custom wallpaper from the companion is downloaded and cached on the tablet.
- **Tablet settings** – battery indicator, screensaver (large clock with pixel shift after the bridge has been offline for the set time, tap to wake), active / screensaver / night-schedule brightness, alert beep when a sensor crosses its alert threshold, and start on tablet boot.
- **Connection status pill** – the pill at the top center of the header shows the connection status (Searching…, Connecting…, Connected · N sensors, No bridge). The pill is also the dashboard IP setting: tap it to open the small **Bridge connection** popup with the PC bridge address (IP:port), an optional **Access key** field, **Save & Connect**, **Find bridge**, **Refresh**, **Close**, live connection status and the tablet device info.
- **First-launch tutorial** – on the first start, an overlay dims the dashboard, highlights the connection pill at the top center and shows a short card: "Set the dashboard IP address". **Set IP address** opens the connection popup; **Later** closes the tutorial. The tutorial is shown once.
- **Automatic bridge detection** – on first start, and again when the saved bridge stops answering, the app sends a UDP discovery probe (`HWMON_BRIDGE_DISCOVER` on port 48765) and connects to the bridge that answers. The address is saved in `config.json`; manual entry is in the connection popup.
- Polls the bridge for sensor data, editor state and pending layout pushes; applies a pushed layout and sends the ack back. If the bridge has no tablet layout yet, the app uploads its cached layout (`layout-cache.json`).
- Reports the device (`Build.MANUFACTURER`, `Build.MODEL`, `Build.DEVICE`, Android version, SDK, screen pixels and dpi) to `/api/v1/device` on every connect. The companion sets the layout resolution to the tablet screen and scales its window to match.
- Runs full screen in landscape, keeps the screen on, hides the system bars, and switches pages by tap or by `pageRotateSec` in the layout.

Download `HardwareMonitorAndroid-1.9.0.apk` from the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases) and install it.

- Android 7.0 (API 24) or newer; target SDK 34.
- One universal APK (no native code).
- Signed for sideload install. All releases use the same signing certificate, so new versions install over older ones.

### Build the Android app

You need JDK 17 and the Android SDK (platform 34, build-tools 34.0.0):

```bash
cd android
./gradlew assembleRelease
```

The APK is written to `android/app/build/outputs/apk/release/app-release.apk`. Set `sdk.dir` in `android/local.properties` if the Android SDK is not in `C:\Android\Sdk`.

### Android signing key

The release build uses the debug key when `android/keystore.properties` is missing. To use a protected signing key, create a keystore and add a local `android/keystore.properties` (ignored by git) with `storeFile`, `storePassword`, `keyAlias` and `keyPassword`. Keep a backup of the keystore: Android only installs updates signed with the same key. Releases up to v1.8.3 were signed with the debug key from the build PC. v1.9.0 uses a protected copy of that same key, so existing tablets can install the update.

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

This publishes the companion, packs the payload and compiles `HardwareMonitorCompanion-Setup.exe` with the .NET Framework compiler that ships with Windows. It also creates the portable Windows zip and the Linux `HardwareMonitorCompanion-<version>-linux-x64.tar.gz` package.

Code signing is optional. Set `HWM_SIGN_PFX` (path to a .pfx) and `HWM_SIGN_PASSWORD`, or set `HWM_SIGN_THUMBPRINT` to a certificate thumbprint in the Windows certificate store. The build script then signs `HardwareMonitorCompanion.exe` and `HardwareMonitorCompanion-Setup.exe` with `signtool.exe` (Windows SDK) and a SHA-256 timestamp. Without these settings it builds unsigned files.

### Releases and build checks

GitHub Actions builds the Windows installer, the Linux companion and the Android APK on every push and pull request (`.github/workflows/build.yml`).

### Build the Linux companion

The Linux companion is in `companion-linux/`. It shares `Model.cs`, `UpdateChecker.cs` and the bridge server with the Windows app and has no NuGet package dependencies.

```bash
cd companion-linux
dotnet build -c Release
./bin/Release/net8.0/HardwareMonitorCompanion --demo-sensors
```

Publish a self-contained single-file Linux x64 build:

```bash
dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o publish/linux-x64
```

### Command-line options

| Option | Effect |
| --- | --- |
| `--port <n>` | Bridge port (default 8765 or the saved `port.txt`) |
| `--bridge-only` | Run only the sensor bridge, without the editor window |
| `--demo-sensors` | Use demo sensors instead of real hardware |
| `--demo-game <name>` | Report a game name with demo sensors (profile testing) |
| `--no-embedded` | Do not start the built-in bridge |
| `--tray` | Start hidden in the system tray (used by the Start with Windows task) |
| `--bridgehost <ip:port>` | Connect the editor to an external bridge |
| `--bridge-datadir <dir>` | Use a different bridge data folder |
| `--datadir <dir>` | Use a different editor data folder |
| `--probe <log>` | Run the sensor readers once and write a log (diagnostics) |
| `--screenshot <file>` | Save a screenshot of the window and exit |
| `--screenshot-delay <ms>` | Wait before the screenshot (default 2500) |
| `--screenshot-size <WxH>` | Window client size for the screenshot |
| `--settings-tab <0-4>` | Open a Settings tab at start |
| `--card <n>` | Open a card in the Card Editor at start |

Linux companion options (`companion-linux/`):

| Option | Effect |
| --- | --- |
| `--port <n>` | Bridge HTTP port (default 8765 or the saved `port.txt`) |
| `--bridge-datadir <dir>` | Bridge data folder (default `$XDG_DATA_HOME/HardwareMonitorBridge` or `~/.local/share/HardwareMonitorBridge`) |
| `--layout <file>` | Import a layout JSON file at start |
| `--wallpaper <file>` | Share a wallpaper JPEG with the tablet |
| `--demo-sensors` | Use moving demo values |
| `--demo-game <name>` | Game name shown in demo mode |
| `--print-sensors` | Read the Linux sensors, print the IDs and values, and exit |
| `--check-update` | Check GitHub for a newer release and print the Linux package link |
| `--no-auto-update` | Do not check for or install updates automatically at startup (`HWM_NO_AUTO_UPDATE=1` also disables this) |
| `--access-key <key>` | Require this key from LAN devices (an empty value turns it off) |
| `--install-service` | Install and enable a systemd user service that starts the companion at login |
| `--uninstall-service` | Stop, disable and remove the systemd user service |
| `--update-api <url>` | Use a custom release feed URL with `--check-update` or automatic updates |
| `--exit-after <ms>` | Stop after the given time (for scripts and tests) |
| `--version` | Print the version and exit |

## Project status

- **v1.9.0** – new Start with Windows switch and tray start at sign-in, optional LAN access key for tablets, Diagnostics panel with log file, full backup and restore, Linux start-at-login service helper, protected Android signing key and automatic build checks. Windows, Linux and Android versions are updated to 1.9.0.
- **v1.8.3** – fixed "Start with Windows" in the Windows installer: the logon task now gets the app path with the correct quotes, so the companion starts at sign-in. If the task cannot be created, the installer now shows a warning instead of failing silently. Windows, Linux and Android versions are updated to 1.8.3.
- **v1.8.2** – dashboard cards now move up into free grid space above them when they fit, on Windows, Linux and Android. Cards can be dragged around by the `≡ Drag` handle in the Windows and Linux dashboards to reorder them; the Edit button is at the bottom center of each card and no longer blocks the drag handle. The Linux web dashboard has the same top-left card placement, drag-to-reorder and card Edit button, and saves the new order automatically. Android is updated to version 1.8.2.
- **v1.8.1** – Linux automatic updates: the Linux companion checks for a newer release at startup, downloads the Linux x64 tarball, verifies its size and SHA-256 checksum, replaces its binary and restarts. Fixed the Linux `/api/v1/games` endpoint, which reported kernel threads and processes as games; Linux game detection is not available, so the list is now empty. The Windows companion has a searchable sensor selector with full sensor names and hardware groups, settings updates that apply in place without reloading, and narrow-window layout fixes in the top bar, Settings view and Card Editor. Android is updated to version 1.8.1.
- **v1.8.0** – Linux support: the Linux x64 companion reads CPU, memory, GPU, storage, network, hwmon temperatures, fans, power, battery and top CPU/RAM processes from `/proc` and `/sys`; serves the same HTTP bridge and UDP discovery as the Windows companion; and has a local web dashboard, sensor list and layout editor at `http://127.0.0.1:8765/` that syncs layouts to the Android tablet. Windows companion and Android app versions now match 1.8.0.

- **v1.7.6** – automatic update download and install: the installed companion downloads the new installer, verifies its checksum, installs it and starts the new version; the Android app downloads the new APK and opens the Android installer. Usage graph top-process lists now have a font size setting (50%–200%) in the Card Editor.
- **v1.7.5** – CPU Usage, RAM Usage and GPU Usage graphs show the top 5 processes for that type of usage. The GPU list uses the same GPU adapter as the graph. The Card Editor has a new Top processes setting (Auto, Off, CPU, Memory, GPU), and existing layouts detect usage charts automatically.
- **v1.7.4** – expanded PawnIO hardware support: Intel CPU temperatures, RAPL power, limits, clocks and voltage; AMD Family 10h–16h CPU temperature, clocks, voltage and C-state residency; Nuvoton NCT677x/679x, ITE IT87xx, Fintek F718xx and Winbond W836xx Super I/O sensors; Intel PCH temperature; NVIDIA GPU memory and hot-spot temperatures; DDR4/DDR5 SMBus support through I801, NCT6793 and Intel Skylake IMC controllers; and DXGI/PDH GPU usage for NVIDIA and Intel adapters.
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
