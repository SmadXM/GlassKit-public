using System.Collections.Immutable;
using GlassKit.Core.WorkspacePro;

namespace GlassKit.WorkspacePro;

// Only ephemeral display metadata and actual geometry. No path, HWND/PID,
// executable proof or token travels in the selectable UI list.
internal sealed record CaptureCandidate(string Id,string Application,string Caption,WorkspacePlacement Layout);
internal sealed record CaptureInventory(Guid Epoch,ImmutableArray<CaptureCandidate> Candidates,
    ImmutableArray<WorkspaceMonitor> Monitors,bool Partial,string Notice);
internal sealed record CaptureResult(WorkspaceProProfile? Profile,string Notice);
internal interface IReadOnlyCaptureSource
{
    CaptureInventory Refresh();
    CaptureResult Capture(CaptureInventory inventory,IReadOnlyList<string> selected,string id,string name,string? windowsStudio,string? macStudio);
}
internal sealed record GeometryPreview(WorkspaceSlot Slot,WorkspacePlacement? Target,bool Fallback);
