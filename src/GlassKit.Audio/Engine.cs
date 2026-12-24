using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32.SafeHandles;
using GlassKit.Core;

namespace GlassKit.Audio;

record Output(string Id, string Name, int Form);
record Channel(string Id,int Pid,int Level,bool Muted);
record Mix(string Path, string Name, int Level, bool Muted, bool Playing, int Count, string[] Devices, string? Preference, bool Mixed) { public Channel[] Channels {get;init;}=[]; public bool MuteMixed {get;init;} }
record Snapshot(Mix[] Apps, Output[] Outputs, string Default, string Error)
{
    public GlassKit.Core.AudioLevel? Master {get;init;}
    public MicrophoneControl? Microphone {get;init;}
    public static readonly Snapshot Empty = new([], [], "", "");
    public string DeviceName(string id) => id == "" ? "По умолчанию" : Outputs.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Name ?? "Устройство недоступно";
    public Mix? Find(string? key) => Apps.FirstOrDefault(x => x.Path.Equals(key, StringComparison.OrdinalIgnoreCase));
}

static class Identity
{
    [DllImport("kernel32")] static extern SafeProcessHandle OpenProcess(int access, bool inherit, int id);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(SafeProcessHandle h, int flags, StringBuilder path, ref int length);
    [DllImport("kernel32")] static extern int GetApplicationUserModelId(SafeProcessHandle h, ref int length, [Out] char[] name);
    public static string PathFor(int pid)
    {
        using var h = OpenProcess(0x1000, false, pid);
        int n = 1024; var b = new StringBuilder(n);
        return !h.IsInvalid && QueryFullProcessImageName(h, 0, b, ref n) ? b.ToString() : "";
    }
    public static string ModelId(int pid)
    {
        using var h = OpenProcess(0x1000, false, pid);
        int n = 512; var b = new char[n];
        return !h.IsInvalid && GetApplicationUserModelId(h, ref n, b) == 0 ? new string(b, 0, Math.Max(0, n - 1)) : "";
    }
    public static string Label(string path)
    {
        if (path == Engine.SystemKey) return "Системные звуки";
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
        }
        catch (Exception) { }
        return Path.GetFileNameWithoutExtension(path);
    }
}

