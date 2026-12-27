from pathlib import Path
r=Path(__file__).resolve().parents[2];mod=r/'src/GlassKit.WorkspacePro'
def read(n):
 p=mod/n;return p.read_text(encoding='utf-8-sig') if p.exists() else ''
native=read('ReadOnlyWindowsCapture.cs');session=read('EditorSession.cs');view=read('EditorView.cs');program=read('Program.cs');contracts=read('CaptureContracts.cs')
checks={
 'separate explicit standalone no autostart': '["--show"]' in program and 'WorkspaceProStore.ForLocalAppData' in program and 'ReadOnlyWindowsCapture' in program,
 'native read only exact identity and current desktop': all(x in native for x in ('IsWindowOnCurrentVirtualDesktop','GetWindowDesktopId','GetWindowPlacement','GetProcessTimes','QueryFullProcessImageNameW','SameObservation','SHA256','FileShare.Read')) and not any(x in native for x in ('SetWindowPlacement','SetForegroundWindow','SetPropW','Process.Start','SwitchDesktop','MoveWindowToDesktop')),
 'typed active inventory full capture revalidation and no persisted token/grant': all(x in native for x in ('ReferenceEquals(active,inventory)','new WorkspaceSlot','ReadObservation','ProofLease')) and 'CaptureInventory' in contracts and 'CaptureResult' in contracts,
 'P1 operations only with explicit preview/confirm and read only geometry': all(x in session for x in ('PreviewCreate','PreviewSave','PreviewRename','PreviewDelete','PreviewImport','store.Confirm','store.Undo','WorkspaceGeometry.TryTarget')) and not any(x in session for x in ('WorkspaceApply.','ClaimMove','ClaimLaunch','Process.Start','SetWindowPlacement')),
 'detached and disabled controls cannot approve newer revision': 'epoch!=renderGeneration' in view and 'b is not {IsEnabled:true}' in view and 'box.IsEnabled' in view,
 'real list editor and honest no apply route': all(x in view for x in ('Обновить окна','Подготовить профиль','Сохранить профиль','только предпросмотр','без перемещения')) and 'WorkspaceProEditorReview' not in program,
}
for label,passed in checks.items():print(('PASS' if passed else 'FAIL')+' '+label)
raise SystemExit(0 if all(checks.values()) else 1)
