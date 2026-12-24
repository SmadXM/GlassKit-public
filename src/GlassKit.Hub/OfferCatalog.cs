namespace GlassKit.Hub;

// Returns only trusted version metadata; no real user profile, window or module control is needed to exercise this scan.
internal static class OfferCatalog {
    internal static Task<Dictionary<string,string>> ScanAsync(string directory,CancellationToken cancel,Action<string> error)
        =>Task.Run(()=>{
            var offers=new Dictionary<string,string>();
            try{
                if(!Directory.Exists(directory))return offers;
                foreach(var path in Directory.EnumerateFiles(directory,"GlassKit.*.zip").Take(32)){
                    cancel.ThrowIfCancellationRequested();
                    try{
                        var m=Packages.InspectOffer(path,cancel);
                        if(!offers.TryGetValue(m.Id,out var previous)||Version.Parse(m.Version)>Version.Parse(previous))
                            offers[m.Id]=m.Version;
                    }catch(Exception e) when(e is not OperationCanceledException){error(e.Message);}
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){error(e.Message);}
            cancel.ThrowIfCancellationRequested();
            return offers;
        },cancel);
}
