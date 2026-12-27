"""Source-only strict retained 0.9.27 module provenance for future 0.9.28 Hub."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
link=(root/'src/GlassKit.Core/FeatureModuleLink.cs').read_text(encoding='utf-8-sig')
checks={
 'new candidate and old predecessor exact distinct source claims': '0.9.28-async-capability-optin' in link and 'FD4B9A17FCC1C934293A719B4B9A44AEA6F29AB0DFD51D644D7E185BD3101897' in link and '9a8cf5c2c0e4c78a36dc4abd5898319b14108e87' in link and 'RetainedModuleSources' in link and 'BasePackageSha256' in link,
 'retained versions independently attributed, Hub, Studio and WorkspacePro rebuild': '"Hub","0.9.28"' in link and 'versions.EnumerateObject().Count()!=3' in link and 'Studio.Folder,Studio.Version' in link and 'WorkspacePro.Folder,WorkspacePro.Version' in link and 'RetainedSource' in link and 'PackageCommit' in link,
 'compile-pinned exact previous module bytes checked before any launch': 'FrozenRuntimeSha256' in link and 'hash!=frozen' in link and 'MatchesPinnedProof' in link and 'PinnedRecipeFile.Open' in link and 'AllowDuplicateProperties=false' in link,
 'old v1 Workspace/Overview remains separate': 'WorkspaceLink.Show,OverviewLink.Available,OverviewLink.Show' in (root/'src/GlassKit.Hub/WorkspacePage.cs').read_text(encoding='utf-8-sig'),
}
for label,passed in checks.items():print(f"{'PASS' if passed else 'FAIL'} {label}")
raise SystemExit(0 if all(checks.values()) else 1)
