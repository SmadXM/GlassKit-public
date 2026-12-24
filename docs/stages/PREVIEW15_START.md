# GlassKit 0.9.15 preview — getting started

GlassKit 0.9.15 Preview is a public evaluation pre-release for Windows 11 x64, not a production-stable release. These instructions describe the portable ZIP, not a validated installer.

1. Install [Microsoft .NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/download/dotnet/10.0) and the [latest supported Visual C++ v14 Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist). They are separate prerequisites, not bundled or silently downloaded.
2. Extract the entire archive into a writable permanent folder. Keep the module folders together. Do not unpack over a running version.
3. Start `Hub\GlassKit.Hub.exe` as a normal Windows user. In Modules, start Glass Dock and optionally Glass Audio. Autostart is opt-in; evaluate the preview before enabling it.
4. To stop or remove the portable application, use the normal Hub module stop controls first so Windows can restore its taskbar.

For the user guides and licensing, open `README.md` at the root of the archive or source repository. It links to both English and Russian guides under `docs/`. The root `LICENSE` and `THIRD_PARTY_NOTICES.md` describe the project license and third-party components; `docs/WINDOWS_SDK_REDISTRIBUTION.md` explains applicable Windows SDK terms. These files are included alongside the public source and portable package.

Known issue: a second click on the Dock icon for an already-active single window can fail to minimize it. The failure was reproduced during physical desktop use; the fix is deferred. Use the normal Windows minimize button. Discord-native voice mute/deafen is deferred and not implemented. Some combinations of devices, mixed DPI, multiple monitors and exclusive fullscreen applications are not fully verified. Controlled synthetic tests cannot establish every live integration. Use the normal Windows controls when needed.

Preview executables and any accompanying setup EXE are unsigned unless the release explicitly provides a verified signature. Installation and uninstallation on clean Windows have not been validated. Verify provenance and the published SHA-256 if provided; do not disable Windows security tools to run them.
