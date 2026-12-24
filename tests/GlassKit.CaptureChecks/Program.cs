using GlassKit.Dock.Search;
using System.Runtime.InteropServices;

int count=0;void Check(bool ok,string label){Console.WriteLine((ok?"PASS ":"FAIL ")+label);if(!ok)Environment.Exit(1);count++;}
int calls=0;bool Start()=>++calls==1;
Check(CaptureLink.Route("glass","capture",Start)==true&&calls==1,"explicit Glass Capture action invokes exactly once");
Check(CaptureLink.Route("glass","capture",Start)==false&&calls==2,"failed activation remains failure rather than fake capture");
Check(CaptureLink.Route("files","capture",Start)==null&&CaptureLink.Route("glass","capture;calc",Start)==null&&
    CaptureLink.Route("glass","Capture",Start)==null&&CaptureLink.Route("actions","capture",Start)==null&&CaptureLink.Route("glass","",Start)==null&&calls==2,
    "foreign source, malformed target, case mismatch and unselected action cannot invoke capture");
string? target=null;
Check(CaptureLink.OpenWith(appId=>{target=appId;return(0,1234);})&&target==CaptureLink.AppId,
    "activation receives only fixed Snipping Tool app identity");
Check(!CaptureLink.OpenWith(_=>(unchecked((int)0x80004005),1234))&&!CaptureLink.OpenWith(_=>(0,0)),
    "failed HRESULT or missing PID is not reported as launch");
Check(!CaptureLink.OpenWith(_=>throw new COMException("fixture"))&&!CaptureLink.OpenWith(_=>throw new UnauthorizedAccessException("fixture")),
    "missing activation service or denied permission safely fails");
Console.WriteLine($"PASS total {count}; synthetic activation only, no screenshot, desktop or clipboard access.");

