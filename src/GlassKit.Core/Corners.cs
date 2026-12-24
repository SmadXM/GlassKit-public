namespace GlassKit.Core;

public enum CornerAction { None, Launcher, ControlCenter, Notifications, TaskView, Desktop, Capture }
public enum CornerModifier { None, Shift, Control, Alt }
[Flags] public enum CornerKeys { None=0, Shift=1, Control=2, Alt=4, Windows=8 }
public enum CornerLocation { Outside=-1, TopLeft, TopRight, BottomLeft, BottomRight }
public readonly record struct CornerBinding(CornerAction Action=CornerAction.None,CornerModifier Modifier=CornerModifier.None)
{
    internal CornerBinding Checked()=>Enum.IsDefined(Action)&&Enum.IsDefined(Modifier)?this:default;
    [System.Text.Json.Serialization.JsonIgnore] public CornerKeys Required=>Modifier switch{
        CornerModifier.Shift=>CornerKeys.Shift,CornerModifier.Control=>CornerKeys.Control,CornerModifier.Alt=>CornerKeys.Alt,_=>CornerKeys.None
    };
}
public sealed record CornerPlan(bool Enabled=false,int DwellMs=500,
    CornerBinding TopLeft=default,CornerBinding TopRight=default,CornerBinding BottomLeft=default,CornerBinding BottomRight=default)
{
    public CornerBinding At(CornerLocation where)=>where switch{
        CornerLocation.TopLeft=>TopLeft,CornerLocation.TopRight=>TopRight,
        CornerLocation.BottomLeft=>BottomLeft,CornerLocation.BottomRight=>BottomRight,_=>default
    };
    public bool Watches()=>Enabled&&(TopLeft.Action!=CornerAction.None||TopRight.Action!=CornerAction.None||BottomLeft.Action!=CornerAction.None||BottomRight.Action!=CornerAction.None);
    public CornerPlan With(CornerLocation where,CornerBinding binding)=>where switch{
        CornerLocation.TopLeft=>this with{TopLeft=binding},CornerLocation.TopRight=>this with{TopRight=binding},
        CornerLocation.BottomLeft=>this with{BottomLeft=binding},CornerLocation.BottomRight=>this with{BottomRight=binding},_=>this
    };
    public CornerPlan Checked()=>this with{DwellMs=DwellMs is 400 or 500 or 600?DwellMs:500,
        TopLeft=TopLeft.Checked(),TopRight=TopRight.Checked(),BottomLeft=BottomLeft.Checked(),BottomRight=BottomRight.Checked()};
}

// Time and input supplied by the owning UI thread; no timers, hooks or actions here.
public sealed class CornerGesture
{
    CornerLocation active=CornerLocation.Outside;
    long since=-1,releaseDeadline=-1;
    bool latched,needExit;
    public void Reset(bool requireExit=false){
        active=CornerLocation.Outside;since=releaseDeadline=-1;latched=false;needExit=requireExit;
    }
    public CornerAction? Step(CornerPlan plan,CornerLocation target,CornerKeys keys,bool safe,bool requiresRelease,long time){
        if(target==CornerLocation.Outside){Reset();return null;}
        if(needExit)return null; // enabling, resuming after fullscreen or display changes never fires an occupied corner
        if(active!=target){active=target;since=releaseDeadline=-1;latched=false;}
        var binding=plan.At(target);
        if(!safe||!plan.Enabled||binding.Action==CornerAction.None||binding.Checked()!=binding){
            latched=true;since=releaseDeadline=-1;return null;
        }
        if(latched)return null;
        CornerAction Fire(){latched=true;since=releaseDeadline=-1;return binding.Action;}
        if(releaseDeadline>=0){
            if(time>releaseDeadline||time<since||keys!=CornerKeys.None&&keys!=binding.Required){
                latched=true;return null;
            }
            return keys==CornerKeys.None?Fire():null;
        }
        if(keys!=binding.Required){since=-1;return null;}
        if(since<0||time<since){since=time;return null;}
        int dwell=plan.DwellMs is 400 or 500 or 600?plan.DwellMs:500;
        if(time-since<dwell)return null;
        // Never synthesize a shortcut while user modifier keys are down.
        // For those routes only, require release inside this same corner.
        if(requiresRelease&&keys!=CornerKeys.None){releaseDeadline=time+2000;return null;}
        return Fire();
    }
}
