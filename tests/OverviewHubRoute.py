"""Source opt-in routing contract only. Actual metadata/parser and WPF click tests are in StyleCheck."""
from pathlib import Path
root = Path(__file__).resolve().parents[1]
link_path = root / "src/GlassKit.Core/OverviewLink.cs"
link = link_path.read_text(encoding="utf-8-sig") if link_path.is_file() else ""
hub = (root / "src/GlassKit.Hub/WorkspacePage.cs").read_text(encoding="utf-8-sig")
workspace = (root / "src/GlassKit.Core/WorkspaceLink.cs").read_text(encoding="utf-8-sig")
proj = (root / "src/GlassKit.Workspace/GlassKit.Workspace.csproj").read_text(encoding="utf-8-sig")
checks = {
    "explicit separate Overview capability, no v1 command change": "public static class OverviewLink" in link and 'ArgumentList={"--show"}' in workspace and 'ArgumentList={"--overview"}' in link,
    "exact local locator + read-only paired metadata": "WorkspaceLink.Locate(origin,exists)" in link and "AssemblyName.GetAssemblyName" in link and "GlassKit.Workspace.deps.json" in link and "GlassKit.Workspace.runtimeconfig.json" in link,
    "old/incomplete/unknown bundle denied": "new Version(0,1,2,0)" in link and "GlassKit.Workspace/0.1.2" in link and 'type.GetString()=="project"' in link and "MaxDepsBytes" in link and "<Version>0.1.2</Version>" in proj,
    "explicit click rechecks capability before starting exact process": "if(!overviewAvailable())" in hub and "overviewOpen()" in hub and 'Process.Start(OverviewCommand(exe))' in link and "UseShellExecute=false" in link and "WorkingDirectory=Path.GetDirectoryName(executable)!" in link,
    "duplicate property metadata is fail-closed and public route checks local drive type": "AllowDuplicateProperties=false" in link and "DriveType.Fixed or DriveType.Removable" in link and link.count("LocalRuntimeOrigin(AppContext.BaseDirectory)")==2,
    "Hub preserves separate v1 button and no diagnostics/auto-start": "WorkspacePage(WorkspaceLink.Show,OverviewLink.Available,OverviewLink.Show)" in hub and 'Открыть Glass Workspace' in hub and 'Открыть Glass Overview' in hub and '--overview-review' not in hub+link and 'RegisterHotKey' not in hub+link,
}
for label, passed in checks.items(): print(f"{'PASS' if passed else 'FAIL'} {label}")
raise SystemExit(0 if all(checks.values()) else 1)
