"""Source guard for opt-in Actions module; actual WPF test is separately leased."""
from pathlib import Path
base = Path(__file__).resolve().parents[1]
src = base / "src/GlassKit.Actions"
assert all((src / f).is_file() for f in ("Program.cs","ActionsSession.cs","ActionsPane.cs","GlassKit.Actions.csproj")), "Standalone Actions module not implemented"
program, session, pane = ((src / f).read_text(encoding="utf-8") for f in ("Program.cs","ActionsSession.cs","ActionsPane.cs"))
for anchor in ('["--show"]', 'SpecialFolder.LocalApplicationData', 'new RecipeStore(', 'ActionRecipeRoutes.Bundled()', 'new ActionsPane('):
    assert anchor in program, anchor
for anchor in ('store.PreviewCreate(', 'store.PreviewSave(', 'store.PreviewRename(', 'store.PreviewDelete(', 'store.Confirm(', 'SavedRecipeCatalog.Resolve(', 'store.Read()', 'runner.Preview(', 'runner.Execute(', 'runner.Dismiss(', 'SavedRecipeReference', 'NeedsRefresh'):
    assert anchor in session, anchor
assert session.count('SavedRecipeCatalog.Resolve(')>=2,"Fresh typed catalogue resolution at preview and confirm"
for anchor in ('actions:new','actions:preview-edit','actions:confirm-edit','actions:preview-run','actions:confirm-run','actions:delete','actions:rename','actions:reset','PART_ContentHost','Kit.Row','RecipeStepStatus.RequestSent','Dirty','Task.Run','actions:cancel'):
    assert anchor in pane, anchor
for danger in ('Process.Start','ProcessStartInfo','Registry.','StartupRegistration','ShellExecute','SetForegroundWindow','Directory.CreateDirectory','File.WriteAllText','File.WriteAllBytes','Session.Restore','ComboBox'):
    assert danger not in program+session+pane, danger
review = (base / 'tests/GlassKit.ActionsModuleReview/GlassKit.ActionsModuleReview.csproj').read_text(encoding="utf-8")
assert 'ActionsSession.cs' in review and 'ActionsPane.cs' in review and 'Program.cs' not in review
print("PASS source: manual standalone, actual store/typed catalogue, explicit edit/run confirmation, no generic launch/system writes")
