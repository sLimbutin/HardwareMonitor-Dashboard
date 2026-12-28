# Hardware Monitor

[![Build](https://github.com/sLimbutin/HardwareMonitor-Dashboard/actions/workflows/build.yml/badge.svg)](https://github.com/sLimbutin/HardwareMonitor-Dashboard/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/sLimbutin/HardwareMonitor-Dashboard)](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

Hardware Monitor shows live PC sensor data on the PC and on an Android tablet.
It is a complete kit with three parts:

- a **Windows companion** for Windows 10 and 11 (C#, .NET 8, WinForms) with the dashboard editor, system tray and built-in sensor bridge,
- a **Linux companion** for Linux x64 (.NET 8 console app) with a browser dashboard, layout editor and the same sensor bridge,
- an **Android tablet app** (Java) that shows the dashboard full screen and stays in sync with the PC.

The PC app reads the hardware sensors, draws the dashboard, and serves the data and layouts to the tablet on your local network. The tablet reports its screen size and model, so the layout matches the tablet 1:1. A wallpaper, theme, card style, font and every card on the dashboard look the same on both screens.

![Hardware Monitor dashboard with live sensor charts, gauges and top process lists](screenshots/dashboard.png)

## Components

| Part | Folder | Technology | Role |
| --- | --- | --- | --- |
| Windows companion | `companion/` | C# 12, .NET 8, WinForms, GDI+ | Reads sensors, runs the built-in HTTP bridge, dashboard editor, tray icon, installer and updater |
| Linux companion | `companion-linux/` | C# 12, .NET 8 | Reads `/proc` and `/sys`, serves the browser dashboard and layout editor, runs the bridge and discovery |
| Android tablet app | `android/` | Java, Android SDK 34, no external libraries | Fullscreen dashboard, bridge client, layout cache, device reporting, tablet settings |
| Windows installer | `installer/` | C#, .NET Framework compiler | Installs the app, shortcuts, PawnIO driver and Start with Windows task |
| Website | `website` branch | HTML, CSS, JavaScript | Public download and feature page: <https://slimbutin.github.io/HardwareMonitor-Dashboard/> |

## Features

### Dashboard and editor

- **Free dashboard canvas** – cards sit at free pixel positions on the dashboard canvas, with no column limit. Legacy grid layouts still open and keep their places. In **Edit layout** mode, drag cards to move them and pull the corner grip to resize them. Drag each chart and sensor block inside its card, or resize it from its corner grip. Click a chart or sensor block to open its options. Click **+ Sensor** or **+ Chart** on a card to add a sensor or chart. To remove a chart, click the chart block and click **Delete** in its options popup. Layout changes save automatically. Edit layout also works when Kiosk mode is on.
- **Card types** – stat cards, charts, gauges, bars, quick stats, clocks, distribution, ranking, multi-line, stacked area and vertical bar charts, sparklines, linked sensor rows, min/max values, alert thresholds and color-by-value rules. Quick stats shows the average, minimum and maximum of the chart history. Clock shows the time and date with no sensor. Distribution shows a histogram of the chart history values. Ranking shows the top processes as ranked bars with a bar for each process. Multi-line and stacked area charts use a compare sensor as the second series. Vertical bar shows the live value as one bar that fills from the bottom to the top. Charts can show threshold zones: amber shading above the warning zone and red shading above the critical zone.
- **Card presets** – in Settings → Cards → Add cards, add ready-made cards: CPU overview, CPU core usage, Thermals, Fans, Storage & network, Gaming, Process leaderboard and Clock. Presets pick matching sensors from the live sensor list. CPU core usage adds one bar for each core usage sensor.
- **Top processes in usage graphs** – CPU Usage, RAM Usage, GPU Usage and GPU Memory charts can show the top 5 processes for that resource, grouped by process name. The GPU lists use the same adapter as the GPU chart. Choose Auto, Off, CPU, Memory (RAM), GPU or Memory (VRAM) in the Card Editor, and set the list font size from 50% to 200%. VRAM values are per-process dedicated GPU memory on Windows; the Linux companion leaves the VRAM list empty.
- **Card editor** – edit title, page, position and size (pixels or automatic), sensor columns, chart layout, sensors, converters, decimals, colors, thresholds, block positions and more, with a live card preview. The sensor selector is searchable and shows the full sensor name, unit and hardware group.
- **Pages and game profiles** – create dashboard pages and per-game profiles. A profile uses the game executable, picked from running apps or with a file browser. Page rotation is optional. RTSS is used only to check whether a game profile is running full screen.
- **Theme presets** – pick a theme from a dropdown with color swatches and a live mini dashboard preview. Themes control background, cards, accent, text, muted text and borders.
- **Card and background styles** – card styles: solid, glass, liquid, HUD, material, outline. Background styles: solid, gradient, glow, aurora, tonal, wallpaper image. Card transparency is adjustable.
- **Google Fonts** – 52 font families are bundled in the companion and tablet apps. Pick a font with a live preview in Settings → Appearance; text size scales from 50% to 200%.
- **Clock, weather and battery styles** – choose a clock style (Classic, Card, Minimal, Bold accent, Neon), weather style (Inline, Compact, Card, Stacked, Text only) and battery style (Icon, Pill, Bar, Text only, Segments). A live preview shows the result before you close Settings, and the tablet draws the same styles.
- **Customizable top bar** – adjust height, side padding, background, bottom border, background opacity, brand text and size, two-color brand, profile pill and prefix, clock and weather size, item order, gap, battery scale, and game pill visibility and style (Pill, Outline, Text only).
- **Custom-drawn Windows UI** – buttons, dropdowns, checkboxes, input boxes, number boxes, color chips and the hidden-sensor checklist follow the active theme instead of the default Windows look.
- **Language** – the companion and tablet apps follow the device language. English and Finnish are supported; the language can be overridden in Settings → Appearance.

### Sensors

- **CPU** – package, core, clock, voltage and power sensors through PawnIO for AMD Ryzen (Family 17h/19h), AMD Family 10h–16h and Intel Core processors. Intel also includes RAPL power, limits, clocks, voltage and C-state residency. AMD Family 10h–16h includes temperature, clocks, voltage and C-state residency.
- **GPU** – AMD GPUs through ADL; NVIDIA memory and hot-spot temperatures through PawnIO Nvidia; GPU usage and memory for AMD, NVIDIA and Intel adapters through DXGI/PDH. Linux reads `/sys/class/drm`, hwmon and `nvidia-smi`.
- **Motherboard** – Super I/O sensors for Nuvoton NCT677x/679x, ITE IT87xx, Fintek F718xx and Winbond W836xx; Intel PCH temperature.
- **Memory** – DDR4/DDR5 DIMM temperatures and PMIC values through SMBus controllers (I801, NCT6793, Intel Skylake IMC), plus memory used, free and load, and page file usage.
- **Storage** – NVMe and ATA SMART data (temperatures, health, activity, read/write rates) and AMD RAID arrays.
- **Network, fans and power** – network download/upload rates; fan, pump, voltage, power and battery sensors from supported Super I/O, GPU and hwmon sources.
- **System health and extras** – WHEA error count, top CPU/RAM/GPU/VRAM processes, weather from Open-Meteo, and FPS, frame time and 1% low from RivaTuner Statistics Server (RTSS).
- **Linux sensors** – CPU usage and clock, memory, GPU, storage, network, hwmon temperatures, fans and power, battery, and top CPU/RAM processes from `/proc` and `/sys`.
- **Hidden sensors** – hide any sensor from the editor and the tablet in Settings → Connection.

### Live sensor updates

- **Fast sensor loop** – the bridge reads the light sensors every **250 ms** (4 updates per second) by default. Set the environment variable `HWMON_REFRESH_MS` to override the interval. Accepted values are 250–10000 ms; other values are ignored and the default 250 ms is used. 250 ms is the tested floor: it keeps CPU use low and stays smooth.
- **Slow sensor loop** – heavy or blocking work runs on its own 1 s loop, separate from the fast loop: top processes, drive and S.M.A.R.T. scans, DIMM PMIC values, AMD RAID status and status text (PawnIO, RTSS). These rows update about once per second. AMD RAID status is polled every 12 s.
- **Live stream (SSE)** – `GET /api/v1/sensors/stream` (also `/sensors/stream`) is a Server-Sent Events stream. It sends `retry: 1000` when a client connects, one `data:` snapshot per frame, and a `: ping` comment every 10 s to keep the connection alive. The optional query `interval=MS` (250–60000 ms, default 250 ms) sets how often a client gets a frame: the stream sends the newest snapshot at each interval and never faster than the bridge fast loop. Values outside the range are clamped. Up to 8 stream clients are served at once; extra clients get `503` with `{"ok":false,"error":"too many stream clients"}`. Each stream client runs on its own background thread, so streams do not starve other bridge requests.
- **Stream with polling fallback** – the Android app, the Windows editor and the Linux browser dashboard read snapshots from the live stream. The Windows editor and the Android app open the stream at their refresh interval (`?interval=MS`), and they reopen the stream with the new value when the interval changes. The Linux browser dashboard uses the default 250 ms. If the stream is not available (an older bridge answers `404`, the bridge refuses the stream, or the stream stops), the client falls back to polling `GET /api/v1/sensors` and tries the stream again later. The editor retries after 1 s when the stream drops and after 30 s when the bridge refuses it; the Android app does the same.
- **Refresh interval (250–60000 ms)** – Settings → Live updates → **Refresh interval (ms)** sets how often live sensor values update in the editor and on the tablet. It accepts 250–60000 ms in steps of 250 ms; 250 ms is the fastest (4 updates per second). The value is stored as `refreshMs` in the layout and sent to the tablet. It also sets how often the editor and the tablet poll `GET /api/v1/sensors` when the live stream is not available. New layouts start at 250 ms; saved layouts keep their stored value. The editor and the Android app clamp smaller saved values to 250 ms, and the stream clamps values to 250–60000 ms.
- **Charts and sparklines** – chart history and sparklines keep one sample per second even when snapshots arrive 4 times a second, so chart windows keep their length.

### Android tablet app

- **Fullscreen dashboard** – landscape dashboard with pages, cards, live values, line charts, gauges, bars, vertical bars, quick stats, clocks, distributions, process rankings, multi-line and stacked area charts, sparklines, min/max, weather, clock, battery indicator and game pill. It follows the PC layout and look: theme colors, card style, transparency, background style, bundled fonts, text size, widget styles, wallpaper and per-profile settings.
- **Connection status pill** – the pill at the top center of the screen shows Searching…, Connecting…, Connected · N sensors or No bridge. Tap it to open **Bridge connection**: PC bridge address (IP:port), optional **Access key** field, **Save & Connect**, **Find bridge**, **Refresh**, **Close**, live status, device info and update buttons.
- **First-launch tutorial** – on the first start, an overlay dims the dashboard, highlights the connection pill and shows a short card that points to it. **Set IP address** opens the connection popup; **Later** closes the tutorial. The tutorial is shown once.
- **Automatic bridge detection** – on first start, and again when the saved bridge stops answering, the app sends a UDP discovery probe (`HWMON_BRIDGE_DISCOVER` on port 48765) and connects to the bridge that answers. The address is saved in the app's `config.json`.
- **Live sensor stream with polling fallback** – the tablet reads sensor snapshots from `GET /api/v1/sensors/stream?interval=<refreshMs>` at the layout's refresh interval (250–60000 ms; 250 ms gives 4 updates per second). When the layout changes the interval, the app reconnects the stream. If the stream is not available or stops, the app polls `GET /api/v1/sensors` at the same interval and retries the stream later.
- **Layout sync** – the tablet polls editor state and pending layouts, applies a pushed layout and sends an acknowledgment. If the bridge has no tablet layout yet, the app uploads its cached layout.
- **Tablet layout editing** – tap **Edit layout** on the dashboard to drag and resize cards, drag and resize chart and sensor blocks, tap a block for all sensor or chart options, tap **+ Sensor** or **+ Chart** on a card to add a sensor or chart, and tap **Delete** in chart options to remove a chart. Changes save to the bridge. Turn on **Lock tablet editing** in the desktop companion Settings (Kiosk & tablet) to hide **Edit layout** on the tablet and show a small **Locked from PC** note there. The same section shows the lock state reported by the tablet.
- **Device detection and 1:1 match** – the app reports manufacturer, model, device name, Android version, SDK, screen pixels and dpi to the bridge (`/api/v1/device`). The companion sets its layout canvas to the tablet resolution, shows the tablet in Settings → Connection, and scales its window to the tablet shape. The window stays resizable.
- **Tablet settings** – battery indicator, screensaver with a large clock and pixel shift when the bridge is offline, active/screensaver/night-schedule brightness, alert beep on sensor thresholds, and start on tablet boot.
- **Wallpaper sharing** – a chosen wallpaper image is served from the bridge (`/api/v1/wallpaper`) and downloaded by the tablet, so both show the same background picture.
- **Requirements** – Android 7.0 (API 24) or newer, target SDK 34. One universal APK with no native code. The app runs full screen in landscape, keeps the screen on and hides the system bars.

### Maintenance and reliability

- **Built-in sensor bridge** – no separate bridge app is needed. The same companion program serves the tablet and feeds the editor on TCP port 8765 and answers UDP discovery on port 48765. It pushes live sensor snapshots about 4 times a second through the SSE stream.
- **System tray** – the tray icon shows or hides the window, and closing the window with **X** keeps the app running in the tray. Left-click the tray icon or choose **Open Hardware Monitor** to bring the window back. Choose **Exit** in the tray menu to stop the bridge and quit the app. The sensor bridge keeps serving the tablet while the window is hidden.
- **Start with Windows** – Settings → Connection has a **Start with Windows** switch. It creates or removes a Windows logon task with administrator rights and shows the current status. The task starts the companion in the tray (`--tray`) at sign-in, so the bridge serves the tablet immediately. If Windows refuses to create the task, the app shows the error.
- **LAN access key** – an optional key in Settings → Connection. When set, LAN devices must send the same key in the `X-Api-Key` header or as `?key=` in the query string. Requests from 127.0.0.1 (this PC) are always allowed. The Android app has an **Access key** field in the connection popup. The key is saved in `access-key.txt` in the bridge data folder. It is sent as plain text over local HTTP, so it blocks casual LAN access but is not encryption.
- **Diagnostics** – Settings → Connection shows a status report with bridge, sensors, tablet, update and Start with Windows status, plus the last log lines. Copy the report to the clipboard or open the log folder. The log is `companion.log` in the app data folder and rotates at 512 KB.
- **Beta feedback** – the top of Settings → Connection shows a short What's new in 2.0 panel, a beta note and a Report a problem link. The link opens a new GitHub issue. The copy button copies the diagnostics report, the last 120 lines of `companion.log` and the last 30 lines of `companion.log.old`.
- **Full backup** – Settings → Import / Export can save and restore one ZIP file with the dashboard layout, wallpaper, hidden sensors, tablet layout, device info, LAN access key and port. A wrong or foreign ZIP is rejected, and restore resets stale known files before writing the backup.
- **Automatic updates** – the installed Windows companion checks GitHub on startup and from Settings → Connection → Updates. When a newer release exists, it downloads `HardwareMonitorCompanion-Setup.exe`, verifies the SHA-256 checksum, installs it silently and starts the new version. The Android app downloads the new APK and opens the Android installer (allow app installs for Hardware Monitor the first time). The Linux companion checks at startup, downloads the Linux x64 tarball, verifies its size and SHA-256 checksum, replaces its binary and restarts.
- **App icons** – the companion window, exe, installer, tray icon and Android launcher icon share the monitor-and-pulse icon (adaptive icon on Android 8+).

### Linux companion

- **Headless service** – a .NET 8 console app for Linux x64 with the same HTTP bridge and UDP discovery as the Windows app.
- **Browser dashboard** – open `http://127.0.0.1:8765/` for live cards, charts, gauges, vertical bars, quick stats, clocks, distributions, process rankings, multi-line and stacked area charts and top processes. Cards keep their free positions from the layout, and legacy layouts fill the grid. Click **Edit layout** to drag and resize cards and blocks, click a sensor or chart block for all its options, click **+ Sensor** or **+ Chart** on a card to add a sensor or chart, click **Delete** in chart options to remove a chart, and click **Done** to finish. The **Layout** tab has card presets: CPU overview, CPU core usage, Thermals, Fans, Storage & network, Gaming, Process leaderboard and Clock. Edits save automatically to the bridge. In normal mode, the **Edit** button at the bottom center of each card opens that card in the layout JSON. A sensor list shows every sensor ID with a copy button. Live values come from the SSE stream, with polling fallback when the stream is not available.
- **Layout sync** – layouts, card positions and block edits saved in the browser editor are sent to the Android tablet through the bridge.
- **Start at login** – run `./HardwareMonitorCompanion --install-service` to install and enable a systemd user service that starts the companion at login. `--uninstall-service` stops, disables and removes it.
- **Automatic updates** – enabled by default when the companion is a writable file named `HardwareMonitorCompanion` (for example, an extracted tarball or a copy in `/opt/hardwaremonitor`). Development builds and read-only copies are not changed automatically. Set `HWM_NO_AUTO_UPDATE=1` or use `--no-auto-update` to disable updates. Use `--check-update` to check manually.

## Screenshots

| Card editor | Appearance settings |
| --- | --- |
| ![Card editor with live preview and chart settings](screenshots/card-editor.png) | ![Appearance settings with theme preset and live preview](screenshots/settings.png) |

| Connection, updates and Start with Windows | Full backup and restore |
| --- | --- |
| ![Connection settings with bridge status, updates and Start with Windows](screenshots/connection.png) | ![Import and export settings with full backup and restore](screenshots/backup.png) |

| Android tablet dashboard | Tablet connection popup |
| --- | --- |
| ![Android tablet app showing the same dashboard](screenshots/android.png) | ![Bridge connection popup with address, access key and updates](screenshots/android-connection.png) |

![First-launch tutorial on the tablet](screenshots/tutorial.png)

## Download and install

All files are on the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases).
Release v2.0.1-beta includes:

| File | Platform |
| --- | --- |
| `HardwareMonitorCompanion-Setup.exe` | Windows 10/11 installer |
| `HardwareMonitorCompanion-2.0.1-beta-win64.zip` | Windows portable build |
| `HardwareMonitorCompanion-2.0.1-beta-linux-x64.tar.gz` | Linux x64 build |
| `HardwareMonitorAndroid-2.0.1-beta.apk` | Android tablet app |

### Windows

1. Download `HardwareMonitorCompanion-Setup.exe` from the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases).
2. Run the installer. It asks for administrator rights.
3. Keep the default options and click **Install**.

The installer:

- copies the app to `C:\Program Files\Hardware Monitor Companion`,
- stops an older sensor app and removes its logon task, so the companion can use port 8765,
- installs the PawnIO driver when it is missing (needed for CPU, motherboard and DIMM sensors),
- creates a Start Menu shortcut, an optional desktop shortcut and an optional **Start with Windows** task,
- before an upgrade, backs up the old program files and the app data folders in `C:\ProgramData\HardwareMonitorCompanion\Backup`,
- adds a **Restore Hardware Monitor previous version** Start Menu shortcut after an upgrade,
- adds an uninstall entry to Windows.

There is also a portable zip. Extract it and run `HardwareMonitorCompanion.exe` as administrator.

**Return to the previous version**

1. Open **Restore Hardware Monitor previous version** in the Start Menu.
2. Click the **Restore** button and wait for the message that the old version was restored.

This puts the old program files and the layout and settings saved before the upgrade back on the PC. Changes made after the upgrade are lost. You can also run `uninstall.exe /rollback` in the install folder or `HardwareMonitorCompanion-Setup.exe /rollback`.

**Windows requirements**

- Windows 10 or 11, 64-bit.
- Administrator rights. The app needs them for PawnIO hardware access; its manifest asks for them at start.
- Optional: RivaTuner Statistics Server (RTSS) for FPS, frame time and 1% low sensors.
- Optional: the Android tablet app on the same local network.

**Notes**

- The app listens on TCP port **8765** and answers UDP discovery on port **48765**. Allow these ports in Windows Firewall when asked, or add rules for them if the tablet cannot find the PC.
- CPU, motherboard and DIMM sensors stay empty when the app does not run as administrator.
- Closing the window with **X** hides the app to the tray. To stop the bridge and exit, right-click the tray icon and choose **Exit**.

### Linux (x64)

1. Download `HardwareMonitorCompanion-2.0.1-beta-linux-x64.tar.gz` from the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases).
2. Extract it and start the companion:

   ```bash
   tar -xzf HardwareMonitorCompanion-2.0.1-beta-linux-x64.tar.gz
   ./HardwareMonitorCompanion
   ```

