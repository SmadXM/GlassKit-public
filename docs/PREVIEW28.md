# GlassKit 0.9.28 Preview

This source snapshot is a public evaluation preview, not production-stable software.

## New and changed

- Opt-in Glass Overview visual window picker, separately preserved legacy Workspace.
- Glass Workspace Pro v2 profile library, explicit refresh/review, save/rename/delete/Undo; no native placement or application launch.
- Glass Studio 1.0.1 supports profile drafts and a strict read-only comparison to the two existing local layout files. No live apply or writes to those settings.
- Glass Actions 0.1.0 supports explicitly reviewed local recipes for Drop/Workspace.
- Hub 0.9.28 moves exact package verification to background workers, re-verifies fresh bytes before an explicit launch, and refuses stale or incompatible bundles.

The portable release combines the current Hub, Studio and Workspace Pro with unchanged previous Dock, Control Center, Audio, Clipboard, Look, ordinary Workspace/Overview, Drop and Actions. Each additional module is opt-in. No installation or autostart is required. Preview binaries are unsigned unless a release states otherwise. The exact portable package contains its build metadata and file SHA-256 values; verification is an integrity/compatibility check, not publisher authentication.

## Validation boundaries

A Windows Release build and private WPF/temporary-store checks passed. Studio comparison was exercised against owned fixtures, not a user's actual settings. Workspace Pro used injected synthetic window inventory; actual native capture must still be evaluated. Private Overview DWM registration/size/update/unregister succeeded, not a proof of every physical preview or application focus. The complete portable package was verified against its exact frozen predecessor. All new tools still need physical desktop acceptance across devices and monitors.

Night Light may hand off to Windows Settings rather than change state directly; unsupported OS controls remain unavailable, not simulated. Bluetooth battery readings depend on the OS exposing them. This is not a macOS shell replacement or native Discord voice-control integration. Never disable system protection to run a preview.

Use the [English](USER_GUIDE_EN.md) or [Russian](USER_GUIDE_RU.md) guide.
