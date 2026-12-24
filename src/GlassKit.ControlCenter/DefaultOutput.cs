namespace GlassKit.ControlCenter;

// Optional Windows desktop policy interface. Never change communications or per-app preferences.
static class DefaultOutput
{
    [ComImport,Guid("F8679F50-850A-41CF-9C72-430F290290C8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicy {
        void MixFormat();void Format();void ResetFormat();void SetFormat();void Period();void SetPeriod();
        void Mode();void SetMode();void Property();void SetProperty();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string endpoint,int role);
    }
    public static void Select(string id,bool capture=false){
        if(capture&&!CaptureInputs.Read().Devices.Any(d=>d.Id==id))throw new IOException("Микрофон больше не подключён.");
        var devices=(IEndpoints)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"),true)!)!;
        try{
            string Current(int role){
                devices.GetDefaultAudioEndpoint(capture?1:0,role,out var d);
                try{d.GetId(out string name);return name;}finally{Marshal.ReleaseComObject(d);}
            }
            var prev=Current(0);var media=Current(1);
            devices.GetDevice(id,out var target);
            try{target.GetState(out int state);if(state!=1)throw new IOException();}finally{Marshal.ReleaseComObject(target);}
            var policy=(IPolicy)Activator.CreateInstance(Type.GetTypeFromCLSID(new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"),true)!)!;
            try{
                policy.SetDefaultEndpoint(id,0);policy.SetDefaultEndpoint(id,1);
                if(Current(1)!=id||Current(0)!=id)throw new IOException();
            }catch{
                policy.SetDefaultEndpoint(prev,0);policy.SetDefaultEndpoint(media,1);throw;
            }finally{Marshal.ReleaseComObject(policy);}
        }finally{Marshal.ReleaseComObject(devices);}
    }
}
