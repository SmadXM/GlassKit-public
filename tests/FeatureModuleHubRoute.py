"""Source-only integrated opt-in routing guard. No real modules launched."""
from pathlib import Path
root=Path(__file__).resolve().parents[1]
def read(path):
 p=root/path
 return p.read_text(encoding='utf-8-sig') if p.is_file() else ''
link=read('src/GlassKit.Core/FeatureModuleLink.cs')
actions=read('src/GlassKit.Core/ActionRecipeRoutes.cs')
hub=read('src/GlassKit.Hub/Hub.cs')
page=read('src/GlassKit.Hub/FeaturePages.cs')
checks={
 'exact explicit Studio no args and Actions --show capabilities': 'GlassKit.Studio' in link and 'GlassKit.Actions' in link and 'GlassKit.WorkspacePro' in link and '"1.0.1"' in link and '"0.1.0"' in link and 'ArgumentList.Add("--show")' in link and 'FeatureModule.Actions' in link,
 'strict root and package manifest metadata, paired file identity': 'LocalNtfsOrigin' in link and '"Hub"' in link and '"BUILD_INFO.json"' in link and 'AllowDuplicateProperties=false' in link and 'RuntimeSha256' in link and 'PinnedRecipeFile.Open' in link and 'VerifySamePath' in link and 'AssemblyName.GetAssemblyName' in link,
 'typed explicit local launch only, no diagnostics, auto-start, registry or global input': 'Process.Start(Command(' in link and 'UseShellExecute=false' in link and all(x not in link+page for x in ('--review-studio','Registry.','StartupRegistration','RegisterHotKey','SendInput','SetForegroundWindow','ShellExecute=true')),
 'own reusable dedicated Hub pages preserve Workspace/Overview': '16=>StudioPage()' in hub and '17=>ActionsPage()' in hub and '18=>WorkspaceProPage()' in hub and '14=>WorkspacePage()' in hub and 'FeatureModuleLink.Available' in page and 'FeatureModuleLink.Prepare' in page and 'operation?.Click()' in page and 'Открыть Glass Studio' in page and 'Открыть Glass Actions' in page and 'Открыть Glass Workspace Pro' in page,
 'Actions sibling locator rejects nonlocal origin before probing': 'FeatureModuleLink.LocalNtfsOrigin(origin)' in actions and 'LocalLocate(' in actions and 'WorkspaceLink.ShowStandalone' in actions and 'PinnedRecipeFile.Open' in actions,
 'new modules not registered for background polling': 'ids=["Audio","Dock"]' in read('src/GlassKit.Hub/Modules.cs') and 'WorkspaceLink.Show,OverviewLink.Available,OverviewLink.Show' in read('src/GlassKit.Hub/WorkspacePage.cs'),
}
for label,passed in checks.items():print(f"{'PASS' if passed else 'FAIL'} {label}")
raise SystemExit(0 if all(checks.values()) else 1)
