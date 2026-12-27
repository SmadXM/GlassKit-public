"""Source contract only; actual temporary NTFS fixture is separate."""
from pathlib import Path
base = Path(__file__).resolve().parents[1]
store = base / "src/GlassKit.Core/RecipeStore.cs"
catalog = base / "src/GlassKit.Core/SavedRecipeCatalog.cs"
assert store.is_file() and catalog.is_file(), "Local typed recipe store/catalogue not implemented"
s, c = store.read_text(encoding="utf-8"), catalog.read_text(encoding="utf-8")
for anchor in (
    '"actions-v1.json"', '"actions-v1.lock"', 'RecipeJson.Read(data)', 'RecipeJson.Write(',
    'RecipeJson.MaximumBytes', 'SHA256.HashData', 'FileMode.CreateNew', 'FileShare.None',
    'Flush(true)', 'File.Move(owned,file,', 'FileAttributes.ReparsePoint',
    'FileAttributes.Offline', 'DriveType.Fixed', 'RecipeEditStatus.Conflict',
    'ReferenceEquals(active,preview)', '30000', 'RecipeEditStatus.Expired',
    'RecipeEditStatus.Cancelled', 'PreviewCreate(', 'PreviewSave(', 'PreviewRename(', 'PreviewDelete(',
    'StringComparer.OrdinalIgnoreCase', 'ReadCore()', 'RecipeEditStatus.NotCurrent',
):
    assert anchor in s, anchor
for anchor in ('SavedRecipeReference', 'RecipeJson.Write([recipe])', 'StringComparison.Ordinal', 'snapshot.Revision', 'Fingerprint'):
    assert anchor in c, anchor
for danger in ('Process.Start', 'ProcessStartInfo', 'Registry.', 'ShellExecute', 'Environment.SpecialFolder', 'Directory.CreateDirectory', 'File.WriteAllText'):
    assert danger not in s+c, danger
preview = s[s.index('RecipeEditPreview Plan('):s.index('public RecipeEditResult Confirm(')]
assert 'File.Move' not in preview and 'FileStream' not in preview and 'File.Delete' not in preview
publish = s[s.index('File.Move(owned,file,'):s.index('}catch(Exception e) when(Failed(e)){return Unavailable();}')]
assert 'var persisted=ReadCore();' in publish and 'persisted.Revision!=next' in publish and 'RecipeEditStatus.Committed,persisted' in publish, "Commit must use exact post-move disk readback"
raw = s[s.index('static string ValidateRawRoot('):s.index('enum PathKind')]
for anchor in ('part is "." or ".."', "part.EndsWith(' ')", "part.EndsWith('.')", 'ReservedDevice(', 'Path.GetInvalidFileNameChars()', 'raw.Length<4', 'Path.GetFullPath(raw)'):
    assert anchor in raw, anchor
assert raw.index('ReservedDevice(') < raw.index('Path.GetFullPath(raw)'), "Raw alias validation precedes canonicalization"
print("PASS source: bounded strict store, explicit revision/one-shot commit, typed catalogue; no launcher route")
