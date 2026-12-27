# GlassKit

A modular, glass-inspired desktop utility suite for Windows 11 with familiar Windows controls.

**[Руководство на русском](docs/USER_GUIDE_RU.md) · [English user guide](docs/USER_GUIDE_EN.md)**

> **GlassKit 0.9.28 Preview** is a public pre-release for evaluation, not a production-stable release. Not every combination of Windows build, graphics driver, monitor, audio device and third-party application has been verified on a physical desktop. See the known issues below and the release notes for the exact build you download.

## What's included

| Component | Purpose |
| --- | --- |
| GlassKit Hub | Start/stop supported modules, adjust appearance, integrations and local settings |
| Glass Dock | Application launcher and window switcher, floating/auto-hide panels, optional macOS-inspired top bar |
| Glass Audio | Per-application Windows playback volume, mute and supported output-device routing |
| Glass Control Center | Quick system settings, available media controls, calendar and notification/widget panels |
| Glass Launcher | Search apps, open windows, Windows-indexed files and settings; calculator and explicit actions |
| Glass Clipboard | Optional, in-memory clipboard history with manual capture, search and session pins |
| Glass Look | Read-only preview of supported local images, text/code, PDF pages and a video frame |
| Glass Workspace | Save and restore placement of explicitly selected, still-running windows; optional Glass Overview thumbnails |
| Glass Workspace Pro | Separate v2 layout editor with explicit window refresh, review, save/rename/delete/Undo; no window placement or app launch |
| Glass Studio | Independent Windows/macOS profile drafts and explicit read-only comparison against existing layout settings |
| Glass Actions | Explicitly reviewed local recipes using supported Glass Drop/Workspace actions |
| Glass Drop | Temporary file-reference shelf; optional thin edge line that expands on hover |
| Glass Corners / Capture / Focus | Configurable hot corners, a shortcut to Windows Snipping Tool, and local notification badge focus |

These tools use Windows facilities. GlassKit does not recreate arbitrary application menus or replace Windows Explorer internals. Discord-native voice mute/deafen is deferred and not implemented.

## Get started

1. Download the complete Windows x64 ZIP from the project's published release, when available. Check the release's SHA-256 if supplied.
2. Install **Microsoft .NET Desktop Runtime 10 (x64)** from the [official .NET download page](https://dotnet.microsoft.com/download/dotnet/10.0) and the [latest supported Visual C++ v14 Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist). Both are separate prerequisites, not bundled or automatically downloaded.
3. Extract the entire archive to a permanent, writable folder. Keep the module subfolders together; do not unpack over a running version.
4. Open `Hub\GlassKit.Hub.exe` as a normal Windows user. In **Модули (Modules)**, start **Glass Dock** and optionally **Glass Audio**. Other tools can be opened as needed from Hub. Studio, Actions and Workspace Pro are separate opt-in pages; checks run on a worker and a changed/incomplete package is refused.
5. The default Launcher shortcut is **Ctrl+Alt+Space** while Dock is running. Additional hotkeys and appearance settings are optional.

This is a portable package, not an installer. Extraction does not set autostart. Dock temporarily takes over the primary display's taskbar experience; the supported exit path restores the Windows taskbar.

Preview executables and any accompanying setup EXE are unsigned unless a release explicitly provides a verified signature. Installation and uninstallation on a clean Windows system have not been validated; the portable ZIP is the evaluation fallback. Windows SmartScreen may show a warning. Verify the source and published checksum before running; do not disable SmartScreen, antivirus or system security. Start with autostart disabled so you can easily evaluate or stop it.

## Useful shortcuts

| Shortcut or gesture | Action |
| --- | --- |
| Ctrl+Alt+Space | Launcher (default; can be changed) |
| Launcher: ↑ / ↓, Tab, Enter, Esc | Select, cycle action, execute, close |
| Dock: Shift+click / Ctrl+click | Request another instance / cycle existing windows |
| Dock: Menu key or Shift+F10 | Open selected tile's actions when Dock has keyboard focus |
| Ctrl+F2 / Ctrl+F3 / Ctrl+F8 | Focus the optional top menu / Dock / status area, when enabled and free |
| Hub: Ctrl+F | Find a setting |

See the [full user guide](docs/USER_GUIDE_EN.md) for settings, shortcuts, limitations and safe uninstall/recovery instructions.

## System requirements and known limits

- Windows 11 x64, .NET 10 Desktop Runtime x64 and the latest supported Visual C++ v14 Redistributable x64; no separate driver or Windows service is required.
- The Dock replacement and its optional top menu are designed around the primary display. Multi-monitor layouts, mixed DPI and individual exclusive-fullscreen apps may need further testing.
- Repeated icon-click minimize/restore and other real-window behaviors remain application-dependent. If a click does not minimize, use the normal Windows minimize button. The current preview has not been freshly validated on every physical desktop.
- Audio controls, brightness, notifications and media commands depend on OS support, device capabilities and permissions. Unsupported or ambiguous application actions are intentionally absent.
- Explorer owns the real notification-area overflow, Win+V history and Windows system interfaces. Glass Capture launches Windows Snipping Tool; Glass Focus affects only the GlassKit badge.

## Build from source

On a Windows x64 development machine install the .NET 10 SDK, PowerShell and Visual Studio / Build Tools with MSVC x64 and the Windows SDK with C++/WinRT.

From the repository root:

```powershell
dotnet build GlassKit.slnx -c Release -warnaserror
dotnet run --project tests/GlassKit.Checks -c Release --no-build
```

Technical fixtures use controlled test inputs; a passing fixture is not proof of every live Windows integration. The published portable preview retains separately verified previous module binaries; a source build alone is not that package. Public history is intentionally a curated source snapshot, with no private build history or acceptance artifacts. See [0.9.28 preview notes](docs/PREVIEW28.md) and [CI instructions](docs/CI_BUILD.md).

## License

The public release uses the MIT license for GlassKit's own code. Refer to the accompanying LICENSE and third-party notices in the published source and binary package. Third-party components retain their respective licenses.

GlassKit is an independent project. Windows, macOS and third-party application names identify their respective platforms; there is no claimed affiliation or endorsement.