namespace GlassKit.ControlCenter;

// eCapture + DEVICE_STATE_ACTIVE. Metadata only: no endpoint Activate, audio client,
// stream, meter, sample, notification registration or microphone permission prompt.
static class CaptureInputs{
    internal record Device(string Id,string Name);
    internal record Inventory(Device[] Devices,string Current);
    public static Inventory Read(){
        var api=(IEndpoints)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"),true)!)!;
        try{
            string current="";
            try{api.GetDefaultAudioEndpoint(1,1,out var d);try{d.GetId(out current);}finally{Marshal.ReleaseComObject(d);}}catch(COMException){}
            var devices=new List<Device>();api.EnumAudioEndpoints(1,1,out var list);
            try{
                list.GetCount(out int n);
                for(int i=0;i<n;i++){
                    try{
                        list.Item(i,out var device);try{
                            device.GetId(out var id);device.OpenPropertyStore(0,out var props);string label;
                            try{label=PropertyValue.Read(props,new(new("A45C254E-DF1C-4EFD-8020-67D146A850E0"),14));}
                            finally{Marshal.ReleaseComObject(props);}
                            devices.Add(new(id,string.IsNullOrWhiteSpace(label)?"Устройство записи":label));
                        }finally{Marshal.ReleaseComObject(device);}
                    }catch(COMException){}
                }
            }finally{Marshal.ReleaseComObject(list);}
            return new(devices.ToArray(),current);
        }finally{Marshal.ReleaseComObject(api);}
    }
    public static void ReportCount(string report){
        var inventory=Read();
        File.WriteAllText(report,$"Read-only Core Audio capture endpoint enumeration: active={inventory.Devices.Length}, default-present={inventory.Devices.Any(d=>d.Id==inventory.Current)}. No channels activated and no names, IDs, signal or audio captured.");
    }
}

sealed partial class Center{
    CaptureInputs.Inventory inputs=new([],"");bool inputsLoading;int inputRequest;
    UIElement InputEntry()=>Entry("\uE720","Микрофон",()=>{Go("input");LoadInputs();});
    void InputList(StackPanel panel){
        panel.Children.Add(kit.Label("Устройство ввода Windows",14,null,600));panel.Children.Add(Gap(5));
        foreach(var item in inputs.Devices){
            bool chosen=item.Id==inputs.Current;
            panel.Children.Add(StableAction(Entry("\uE720",item.Name,()=>PickInput(item),chosen?"По умолчанию":"Выбрать для обычных приложений",chosen),"input:"+item.Id));
        }
        if(inputs.Devices.Length==0)panel.Children.Add(kit.Label(inputsLoading?"Проверяем входы…":"Нет активных устройств ввода",13,kit.Secondary));
        panel.Children.Add(Gap(8));panel.Children.Add(Entry("\uE72C","Обновить список",LoadInputs));
        panel.Children.Add(Entry("\uE713","Параметры звука Windows",()=>SystemPage("sound")));
    }
    async void LoadInputs(){
        if(reviewMode)return;
        int token=epoch,pass=++inputRequest;inputsLoading=true;Refresh();
        try{
            var value=await Task.Run(CaptureInputs.Read);
            if(epoch==token&&page=="input"&&pass==inputRequest)inputs=value;
        }catch(Exception e) when(e is COMException or UnauthorizedAccessException or InvalidCastException){
            if(epoch==token&&page=="input"&&pass==inputRequest){inputs=new([],"");warning="Не удалось перечислить микрофоны. Откройте параметры звука Windows.";}
        }finally{if(epoch==token&&page=="input"&&pass==inputRequest){inputsLoading=false;Refresh();}}
    }
    async void PickInput(CaptureInputs.Device choice){
        if(reviewMode||choice.Id==inputs.Current||!inputs.Devices.Contains(choice))return;
        int token=epoch;
        try{
            await Task.Run(()=>DefaultOutput.Select(choice.Id,capture:true));
            if(epoch==token&&page=="input"){warning="";LoadInputs();}
        }catch(Exception){if(epoch==token&&page=="input"){warning="Windows не подтвердила смену входа. Попробуйте через параметры звука.";LoadInputs();}}
    }
}
