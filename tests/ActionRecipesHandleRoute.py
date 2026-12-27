from pathlib import Path
src=Path('src/GlassKit.Core')
p=src/'PinnedRecipeFile.cs'
assert p.is_file(),'missing dispatch-time retained local file handle'
lock=p.read_text('utf-8-sig');route=(src/'ActionRecipeRoutes.cs').read_text('utf-8-sig')
assert 'FileShare.Read,' in lock and 'GetFinalPathNameByHandleW' in lock and 'GetFileInformationByHandle' in lock
assert 'CreateFileW' in lock and 'ShareRead|ShareWrite' in lock and 'OpenReparsePoint' in lock
assert 'FileAttributes.ReparsePoint' in lock and 'FileAttributes.Offline' in lock and 'DriveFormat' in lock
assert 'using var pinned=PinnedRecipeFile.Open' in route and 'pinned.VerifySamePath' in route and 'WorkspaceLink.ShowStandalone' in route
assert 'Func<string,RecipeDispatch>' in route and 'Func<bool> open' not in route
assert 'Process.Start(' not in lock+route and 'FileAccess.Write' not in lock
print('PASS: retained file/ancestor handles, expected proof forwarded, no new direct launch/write route')
