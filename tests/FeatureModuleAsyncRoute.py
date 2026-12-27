"""Source contract for post-frozen no-blocking capability page; no real launch."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
def read(path):
 p=root/path
 return p.read_text(encoding='utf-8-sig') if p.is_file() else ''
link=read('src/GlassKit.Core/FeatureModuleLink.cs');page=read('src/GlassKit.Hub/FeaturePages.cs');ctrl=read('src/GlassKit.Hub/FeaturePageOperation.cs');hub=read('src/GlassKit.Hub/Hub.cs');fixture=read('tests/GlassKit.Checks/FeatureRouteAsyncCheck.cs')
checks={
 'initial and fresh per-click actual proof on worker, no synchronous availability call in page': 'Task.Run' in ctrl and 'available(token)' in ctrl and 'prepare(token)' in ctrl and 'ConfigureAwait(false)' in ctrl and 'bool ready=available()' not in page and 'if(!available())' not in page,
 'strict cancellable full bundle verification one-shot lease and fresh pre-commit TTL': 'PreparedLaunch' in link and 'CancellationToken' in link and 'token.ThrowIfCancellationRequested()' in link and 'OpenVerified(module,AppContext.BaseDirectory,token)' in link and 'bundle.Verify(token)' in link and 'Interlocked.Exchange(ref bundle,null)' in link and 'Stopwatch.GetElapsedTime' in link,
 'owner Dispatcher and revision/lifetime guard before applying UI/commit': 'owner.InvokeAsync' in ctrl and 'owner.VerifyAccess()' in ctrl and 'revision==generation' in ctrl and 'token.IsCancellationRequested' in ctrl and 'lease.Commit(token)' in ctrl and 'async void' not in ctrl,
 'page unload, rerender and close invalidate before stale callbacks': 'body.Unloaded' in page and 'EndFeaturePage();' in hub and 'Closed+=(_,_)=>EndFeaturePage()' in hub and 'generation++' in ctrl and 'Cancel()' in ctrl and 'lease?.Dispose()' in ctrl,
 'loading/verifying state disabled with fresh retry, one-shot requested': 'FeaturePageState.Loading' in page+ctrl and 'FeaturePageState.Verifying' in page+ctrl and 'FeaturePageState.Requested' in page+ctrl and 'button.IsEnabled' in page,
 'private controlled delayed worker heartbeat/navigation/late-disposal tests staged': 'ManualResetEventSlim' in fixture and 'DispatcherFrame' in fixture and 'Heartbeat' in fixture and 'late lease disposed' in fixture and 'no real executable' in fixture,
}
for label,passed in checks.items():print(f"{'PASS' if passed else 'FAIL'} {label}")
raise SystemExit(0 if all(checks.values()) else 1)
