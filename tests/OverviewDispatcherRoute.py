"""Source contract only: actual private asynchronous Enter/focus still requires native fixture evidence."""
from pathlib import Path

root = Path(__file__).resolve().parents[1]
window = (root / "src/GlassKit.Workspace/OverviewWindow.cs").read_text(encoding="utf-8-sig")
fixture = (root / "src/GlassKit.Workspace/OverviewFixture.cs").read_text(encoding="utf-8-sig")
checks = {
    "selection entry is dispatcher-affine, not async void": "void Select(Card card)" in window and "async void Select" not in window and "Dispatcher.VerifyAccess();" in window,
    "post-delay continuation explicitly returns to owner": "Task.Delay(80).ConfigureAwait(false)" in window and "Dispatcher.InvokeAsync" in window and "CompleteSelectionOnUi" in window,
    "queued selection validates generation/lifetime and exact identity": "generation!=selectionGeneration" in window and "closing||" in window and "Windows.Same(card.Window,current)" in window and "cards.Contains(card)" in window,
    "close invalidates any queued selection": "InvalidateSelection();" in window and "selectionGeneration++;selecting=false;" in window,
    "fixture asserts actual worker-to-owner continuation before closed readback": "FixtureCompletionMarshalled" in window and "ThreadPool completion returned to owning Dispatcher" in fixture and "fake.View.FixtureCompletionMarshalled" in fixture,
    "fixture report is durable per gate, not a terminal in-memory dump": "AutoFlush=true" in fixture and "writer.WriteLine" in fixture and "File.WriteAllLines(Path.Combine(run,\"review.txt\"),report)" not in fixture,
}
for label, passed in checks.items():
    print(f"{'PASS' if passed else 'FAIL'} {label}")
raise SystemExit(0 if all(checks.values()) else 1)