3. Open `http://127.0.0.1:8765/` in a browser for the live dashboard, sensor list and layout editor. The Android tablet connects to the same address and port as on Windows.

Useful commands:

```bash
./HardwareMonitorCompanion --port 8765 --bridge-datadir ~/.local/share/HardwareMonitorBridge
./HardwareMonitorCompanion --layout hardware-monitor-layout.json --wallpaper wallpaper.jpg
./HardwareMonitorCompanion --print-sensors
./HardwareMonitorCompanion --check-update
./HardwareMonitorCompanion --install-service
./HardwareMonitorCompanion --uninstall-service
./HardwareMonitorCompanion --no-auto-update
```

**Linux requirements**

- Linux x64 with glibc (Ubuntu 20.04+, Debian 11+, Fedora 33+ or newer).
- Read access to `/proc` and `/sys` for the sensors. A normal user account is enough; root is not needed.
- NVIDIA GPU usage, temperature and memory use `nvidia-smi` when it is installed. AMD and Intel GPU data come from `/sys/class/drm` and hwmon.
- The Linux build is a console service with a browser dashboard. It does not use PawnIO, RTSS or the Windows WinForms editor.

### Android tablet

Download `HardwareMonitorAndroid-2.0.1-beta.apk` from the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases) and install it on the tablet.

