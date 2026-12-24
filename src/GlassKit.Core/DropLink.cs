namespace GlassKit.Core;

/// <summary>Open the bundled shelf; paths and file content are never passed on startup.</summary>
public static class DropLink{
    internal static string? Locate(string origin,Func<string,bool> exists)=>WorkspaceLink.LocateStandalone(origin,exists,"Drop");
    public static bool Show()=>WorkspaceLink.ShowStandalone(Locate);
}
