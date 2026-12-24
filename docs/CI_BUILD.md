# Windows CI preview build

The GitHub workflow **Windows preview build (manual)** is deliberately a CI-only build, not a release workflow. It is defined in [.github/workflows/build.yml](../.github/workflows/build.yml) as readable JSON-compatible YAML, so its syntax can be checked locally with built-in PowerShell/Python without adding a YAML parser dependency.

## Manual run

On GitHub Actions, a maintainer can select the workflow and run it against the desired branch. The workflow must exist on the default branch before GitHub offers the manual trigger. No push, pull-request, scheduled or release event triggers a build automatically. The build token has only `contents: read`, checkout does not persist credentials, and no release/signing secrets are accepted.

The **upload_preview** checkbox defaults to false. It retains the public-format pre-release ZIP, its SHA-256 sidecar and CI status for seven days **only if selected explicitly and the repository is private**, after every CI check succeeds. On a public repository it is intentionally skipped. A CI artifact is not a GitHub Release, signed executable or user-accepted candidate; do not make a private preview public without the separate redistribution and live acceptance steps.

## Reproduce the checks locally

Use a fresh Windows x64 checkout, not a running installation. Install .NET 10 SDK x64 (and Windows Desktop Runtime), Python 3.12 x64 and Visual Studio/Build Tools with C++ x64 and Windows SDK with C++/WinRT. Install the separate supported [Visual C++ v14 Redistributable (x64)](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist); its installed version must be at least the compiler version selected for the build.

From PowerShell 7 in the checkout:

```powershell
./tools/CiPreview15.ps1 -PlanOnly
```

The dry run parses the workflow, validates manual/private-only gates and SHA pin format, verifies required source/guide paths, selects the exact PublicPreview15 package and ReviewUx plans (only the public start guide; no private historical files required), and runs the existing packaging contract checks. It does not install dependencies, build binaries, create output packages or run applications.

The hosted workflow runs `./tools/CiPreview15.ps1`. Running that command locally is optional and requires a clean committed source checkout and a **fresh output directory** (it refuses to overwrite an existing public preview root). The actual path:

1. Validates x64 PowerShell, stable .NET 10 SDK/host and WindowsDesktop runtime, Python 3.12, VS C++ tooling, Windows SDK headers and the separately installed compatible retail x64 Visual C++ runtime.
2. Builds the entire solution in Release / warnings-as-errors using the existing native build script (MSVC x64 and Windows SDK).
3. Runs the safe Core JSON/geometry and in-memory WPF TextBlock bitmap, Audio QuickControls data-only policy, Capture route fixture, synthetic PDH buffer and offscreen deterministic owned-icon provenance tests.
4. Calls `Pack09.ps1 -PublicPreview15` for exactly `artifacts/public-preview15-acceptance/GlassKit-0.9.15-preview-win-x64-public.zip`. `VerifyPortable.py` validates the ZIP against built files, public-only guides, notices, build revision/runtime identity, trust manifests, hashes and a strict entry allowlist. It rejects bundled CRT libraries; `NativeRuntime.ps1` verifies external retail CRT imports in Audio and Dock without executing them.
5. Tests both bundled module ZIPs through Hub's isolated trusted package verifier, without importing or installing them. Emits the ZIP, SHA-256 sidecar and CI-STATUS.md.

The workflow is version-specific: if the Hub or portable package changes version, update the plan/filename and artifact allowlist together. Failure of any build/fixture or package validator stops the job; no artifact upload occurs.

## Limits

Hosted Windows Server 2025 is not a user's interactive Windows 11 desktop. The workflow does **not** call the complete `ReviewUx.ps1 -PublicPreview15` set; its `-PlanOnly` mode merely checks the contract. Visual weather-attribution fixtures, DWM/composition pixels, physical click/minimize, focus, real Explorer taskbar recovery, multi-display/fullscreen, input/audio devices, actual notification/clipboard contents, real drag-and-drop and installer lifecycle are NOT TESTED. The Core WPF bitmap is rendered offscreen in memory, not a visible desktop test. The actual 0.9.15 release acceptance remains separate.

This configuration has been checked locally in dry-run mode; a GitHub-hosted run has not yet been done. Runner images change over time, so preflight fails with an explicit missing component message if the image no longer supplies the required tools.

## Official actions and runner

All actions are pinned to the full commit referenced by their official release tag, rather than a mutable major tag:

- [actions/checkout 7.0.1](https://github.com/actions/checkout/releases/tag/v7.0.1) / [commit](https://github.com/actions/checkout/commit/3d3c42e5aac5ba805825da76410c181273ba90b1)
- [actions/setup-dotnet 6.1.0](https://github.com/actions/setup-dotnet/releases/tag/v6.1.0) / [commit](https://github.com/actions/setup-dotnet/commit/0f4a354dd5547a28c70b7853dbd95d5b67886e73)
- [actions/setup-python 7.1.0](https://github.com/actions/setup-python/releases/tag/v7.1.0) / [commit](https://github.com/actions/setup-python/commit/6d4fd22b20465ccc0f7354476588e8df7c9ca0e0)
- [actions/upload-artifact 7.0.2](https://github.com/actions/upload-artifact/releases/tag/v7.0.2) / [commit](https://github.com/actions/upload-artifact/commit/cf430e030ddbb5b0abf93d22962f4752f3646cd9)

The official [Windows 2025 hosted image inventory](https://github.com/actions/runner-images/blob/main/images/windows/Windows2025-Readme.md) lists Visual Studio C++ x64 tooling and the 26100 Windows SDK. The workflow verifies the relevant installed components rather than installing Visual Studio or relying on a particular IDE path.
