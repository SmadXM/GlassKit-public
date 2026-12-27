# Source build

This repository is a curated public source snapshot. It deliberately omits private build receipts, archived release packages, deployment history and live-desktop automation. Its manual Windows CI performs a source build and controlled, general fixture only; it does not install, launch the desktop shell, publish or upload binaries, or assert physical acceptance.

Prerequisites: Windows x64, .NET 10 SDK x64 (Windows Desktop Runtime), Visual Studio/Build Tools with MSVC x64 and Windows SDK with C++/WinRT, separate supported Visual C++ v14 runtime. Follow the [official .NET SDK page](https://dotnet.microsoft.com/download/dotnet/10.0). Run from the repository root in PowerShell:

```powershell
dotnet build GlassKit.slnx -c Release -warnaserror
dotnet run --project tests/GlassKit.Checks -c Release --no-build
```

The source build is not the separately verified portable package. The package uses strict bundle metadata from its release, including a retained previous Actions build. Actual release provenance and hashes live in the downloadable ZIP, not the public git ancestry. A default source build does not produce a matching packaged-module manifest. The legacy installer sources are retained for reference and do not represent a validated 0.9.28 installer.

The hosted workflow is manual-only, `contents: read`, pinned official actions, no retained credentials, no package upload. It has not yet been executed against this public snapshot.
