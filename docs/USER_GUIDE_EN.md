# GlassKit user guide

See [the Russian guide](USER_GUIDE_RU.md) for corresponding Russian UI labels in detail. GlassKit 0.9.28 Preview is a public evaluation pre-release, not production-stable software: check the exact published release notes and evaluate it before enabling autostart.

## Installation and first run

1. Use Windows 11 x64 and install **Microsoft .NET Desktop Runtime 10 (x64)** from the [official download page](https://dotnet.microsoft.com/download/dotnet/10.0). Install the [latest supported Visual C++ v14 Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist) from Microsoft as well. The two runtimes are separate prerequisites; neither is bundled nor silently downloaded. The SDK is only required to build from source.
2. Download the complete Windows x64 ZIP from the project's published release. If provided, verify SHA-256 in PowerShell with `Get-FileHash .\GlassKit.zip -Algorithm SHA256` (use the actual filename).
3. Extract the whole ZIP to a writable permanent folder, such as `C:\Apps\GlassKit`, not over a running version. Keep every module folder.
4. Run `Hub\GlassKit.Hub.exe` as a normal user. Go to **Модули (Modules)**, start Glass Dock and optionally Glass Audio. Other components start on request. Dock may ask whether to import Windows taskbar pins.
5. Under **Внешний вид (Appearance)** choose system/light/dark, Liquid/Frosted/Graphite material, Glass/Balanced/Eco effects and animations.

Portable extraction is not an installation and does not change autostart automatically. Dock temporarily takes over the primary monitor's taskbar experience. Hub may be closed independently of Dock and Audio. Preview executables and any accompanying setup EXE are unsigned unless the release explicitly provides a verified signature. Installation and uninstallation on a clean Windows system have not been validated; the portable ZIP remains the evaluation fallback. Verify provenance and checksum; never disable SmartScreen, antivirus or Windows security to run them.

## Dock and top menu

In Hub → **Glass Dock**:

- Reserve work area or choose floating panels; floating panels can auto-hide and reveal on hover at the screen edge. Hidden-area lines are optional.
- Keep the central Dock visible on the desktop and ordinary/maximized windows, or configure a temporary pin shortcut. True fullscreen has priority. Some games and multi-monitor arrangements remain unverified.
- **Режим macOS (macOS mode)** adds GlassKit's top menu and status bar. It is not Apple's desktop environment and does not recreate arbitrary application menus. Enable its keyboard shortcuts separately. Windows window buttons remain on the right.
- Adjust icon size, hover magnification and motion.

Click an icon to activate or select a window. Hover to preview; right-click for contextual actions. Shift+click requests another instance (the app may enforce single-instance behaviour); Ctrl+click cycles existing grouped windows. Drag tiles to reorder pins/running apps. Repeated icon-click minimize/restore can remain application-dependent; if an icon does not minimize a window, use the normal Windows minimize button. The Windows icon opens Windows Start, and search opens Launcher or Windows Search when Launcher is disabled.

The Windows hidden-icons overflow is owned by Explorer; GlassKit does not repaint third-party tray icons. GlassKit's own “More” menu lists its compacted actions.

## Keyboard and mouse shortcuts

| Global shortcut (when enabled and Dock is running) | Action |
| --- | --- |
| Ctrl+Alt+Space | Launcher by default; change under **Поиск (Search)** |
| Ctrl+Alt+D, Ctrl+Shift+Space or Ctrl+Alt+Space | Optional temporary central-Dock pin (choose one); requires floating auto-hide, no permanent pin or fullscreen |
| Ctrl+F2 | Focus optional top menu |
| Ctrl+F3 | Focus Dock |
| Ctrl+F8 | Focus optional status area |

The last three require macOS mode plus its keyboard option. Occupied chords are not deliberately taken over. If the default Launcher chord collides with central pinning, choose a different free one. Launcher supports Ctrl or Alt and a letter, digit or Space, optionally with Shift.

| Local shortcut | Action |
| --- | --- |
| Hub Ctrl+F / Esc | Find settings / clear settings query |
| Launcher Up/Down, Tab/Shift+Tab, Enter, Esc | Select result, cycle action, execute, dismiss |
| Launcher Ctrl+C | Copy selected text, or selected result value if there is no text selection |
| Dock Left/Right, Tab/Shift+Tab, Enter/Space | Select and activate a focused item |
| Dock Menu key or Shift+F10 / Esc | Context actions / close card or leave Dock focus |
| Audio Tab/Shift+Tab, Enter/Space | Focus and activate controls |
| Audio M / F2 / F1 | Toggle mute on selected session / details / tooltip |
| Audio slider arrows, Home/End, PgUp/PgDn | Adjust level |
| Audio, Control Center, Look, Workspace Esc | Back or close |
| macOS-style menu arrows, Tab/Shift+Tab, Enter, Esc | Move through menu/status, select and return |
| Clipboard Esc in search field | Clear query |
| Look Left/Right | Previous/next page of a multi-page PDF |
| Drop wheel, Ctrl/Shift selection, Esc | Scroll, multi-select, cancel confirmation/collapse compact shelf |
| Drop Delete, F5 | Remove selected references when list has focus / refresh file availability |

Native Windows shortcuts remain available: Win+V (Windows clipboard history), Win+Shift+S (Snipping Tool), Win+D (desktop), Win+Tab (Task View).

## Audio and Control Center

Run Audio through Hub or start `Audio\GlassKit.Audio.exe --mixer` to open the mixer. Choose an application, adjust its playback volume/mute, and select a supported output device. “Default” removes its per-app preference; Windows may retain such assignments after Audio exits. Active-stream routing depends on the application and Windows.

On the regular Windows taskbar, the default separate mixer gesture is Ctrl+right-click on a recognised app icon; its modifier and wheel gesture can be configured in Audio settings. On Glass Dock, enable Audio integration and volume wheel in Hub → **Интеграции (Integrations)**. If a target is ambiguous, use the separate mixer instead.

Open Control Center from Dock's system status or Hub → Control Center → **Открыть панель (Open panel)**. It includes available playback, input/output device selection, media, display brightness, network and Bluetooth controls. Blocks can be hidden or reordered. Only controls supported by a verified system/media session are shown. Native Discord voice mute/deafen commands are deferred and not implemented; global Windows microphone mute is not a Discord command.

## Calendar, notifications, widgets and Focus

Click the clock or open **Уведомления (Notifications)** in Hub. Windows notification access is permission-dependent; you can decline it. Use month/year buttons, the wheel over the expanded calendar and day selection. The system-calendar button delegates to Windows. Removing an actual notification asks Windows to remove it, not just hide its row in GlassKit. Indicator, grouping and calendar order are configurable. The top-menu mode combines the notification and widget shelf.

Open **Виджеты (Widgets)** to configure available hardware indicators and forecast. Enter a city or coordinates; weather uses Open-Meteo (city sent for lookup, coordinates for forecast). Weather data come from [Open-Meteo](https://open-meteo.com/en/license), location data from [GeoNames](https://www.geonames.org/export/) via Open-Meteo; source and CC BY 4.0 links are shown in the interface. The free Open-Meteo service is limited to non-commercial use under its [service terms](https://open-meteo.com/en/terms). Device/driver-dependent indicators may be unavailable.

Glass Focus (15 minutes, one hour or until manually disabled) suppresses only GlassKit's new-notification badge. Windows notifications and sounds remain; system Do Not Disturb is separate.

## Search and desktop utilities

**Launcher:** search app names, window titles, indexed files and system settings. Windows Search controls file-index availability. Calculator examples: `sqrt(144)`, `2^10`; explicit browser search: `web weather tomorrow`; allowlisted programs without arbitrary arguments: `> notepad`. Use the built-in result actions only when you intend to execute them. Optional successful-launch history is local and may contain paths; disable and clear it in Hub.

**Glass Look:** Hub → Glass Look → choose a file, or select a file in Launcher, press Tab to Quick Look, then Enter. Read-only preview supports PNG/JPEG, text/code, PDF pages and a frame from self-contained MP4, subject to file-size and format limits. No network/cloud placeholder or link traversal; it does not change default associations.

**Glass Workspace:** choose already-open windows and save their current layout with a name. Apply the saved profile and optionally undo the last placement when matching windows still exist. Does not launch closed programs or reopen documents; reselect windows after restart.

**Glass Clipboard:** open from Hub or search “буфер обмена” / “clipboard”. Automatic history starts disabled. Opening the tool alone does not read the clipboard. Enable capturing inside it or choose Save from clipboard. Search, session pins, exclusions, pause and clear are available. History is memory-only and ends with the process; copying a selected record uses the Windows clipboard and you paste manually with Ctrl+V. Avoid saving secrets. Win+V stays native Windows.

**Glass Drop:** open from Hub or search “файловая полка” / “file shelf”. Drop ordinary local files or folders from Explorer onto the shelf. It stores references, not file copies. Select rows and drag into an app accepting Windows file drops; the offered effect is Copy, and the receiving app determines what happens. Removing references or clearing the shelf does not delete originals. The optional edge shelf is a thin line on the primary display, expands on hover (about 350 ms), scrolls with the wheel and collapses after a successful incoming drop. Use ↗ to open full settings; compact clear requires a separate confirmation tick, Esc cancels. Full clear requires a second press. “Remember paths” is a separate opt-in local setting. Network paths and reparse/cloud placeholders are not supported; drag to incompatible elevated apps is not guaranteed.

**Glass Corners:** Hub → Glass Dock → Corners. Enable and individually configure corner action, delay (400/500/600 ms) and optional Shift/Ctrl/Alt. Supported actions include Launcher, Quick Settings, notifications, Task View, desktop and Snipping Tool. One trigger until you leave the corner; for system shortcuts and notifications release the configured held modifier after the dwell without leaving the corner. Off by default.

**Glass Capture:** search for “glass capture” or use a configured hot corner to invoke Windows Snipping Tool. Windows handles capture and saving; GlassKit itself does not record your screen.

## Independent launch

From PowerShell in the extracted package root, launch a module without Hub. A repeated request may toggle or show an existing instance.

| Component | Command |
| --- | --- |
| Dock | `.\Dock\GlassKit.Dock.exe` |
| Audio | `.\Audio\GlassKit.Audio.exe --mixer` |
| Standalone Launcher without taskbar takeover | `.\Dock\GlassKit.Dock.exe --launcher` |
| Control Center | `.\ControlCenter\GlassKit.ControlCenter.exe` |
| Notifications / widgets | `.\ControlCenter\GlassKit.ControlCenter.exe --notifications` / `--widgets` |
| Clipboard | `.\Clipboard\GlassKit.Clipboard.exe --show` |
| Drop | `.\Drop\GlassKit.Drop.exe --show` |
| Workspace | `.\Workspace\GlassKit.Workspace.exe --show` |
| Look | `.\Look\GlassKit.Look.exe --preview "C:\Samples\example.png"` (replace the sample path) |

## Update, exit and uninstall

1. Turn off Dock and Audio autostart in Hub → Modules or the active module's settings. If autostart belongs to an older copy, disable that entry in its settings or Windows Startup Apps.
2. Hub → Glass Dock → **Выйти и вернуть панель Windows (Exit and restore Windows taskbar)**. Alternatively exit through Dock's context menu. Exit Audio from its tray menu. Close other GlassKit windows; hidden Control Center exits after its idle interval.
3. Confirm Windows taskbar has returned. Extract the new release separately, launch its Hub, verify the displayed build and module versions. Only enable new autostart when satisfied.
4. Uninstall portable use by deleting the extracted program folder after modules exit. If you managed separate Audio/Dock installations through Hub's Updates page, first remove those through its UI. Import ZIP expects individual trusted-catalog, hash-checked module packages, not the top-level portable ZIP.
5. Settings remain in `%LOCALAPPDATA%\GlassKit`. These can include preferences, pins, layouts, local reference paths and Launcher history. Back up the folder before resetting, after stopping all modules; prefer the relevant reset button. Do not delete the taskbar recovery state while attempting restoration.

### Troubleshooting

| Problem | First action |
| --- | --- |
| EXE will not start | Confirm .NET Desktop Runtime 10 x64 and full matching extraction |
| An older build opens | Exit the previous copy, disable old autostart, launch from new folder |
| Windows taskbar missing | Exit Glass Dock, then from the same package root run `.\Dock\GlassKit.Dock.exe --restore` in PowerShell; wait for restoration. If necessary, save work and restart Explorer through Task Manager or sign out/in |
| Shortcut not working | Check option, active Dock and shortcut conflicts |
| Repeated icon click does not minimize | Application-dependent behavior; use the native Windows minimize button |
| Missing sound controls | Check Audio, integration, playback session and Windows devices; ambiguous or unsupported actions are intentionally absent |
| No notifications or weather | Check Windows permission, forecast coordinates and network |
| Animation or glass performance issue | Choose Eco/Balanced and/or turn off interface animations |

When reporting a problem, include the GlassKit version, affected module, Windows build, display count/DPI, theme, reproducible steps and expected/actual result. Share only test screenshots without personal documents, private notifications, clipboard contents or credentials.

## Optional tools in 0.9.28

- **Glass Overview**: open through the existing Hub Workspace page. Choose a visible window card with the mouse or arrow keys/Enter; Escape closes the overview. A missing or minimized preview uses an honest placeholder. Actual DWM thumbnails were verified on an isolated test desktop; real application pixels/focus across all monitors are not guaranteed.
- **Glass Workspace Pro**: separate v2 library; explicitly refresh available windows, select, review and confirm a draft. Rename, delete and Undo operate on the v2 library only. Placement/app launching and physical native window capture remain unverified/unavailable respectively.
- **Glass Studio**: create distinct Windows/macOS profile drafts. Explicit comparison reads only the existing current Center v2/Widgets v1 settings; no defaults substitute for missing files, no settings are applied. Shared widget layout conflicts are labeled.
- **Glass Actions**: construct and review a supported recipe, then explicitly confirm requested actions. Drop and ordinary Workspace routes only; no shell commands, automatic launch or layout application.

These additional tools are not autostart services. Keep the complete version-matched portable bundle on a local NTFS volume. They may take a moment to validate their exact package files on a background worker; a changed or incomplete bundle does not launch.