sealed class Engine : IDisposable
{
    public const string SystemKey = ":system:";
    readonly BlockingCollection<Action> work = new();
    readonly Thread worker;
    readonly Action<Snapshot> publish;
    readonly AudioEvents sink;
    readonly List<ISessions> managers = [];
    readonly List<Stream> streams = [];
    readonly List<Output> outputs = [];
    readonly Dictionary<string, string> labels = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<int, Process> watched = [];
    readonly Guid source = Guid.NewGuid();
    IEndpoints? devices;
    IEndpointLevel? master,capture;
    string captureId="",captureName="";
    AppRouting? policy;
    string primary = "", fault = "";
    int queued, stopping;
    record Stream(IStreamInfo Control, ILevel Volume, string Path, int Pid, string Device,string Instance);
    readonly bool masterOnly,captureControls;
    public Engine(Action<Snapshot> publish,bool masterOnly=false,bool captureControls=false)
    {
        this.publish = publish;this.masterOnly=masterOnly;this.captureControls=captureControls&&!masterOnly;
        sink = new(Signal,this.captureControls);
        worker = new Thread(Loop) { Name = "Glass Audio · MTA", IsBackground = true };
        worker.SetApartmentState(ApartmentState.MTA); worker.Start();
    }
    void Post(Action a)
    {
        if (Volatile.Read(ref stopping) != 0) return;
        try { work.TryAdd(a); } catch (InvalidOperationException) { }
    }
    void Signal(bool topology)
    {
        int flag = topology ? 2 : 1;
        if (Interlocked.Or(ref queued, flag) != 0) return;
        Post(() =>
        {
            int pending = Interlocked.Exchange(ref queued, 0);
            if ((pending & 2) != 0) Scan();
            Publish();
        });
    }
    public void Refresh() => Signal(true);
    public void ReadLevels() => Signal(false);
    void Loop()
    {
        try
        {
            Refresh();
            foreach (var job in work.GetConsumingEnumerable())
            {
                if (Volatile.Read(ref stopping) != 0) break;
                try { job(); }
                catch (Exception) { publish(Snapshot.Empty with { Error = "Не удалось прочитать аудиосессии" }); }
            }
        }
        finally
        {
            Clear();
            if (devices != null) { try { devices.Unregister(sink); } catch (COMException) { } Drop(devices); }
            policy?.Dispose();
        }
    }
    static void Drop(object obj) => Marshal.ReleaseComObject(obj);
    void Clear()
    {
        if(master!=null){
            try{master.Unregister(sink);}catch(COMException){}
            Drop(master);master=null;
        }
        ClearCapture();
        foreach (var s in streams) { try { s.Control.Unregister(sink); } catch (COMException) { } Drop(s.Control); }
        streams.Clear();
        foreach (var m in managers) { try { m.Unregister(sink); } catch (COMException) { } Drop(m); }
        managers.Clear(); outputs.Clear();
        foreach (var p in watched.Values) { p.Exited -= OnExit; p.Dispose(); }
        watched.Clear();
    }
    void OnExit(object? sender, EventArgs e) => Signal(true);
    bool Watch(int pid)
    {
        if (watched.ContainsKey(pid)) return true;
        Process? p = null;
        try
        {
            p = Process.GetProcessById(pid);
            if (p.HasExited) { p.Dispose(); return false; }
            p.Exited += OnExit; p.EnableRaisingEvents = true;
            watched.Add(pid, p); return true;
        }
        catch (Exception) { p?.Dispose(); return false; }
    }
    void Scan()
    {
        fault = ""; primary = "";
        if (devices == null)
        {
            devices = (IEndpoints)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;
            devices.Register(sink);
            if(!masterOnly)policy = new();
        }
        Clear();
        try
        {
            devices.GetDefaultAudioEndpoint(0, 1, out var def);
            try {
                def.GetId(out primary);
                def.Activate(typeof(IEndpointLevel).GUID,23,0,out var endpoint);
                master=(IEndpointLevel)endpoint;
                master.Register(sink);
            } finally { Drop(def); }
        }
        catch (COMException) { }
        if(captureControls)ConnectCapture();
        devices.EnumAudioEndpoints(0, 1, out var list);
        try
        {
            list.GetCount(out int n);
            for (int i = 0; i < n; i++) try
                {
                    list.Item(i, out var device);
                    try { AddDevice(device); } finally { Drop(device); }
                }
                catch (COMException) { fault = "Часть устройств недоступна"; }
        }
        finally { Drop(list); }
        if (outputs.Count == 0) fault = "Нет устройств воспроизведения";
        foreach (var key in labels.Keys.Where(k => !streams.Any(s => s.Path == k)).ToArray()) labels.Remove(key);
    }
    void AddDevice(IDevice device)
    {
        device.GetId(out var id);
        device.OpenPropertyStore(0, out var props);
        try
        {
            string name = PropertyValue.Read(props, new(new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14));
            int.TryParse(PropertyValue.Read(props, new(new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), 0)), out var form);
            outputs.Add(new(id, name, form));
        }
        finally { Drop(props); }
        if(masterOnly)return;
        device.Activate(typeof(ISessions).GUID, 23, 0, out var obj);
        var m = (ISessions)obj;
        managers.Add(m); m.Register(sink);
        m.GetSessionEnumerator(out var items);
        try
        {
            items.GetCount(out int count);
            for (int j = 0; j < count; j++)
            {
                items.GetSession(j, out var item);
                bool keep = false;
                try
                {
                    var stream = (IStreamInfo)item;
                    stream.GetState(out int state);
                    if (state == 2) continue;
                    bool sys = stream.IsSystem() == 0;
                    int pid = 0;
                    if (!sys && (stream.Pid(out pid) != 0 || pid <= 0 || !Watch(pid))) continue;
                    string path = sys ? SystemKey : Identity.PathFor(pid);
                    if (path == "") continue;
                    if (!labels.ContainsKey(path)) labels[path] = Identity.Label(path);
                    var level = (ILevel)item;
                    string instance="";
                    try {stream.Instance(out instance);}catch(COMException){}
                    stream.Register(sink);
                    streams.Add(new(stream, level, path, pid, id,instance)); keep = true;
                }
                catch (COMException) { }
                finally { if (!keep) Drop(item); }
            }
        }
        finally { Drop(items); }
    }
    bool Alive(Stream s) => s.Pid == 0 ? s.Path == SystemKey : watched.TryGetValue(s.Pid, out var p) && !p.HasExited;
    void Publish(string? error = null)
    {
        List<Mix> result = [];
        foreach (var g in streams.Where(Alive).GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var rows = g.Select(s =>
                {
                    s.Control.GetState(out int state); s.Volume.GetVolume(out float v); s.Volume.GetMute(out int m);
                    return (s, state, v, m);
                }).Where(x => x.state != 2).OrderByDescending(x => x.state).ToArray();
                if (rows.Length == 0) continue;
                var active = rows.Where(x => x.state == 1).ToArray();
                var reference = rows[0];
                var preferences = rows.Select(x => x.s.Pid).Distinct().Select(pid => policy?.Read(pid)).Distinct().ToArray();
                result.Add(new(g.Key, labels[g.Key], (int)Math.Round(reference.v * 100), rows.All(x => x.m != 0),
                  active.Length != 0, rows.Length, (active.Length == 0 ? rows : active).Select(x => x.s.Device).Distinct().ToArray(),
                  preferences.Length == 1 ? preferences[0] : null, rows.Any(x => Math.Abs(x.v - reference.v) > .005 || x.m != reference.m)){
                    MuteMixed=rows.Any(x=>x.m!=reference.m),
                    Channels=rows.Length>1 && rows.All(x=>!string.IsNullOrEmpty(x.s.Instance)) &&
                        rows.Select(x=>x.s.Instance).Distinct().Count()==rows.Length
                        ? rows.OrderBy(x=>x.s.Instance,StringComparer.Ordinal).Select(x=>new Channel(x.s.Instance,x.s.Pid,(int)Math.Round(x.v*100),x.m!=0)).ToArray()
                        : []
                });
            }
            catch (COMException) { error = "Сессия недоступна"; }
        }
        var snapshot=new Snapshot(result.OrderBy(x => x.Name).ThenBy(x => x.Path).ToArray(),outputs.ToArray(),primary,error??fault);
        if(master!=null)try{
            master.Scalar(out float value);master.GetMute(out int mute);
            snapshot=snapshot with{Master=new(":master:",(int)Math.Round(value*100),mute!=0,false,snapshot.DeviceName(primary),primary)};
        }catch(COMException){}
        if(captureControls&&capture!=null)try{
            capture.GetMute(out int muted);
            snapshot=snapshot with{Microphone=new(captureId,captureName,muted!=0)};
        }catch(COMException){}
        publish(snapshot);
    }
    // Capture input metadata and endpoint mute only. No audio client, stream, sample or meter.
    string? DefaultCapture(){
        if(devices==null)return null;
        string? Read(int role){
            devices.GetDefaultAudioEndpoint(1,role,out var d);
            try{d.GetId(out var id);d.GetState(out int status);return status==1?id:null;}
            finally{Drop(d);}
        }
        try{return QuickAudioPolicy.CaptureEndpoint(Read(1),Read(2));}catch(COMException){return null;}
    }
    void ClearCapture(){
        if(capture!=null){try{capture.Unregister(sink);}catch(COMException){}Drop(capture);capture=null;}
        captureId=captureName="";
    }
    void ConnectCapture(){
        if(devices==null||DefaultCapture() is not {} id)return;
        try{
            devices.GetDevice(id,out var d);
            try{
                d.GetState(out int status);if(status!=1||DefaultCapture()!=id)return;
                d.OpenPropertyStore(0,out var props);
                try{captureName=PropertyValue.Read(props,new(new("A45C254E-DF1C-4EFD-8020-67D146A850E0"),14));}
                finally{Drop(props);}
                d.Activate(typeof(IEndpointLevel).GUID,23,0,out var endpoint);
                if(endpoint is not IEndpointLevel c){Drop(endpoint);return;}
                capture=c;capture.Register(sink);captureId=id;
                if(string.IsNullOrWhiteSpace(captureName))captureName="Устройство записи Windows";
            }finally{Drop(d);}
        }catch(Exception e) when(e is COMException or InvalidCastException or UnauthorizedAccessException){ClearCapture();}
    }
    public void SetQuickMicrophone(string endpoint,bool expected,bool desired,Func<bool> valid){
        Post(()=>{
            if(!captureControls||capture==null||!valid()||endpoint!=captureId||desired==expected)return;
            try{
                if(DefaultCapture()!=endpoint){Refresh();return;}
                capture.GetMute(out int observed);
                if((observed!=0)==expected&&valid()&&DefaultCapture()==endpoint)capture.SetMute(desired?1:0,source);
            }catch(COMException){}
            Publish();
        });
    }
    public void SetQuickPlayback(string path,bool expected,bool desired,Func<bool> valid){
        Post(()=>{
            if(!valid()||desired==expected||path==SystemKey||!Path.IsPathFullyQualified(path))return;
            try{
                // Fresh scan prevents a just-created/reordered session from silently becoming
                // part of the target. Recheck all live channels, no mixed-state guessing.
                Scan();
                var selected=streams.Where(s=>s.Path.Equals(path,StringComparison.OrdinalIgnoreCase)&&Alive(s)&&
                    Identity.PathFor(s.Pid).Equals(path,StringComparison.OrdinalIgnoreCase)).Where(s=>{s.Control.GetState(out int st);return st!=2;}).ToArray();
                if(QuickAudioPolicy.MutesMatch(selected.Select(s=>{s.Volume.GetMute(out int observed);return observed!=0;}),expected)&&valid()){
                    foreach(var stream in selected){
                        if(!valid()||!Alive(stream)||!Identity.PathFor(stream.Pid).Equals(path,StringComparison.OrdinalIgnoreCase))break;
                        stream.Volume.GetMute(out int observed);if((observed!=0)!=expected)break;
                        stream.Volume.SetMute(desired?1:0,source);
                    }
                }
            }catch(COMException){}
            Publish();
        });
    }
    public void SetMaster(string endpoint,Func<bool> valid,int? volume,bool? mute){
        Post(()=>{
            if(!valid()||master==null||endpoint!=primary||devices==null)return;
            devices.GetDefaultAudioEndpoint(0,1,out var actual);
            try{
                actual.GetId(out var current);
                if(current!=endpoint)return;
                if(volume is >=0 and <=100)master.SetScalar(volume.Value/100f,source);
                if(mute!=null)master.SetMute(mute.Value?1:0,source);
            }finally{Drop(actual);}
            Publish();
        });
    }
    public void Apply(string path, Func<bool> valid, int? level = null, int? delta = null, bool? muted = null, string? route = null,string? instance=null)
    {
        Post(() =>
        {
            if (!valid()) return;
            var selected = streams.Where(s => s.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && (instance==null||s.Instance==instance) && Alive(s)).ToArray();
            if (selected.Length == 0 || instance!=null&&selected.Length!=1) { Refresh(); return; }
            string? error = null;
            try
            {
                if (route != null)
                {
                    var pids = selected.Select(s => s.Pid).Distinct().ToArray();
                    bool ok = path != SystemKey && (route == "" || outputs.Any(d => d.Id == route)) &&
                      policy?.Assign(pids, route, pid => valid() && selected.Any(s => s.Pid == pid && Alive(s))) == true;
                    if (!ok) error = "Назначение не подтверждено";
                    Scan();
                }
                else
                {
                    if (delta.HasValue)
                    {
                        var first = selected.FirstOrDefault(s => { s.Control.GetState(out int state); return state == 1; }) ?? selected[0];
                        first.Volume.GetVolume(out float now);
                        level = (int)Math.Round(now * 100) + delta;
                    }
                    foreach (var s in selected)
                    {
                        if (!valid() || !Alive(s)) break;
                        if (level.HasValue) s.Volume.SetVolume(Math.Clamp(level.Value, 0, 100) / 100f, source);
                        if (muted.HasValue) s.Volume.SetMute(muted.Value ? 1 : 0, source);
                    }
                }
            }
            catch (Exception) { error = "Не удалось применить изменение"; }
            Publish(error);
        });
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref stopping, 1) != 0) return;
        work.CompleteAdding(); worker.Join(); work.Dispose();
    }
}
