using GlassKit.Core;

namespace GlassKit.Dock;

// Only the visual audio badge on the centre Dock participates in this gate.
// Transport, volume/card state, connection status and tray updates remain independent.
static class AudioBadgeInvalidation
{
    static int Paint(AudioLevel? level)=>level is {Muted:true}?2:level is {Playing:true}?1:0;
    internal static bool ShouldRedraw(bool visible,bool hiding,bool indicators,bool audioEnabled,
        Tile[] tiles,AudioState? previous,AudioState? next){
        if(!visible||hiding||!indicators)return false;
        // Preserve the existing connection transition invalidation even if no tile has a badge.
        if(previous==null||next==null)return previous!=null||next!=null;
        if(!audioEnabled)return false;
        try{
            foreach(var tile in tiles){
                // Exactly the same path fallback and first-match lookup as Dock.Level(tile).
                var path=tile.Windows.FirstOrDefault()?.Path??tile.App.Key;
                if(Paint(previous.Find(path))!=Paint(next.Find(path)))return true;
            }
            return false;
        }
        // A malformed old frame must not strand the next callback. Preserve the
        // former paint request; transport/render validation remains unchanged.
        catch(ArgumentNullException){return true;}
        catch(NullReferenceException){return true;}
    }
}
