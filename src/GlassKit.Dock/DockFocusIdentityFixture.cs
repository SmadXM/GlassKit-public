using System.Reflection;
using System.Windows.Automation;
using System.Windows.Automation.Provider;

namespace GlassKit.Dock;

// Called only on DockInteractionFixture's verified, never-switched private desktop.
// No production Dock, Explorer, app processes, settings, or audio sessions are opened.
internal static class DockFocusIdentityFixture{
    [DllImport("user32",SetLastError=true)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32",SetLastError=true)]static extern nint SendMessageTimeoutW(nint h,uint m,nint w,nint l,uint flags,uint timeout,out nint result);
    static Control App(int id,string key,string title)=>new Control(id,Role.Button,title,new(8+(id-1)*106,5,100,42)){AutomationKey=key};
    static Control Utility()=>new(89,Role.Button,"Search",new(220,5,64,42));
    sealed class FixturePanel:Surface{
        internal readonly List<string> Calls=[];
        internal volatile nint Live;
        protected override int SurfaceKind=>1;
        protected override int Width=>292;
        protected override int Height=>52;
        internal FixturePanel(){
            Config=new(){Theme=Theme.Dark,Effects=Effects.Eco,Motion=0,Pins=[]};
            Palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,false,contrast:false);
            Items=[App(1,"fixture:A","App A"),App(2,"fixture:B","App B"),Utility()];
        }
        internal void Place()=>Show(420,600);
        internal void OnUi(Action act)=>Ui.InvokeAsync(act).Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
        internal int Focused=>Focus;
        internal void Reorder(Control[] next){
            var prior=Items;int old=Focus;
            ClearInteraction();Items=next;Focus=Dock.FocusAfterRefresh(prior,Items,old);
            Redraw();
        }
        internal void Render(string path)=>WriteReviewPng(path,96);
        protected override void Paint(ref Canvas c){
            Live=Handle;
            foreach(var item in Items){
                var b=item.Bounds;
                Dock.PaintAppLens(ref c,new(b.X+2,b.Y+2,b.W-4,b.H-4),false,false,Focus==item.Id,false,Palette.Accent,Palette.Recess);
                c.Label(item.Name,new(b.X,b.Y,b.W,b.H),Palette.Text,Font.CenterValue);
            }
        }
        protected override void Activate(int id){
            if(Items.FirstOrDefault(c=>c.Id==id) is {} item)Calls.Add(item.Name);
        }
    }
    static IRawElementProviderFragment Peer(Panel panel,int id){
        // Use the real runtime provider, not a fake accessibility implementation.
        var type=typeof(Panel).GetNestedType("Peer",BindingFlags.NonPublic)??throw new InvalidOperationException("Provider type not found");
        return (IRawElementProviderFragment)(Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,new object[]{panel,id},null)
            ??throw new InvalidOperationException("Provider creation failed"));
    }
    internal static void Run(nint desktop,string folder,Action<string,bool> check){
        using var panel=new FixturePanel();
        var owner=GetCurrentThreadId();
        Exception? failure=null;
        var driver=new Thread(()=>{
            try{
                if(!SetThreadDesktop(desktop))throw new IOException("Could not join private fixture desktop");
                if(!SpinWait.SpinUntil(()=>panel.Live!=0,4000))throw new IOException("Private identity panel did not paint");
                nint hwnd=panel.Live;
                nint Message(uint msg,nint a,nint b){
                    if(SendMessageTimeoutW(hwnd,msg,a,b,2,1400,out var result)==0)throw new IOException($"Private input {msg:X} timed out");
                    return result;
                }
                var root=Peer(panel,-1);
                var a=root.Navigate(NavigateDirection.FirstChild)??throw new IOException("Missing first child");
                var utility=root.Navigate(NavigateDirection.LastChild)??throw new IOException("Missing utility child");
                var identity=a.GetRuntimeId()??throw new IOException("Missing child runtime ID");
                string? autoId=a.GetPropertyValue(30011) as string;
                a.SetFocus();
                panel.OnUi(()=>panel.Render(Path.Combine(folder,"Dock-Focus-Initial.png")));
                check("private focus starts at App A",panel.Focused==1);
                panel.OnUi(()=>{panel.Reorder([App(1,"fixture:B","App B"),App(2,"fixture:A","App A"),Utility()]);panel.Render(Path.Combine(folder,"Dock-Focus-Reordered.png"));});
                var freshB=root.Navigate(NavigateDirection.FirstChild)??throw new IOException("Missing replacement child");
                var freshA=freshB.Navigate(NavigateDirection.NextSibling)??throw new IOException("Missing moved child");
                check("keyboard focus follows App A when pinned/running order swaps slots",panel.Focused==2);
                check("retained real provider still describes App A after reorder",Equals(a.GetPropertyValue(30005),"App A")&&Equals(a.GetPropertyValue(30008),true));
                check("reordered app retains runtime/automation ID; new slot occupant differs",identity.SequenceEqual(freshA.GetRuntimeId()??[])&&
                    !identity.SequenceEqual(freshB.GetRuntimeId()??[])&&Equals(autoId,freshA.GetPropertyValue(30011))&&!Equals(autoId,freshB.GetPropertyValue(30011))&&
                    autoId!=null&&!autoId.Contains("fixture:",StringComparison.Ordinal));
                ((IInvokeProvider)a).Invoke();
                check("real retained provider Invoke activates A, not slot replacement B",panel.Calls.SequenceEqual(new[]{"App A"}));
                Message(0x100,13,0);Message(0x101,13,0);
                check("real Enter on retained focus targets same semantic app",panel.Calls.SequenceEqual(new[]{"App A","App A"}));
                int before=panel.Calls.Count;
                nint staleRequest=unchecked((nint)(((long)(uint)identity[^1]<<32)|1u));
                check("stale dispatch for A's former slot cannot activate the replacement",Message(0x8014,staleRequest,-1)==0&&panel.Calls.Count==before);
                panel.OnUi(()=>panel.Reorder([App(1,"fixture:B","App B"),Utility()]));
                before=panel.Calls.Count;bool rejected=false;
                try{((IInvokeProvider)a).Invoke();}catch(ElementNotEnabledException){rejected=true;}
                check("removed/off-page app provider is inert; keyboard focus clears",rejected&&panel.Calls.Count==before&&panel.Focused<0);
                panel.OnUi(()=>panel.Reorder([App(1,"fixture:A","Duplicate A1"),App(2,"fixture:a","Duplicate A2"),Utility()]));
                rejected=false;before=panel.Calls.Count;
                try{((IInvokeProvider)a).Invoke();}catch(ElementNotEnabledException){rejected=true;}
                check("duplicate case-insensitive app keys fail closed without selecting either item",rejected&&panel.Calls.Count==before);
                panel.OnUi(()=>panel.Reorder([App(1,"fixture:A","Disabled A") with{Enabled=false},Utility()]));
                rejected=false;
                try{((IInvokeProvider)a).Invoke();}catch(ElementNotEnabledException){rejected=true;}
                check("disabled matching app cannot be invoked through retained provider",rejected&&panel.Calls.Count==before);
                utility.SetFocus();((IInvokeProvider)utility).Invoke();
                check("unchanged unkeyed utility provider still works",panel.Focused==89&&panel.Calls[^1]=="Search");
            }catch(Exception e){failure=e;}
            finally{PostThreadMessageW(owner,0x12,0,0);}
        }){IsBackground=true,Name="GlassKit private identity input driver"};
        driver.Start();panel.Place();
        int result=panel.Run(solid:true,test:true,hidden:true,hosted:true);
        if(!driver.Join(4000)||result!=0)throw new IOException($"Private identity panel did not close normally ({result})");
        if(failure!=null)throw failure;
    }
}