- Android 7.0 (API 24) or newer; target SDK 34.
- One universal APK (no native code).
- Signed for sideload install. All releases use the same signing certificate, so new versions install over older ones. Keep the signing key safe: Android only installs updates signed with the same key.
- On first start, grant the app install permission if Android asks for it, and allow app installs from Hardware Monitor once if you want automatic APK updates.
- For the tablet to reach the PC, both must be on the same local network. On Windows, allow the companion through Windows Firewall on private networks (TCP 8765 and UDP 48765).

## How it works

```text
Windows PC
  PC sensors ──► HardwareMonitorCompanion (C# / .NET 8, companion/)
                    ├─ sensor engine (PawnIO, GPU, SMART, RTSS, weather, top processes ...)
                    ├─ HTTP bridge on 0.0.0.0:8765  ◄──►  Android tablet (LAN)
                    └─ dashboard editor (WinForms, GDI+) ── connects to its own bridge

Linux PC
  /proc + /sys ──► HardwareMonitorCompanion (C# / .NET 8, companion-linux/)
                    ├─ Linux sensor engine (CPU, memory, GPU, storage, network, hwmon ...)
                    ├─ HTTP bridge + web dashboard on port 8765  ◄──►  Android tablet (LAN)
                    └─ browser dashboard and layout editor at http://127.0.0.1:8765/
```

