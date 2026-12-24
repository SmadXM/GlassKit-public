namespace GlassKit.Workspace;
internal sealed record UndoStep(long Token,string App,Layout Before,Layout Expected);
internal sealed record MoveStats(int Requested,int Same,int Skipped);
internal sealed class Session(Windows windows)
{
    List<UndoStep> last=[];
    internal bool CanUndo=>last.Count!=0;
    internal (Profile Save,int Skipped) Capture(string name,IReadOnlyList<Live> selection){
        if(!Store.LegalName(name)||selection.Count is <1 or >Store.Limit)throw new InvalidOperationException();
        var entries=selection.Select(w=>windows.Remember(w)).OfType<Entry>().DistinctBy(e=>e.Token).ToArray();
        if(entries.Length==0)throw new InvalidOperationException();return(new(name,entries),selection.Count-entries.Length);
    }
    static Live? Unique(IEnumerable<Live> all,long token,string app){
        var matches=all.Where(w=>w.Token==token&&w.App.Equals(app,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();return matches.Length==1?matches[0]:null;
    }
    internal MoveStats Restore(Profile p){
        var all=windows.List();var screens=Windows.Screens();if(screens.Count==0)return new(0,0,p.Windows.Length);
        int same=0,skip=0;List<UndoStep> next=[];
        foreach(var e in p.Windows){
            var live=Unique(all,e.Token,e.App);if(live==null){skip++;continue;}
            var to=Geometry.Target(e.Layout,screens);
            if(Geometry.Matches(live.Layout,to)){same++;continue;}
            if(windows.Place(live,to))next.Add(new(e.Token,e.App,live.Layout,to));else skip++;
        }
        if(next.Count>0)last=next;return new(next.Count,same,skip);
    }
    internal MoveStats Undo(){
        var all=windows.List();var screens=Windows.Screens();var steps=last;last=[];
        if(screens.Count==0)return new(0,0,steps.Count);
        int sent=0,skip=0;
        foreach(var step in steps){
            var live=Unique(all,step.Token,step.App);
            if(live==null||!Geometry.Matches(live.Layout,step.Expected)||!windows.Place(live,Geometry.Target(step.Before,screens))){skip++;continue;}
            sent++;
        }
        return new(sent,0,skip);
    }
}
