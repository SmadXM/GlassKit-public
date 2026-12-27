"""Source contract for legacy Workspace synthetic preconditions, not physical focus or native proof."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
review=(root/'src/GlassKit.Workspace/Review.cs').read_text(encoding='utf-8-sig')
checks={
 "private unique desktop verified against read-only input name": 'OpenInputDesktop(0,false,1)' in review and 'DesktopName(input)' in review and 'inputName==desktop' in review and 'SwitchDesktop(' not in review,
 "only own A gets explicit no-activate show": 'owned.Contains(a)' in review and 'windows.FixtureOnly' in review and 'IsWindowVisible(a)||SetWindowPos(a,0,0,0,0,0,0x0057)' in review,
 "own B and C explicit native placement with readback, not weakened filter": 'SetSampleState(b,3)' in review and 'SetSampleState(c,2)' in review and 'Windows.SetWindowPlacement(h,in placement)' in review and 'owned.Contains(h)' in review,
 "actual exact eligible HWNDs and fullscreen guard": 'SetEquals(new[]{a,b,c,d})' in review and 'fullscreenReason=="fullscreen"' in review and 'windows.ReadForFixture' in review,
 "durable per-gate and per-HWND evidence": 'AutoFlush=true' in review and 'writer.WriteLine' in review and 'FIXTURE_READ' in review and 'reason={reason}' in review,
}
for label,passed in checks.items():print(f"{'PASS' if passed else 'FAIL'} {label}")
raise SystemExit(0 if all(checks.values()) else 1)