| Item | Value |
| --- | --- |
| Tablet / bridge address | `http://<PC IP>:8765` (shown in Settings → Connection) |
| Default TCP port | `8765` (the saved port in `port.txt` is used when present) |
| UDP discovery | port `48765`, message `HWMON_BRIDGE_DISCOVER` |
| Live sensor stream | `GET /api/v1/sensors/stream` (SSE), `?interval=MS` (250–60000 ms, default 250 ms), up to 8 clients |
| Fast sensor loop | 250 ms by default (`HWMON_REFRESH_MS`, 250–10000 ms) |
| Slow sensor loop | 1 s for top processes, drive and S.M.A.R.T. scans, DIMM PMIC, AMD RAID and status text |
| Bridge data (Windows) | `%LOCALAPPDATA%\HardwareMonitorBridge` (`tablet-layout.json`, `layout-snapshots\`, `hidden-sensors.json`, `device.json`, `port.txt`, `access-key.txt`) |
| Bridge data (Linux) | `$XDG_DATA_HOME/HardwareMonitorBridge` or `~/.local/share/HardwareMonitorBridge` |
| Editor data (Windows) | `%APPDATA%\HardwareMonitorEmulator` (`layout-cache.json`, `wallpaper.jpg`, `companion.log`) |
| Android app data | App-private storage (`config.json`, `layout-cache.json`, `wallpaper.jpg`) |

### Bridge HTTP API

- `GET /` – status text on Windows; Linux serves the browser dashboard and editor here.
- `GET /status` – plain-text bridge status.
- `GET /api/v1/sensors` (also `/sensors`) – latest sensor snapshot. With `Accept-Encoding: gzip` the body is sent gzip-compressed.
- `GET /api/v1/sensors/stream` (also `/sensors/stream`) – live sensor stream using Server-Sent Events (`text/event-stream`). Each event has `id: <timestamp>` and `data: <snapshot JSON>`. Add `?interval=MS` (250–60000 ms, default 250 ms) to set the frame rate; the stream sends the newest snapshot at each interval and clamps values outside the range. A client gets `retry: 1000` on connect and a `: ping` comment every 10 s. Up to 8 stream clients are served at once; extra clients get `503` with `{"ok":false,"error":"too many stream clients"}`.
- `GET /api/v1/games` – running games for the profile picker.
- `GET /api/v1/layout` – current tablet layout JSON.
- `POST /api/v1/layout` – push a new tablet layout.
- `POST /api/v1/layout/ack` – tablet confirms it applied a layout.
- `POST /api/v1/layout/state` – editor layout state report. Add `?source=editor` or `?source=tablet` to label the snapshot saved before the layout changes. The bridge keeps the last 10 layouts in `layout-snapshots`.
- `GET /api/v1/layout/snapshots` – list saved layout snapshots, newest first.
- `POST /api/v1/layout/snapshots/restore` – restore a snapshot by `id`. The bridge saves the current layout first.
- `GET /api/v1/editor/state?rev=<n>` – editor state, last reported `device` and wallpaper version.
- `GET /api/v1/wallpaper` – shared wallpaper JPEG.
- `GET /api/v1/device` and `POST /api/v1/device` – read or report tablet model, Android version and screen size.

When a LAN access key is set, non-loopback requests must send `X-Api-Key: <key>` or `?key=<key>`; otherwise the bridge answers `401 Unauthorized`.

## Command-line options

### Windows companion

| Option | Effect |
| --- | --- |
| `--port <n>` | Bridge port (default 8765 or the saved `port.txt`) |
| `--bridge-only` | Run only the sensor bridge, without the editor window |
| `--demo-sensors` | Use animated demo sensors instead of real hardware |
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
| `--settings-tab <0-4>` | Open a Settings tab at start (0 Connection, 1 Appearance, 2 Cards, 3 Game Profiles, 4 Import / Export) |
| `--card <n>` | Open card `n` in the Card Editor at start |
| `--preview-profile <n>` | Preview profile `n` at start |
| `--edit-profile <n>` | Edit profile `n` at start |
| `--exit-after <ms>` | Stop after the given time (for scripts and tests) |

### Linux companion

| Option | Effect |
| --- | --- |
| `--port <n>` | Bridge HTTP port (default 8765 or the saved `port.txt`) |
| `--bridge-datadir <dir>` | Bridge data folder (default `$XDG_DATA_HOME/HardwareMonitorBridge` or `~/.local/share/HardwareMonitorBridge`) |
| `--datadir <dir>` | Alias for `--bridge-datadir` |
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
| `--help` | Print the option list and exit |
| `--version` | Print the version and exit |

## Build from source

### Windows companion

You need the .NET 8 SDK (Windows x64). The companion has no NuGet package dependencies.

```powershell
cd companion
dotnet build -c Release
```

Publish a self-contained single-file exe:

```powershell
cd companion
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

The app looks for the PawnIO module files in `pawnio\modules` next to the exe. In the source tree they are in `pawnio\modules`; copy them next to the built exe, or run the installer build from the repository root:

```powershell
.\build-installer.ps1
```

This publishes the companion, packs the payload and compiles `HardwareMonitorCompanion-Setup.exe` with the .NET Framework compiler that ships with Windows. It also creates the portable Windows zip and the Linux `HardwareMonitorCompanion-<version>-linux-x64.tar.gz` package.

Code signing is optional. Set `HWM_SIGN_PFX` (path to a `.pfx`) and `HWM_SIGN_PASSWORD`, or set `HWM_SIGN_THUMBPRINT` to a certificate thumbprint in the Windows certificate store. The build script then signs `HardwareMonitorCompanion.exe` and `HardwareMonitorCompanion-Setup.exe` with `signtool.exe` (Windows SDK) and a SHA-256 timestamp. Without these settings it builds unsigned files.

### Linux companion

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

### Android app

You need JDK 17 and the Android SDK (platform 34, build-tools 34.0.0):

```bash
cd android
./gradlew assembleRelease
```

The APK is written to `android/app/build/outputs/apk/release/app-release.apk`. Set `sdk.dir` in `android/local.properties` if the Android SDK is not in `C:\Android\Sdk`.

**Signing key:** the release build uses the debug key when `android/keystore.properties` is missing. To use a protected signing key, create a keystore and add a local `android/keystore.properties` (ignored by git) with `storeFile`, `storePassword`, `keyAlias` and `keyPassword`. Keep a backup of the keystore: Android only installs updates signed with the same key. Releases up to v1.8.3 were signed with the debug key from the build PC. v1.9.0 and newer use a protected copy of that same key, so existing tablets can install the update.

### Build checks

GitHub Actions builds the Windows installer, the Linux companion and the Android APK on every push and pull request (`.github/workflows/build.yml`).

## Project status

Current release: **v1.10.1** for Windows, Linux and Android.

Beta release: **v2.0.1-beta** on the `beta` branch.

- **v2.0.1-beta** – Beta release on the `beta` branch. Includes a free dashboard canvas on Windows, Linux and Android; drag and resize cards and blocks; new card types, chart zones, compare sensors, card presets and tablet layout editing with a lock; Undo and Redo for layout edits; layout snapshots with one-click restore in Windows Settings → Import / Export and the Linux Layout tab; a Windows installer with upgrade backup and rollback; and the Settings → Connection beta feedback panel with diagnostics and recent logs. The bridge keeps the last 10 layouts from before an editor sync, a tablet sync or a restore.
- **v1.10.1** – The Refresh interval setting now sets the live sensor update speed: the Windows editor and the Android app open the live stream with interval=MS (250-60000 ms, default 250 ms) and reconnect when the interval changes. The bridge stream sends the newest snapshot at each client interval, clamps values outside 250-60000 ms, and new layouts start at 250 ms. The README describes the stream interval and the change.
- **v1.10.0** – Live sensor stream: the bridge now pushes sensor snapshots about 4 times a second (every 250 ms) through a new stream endpoint, and the Windows editor, Android app and Linux dashboard use it with automatic polling fallback. Heavy readers (top processes, drive and S.M.A.R.T. scans, DIMM PMIC, AMD RAID) moved to a 1 s slow loop. The refresh interval now accepts 250-60000 ms, and the README describes the stream and the new range.
- **v1.9.2** – Fixed the VRAM process list on Windows so it shows real per-process GPU memory instead of inflated values.
- **v1.9.1** – Top 5 VRAM process list with a new Memory (VRAM) top-process option on Windows, Linux web UI and Android; plus setup guide and changelog pages on the website.
- **v1.9.0** – new Start with Windows switch and tray start at sign-in, optional LAN access key for tablets, Diagnostics panel with log file, full backup and restore, Linux start-at-login service helper, protected Android signing key and automatic build checks. Windows, Linux and Android versions are updated to 1.9.0.
- **v1.8.3** – fixed "Start with Windows" in the Windows installer: the logon task now gets the app path with the correct quotes, so the companion starts at sign-in. If the task cannot be created, the installer now shows a warning instead of failing silently.
- **v1.8.2** – dashboard cards now move up into free grid space above them when they fit, on Windows, Linux and Android. Cards can be dragged by the `≡ Drag` handle to reorder them; the Edit button is at the bottom center of each card. The Linux web dashboard has the same card placement, drag-to-reorder and card Edit button, and saves the new order automatically.
- **v1.8.1** – Linux automatic updates and a corrected Linux `/api/v1/games` endpoint; the Windows companion has a searchable sensor selector with full sensor names and hardware groups, settings updates that apply in place, and narrow-window layout fixes.
- **v1.8.0** – Linux support: the Linux x64 companion reads CPU, memory, GPU, storage, network, hwmon temperatures, fans, power, battery and top CPU/RAM processes from `/proc` and `/sys`; serves the same HTTP bridge and UDP discovery as the Windows companion; and has a local web dashboard, sensor list and layout editor that sync layouts to the Android tablet.

Older versions (v1.0 – v1.7.6) and their release notes are on the [releases page](https://github.com/sLimbutin/HardwareMonitor-Dashboard/releases).

## Credits

- [PawnIO](https://pawnio.eu/) – signed driver and modules for low-level hardware access. The module files in `pawnio/modules` are redistributed with their license (`pawnio/modules/COPYING`).
- [Google Fonts](https://fonts.google.com/) – bundled font families (SIL Open Font License, see `companion/assets/fonts/OFL.txt`).
- [Open-Meteo](https://open-meteo.com/) – weather data.
- RivaTuner Statistics Server (RTSS) – frame rate data.
- .NET 8 and Windows Forms – desktop UI toolkit.

## License

MIT – see [LICENSE](LICENSE).
