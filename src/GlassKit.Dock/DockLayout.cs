namespace GlassKit.Dock;

// Native surface limits: 2048 DIP and bounded draw command budget.
internal readonly record struct DockLayout(int Icon,int Capacity,bool Utilities){
    // Maximum 34 leaves space in the 384-command native canvas for all
    // per-app badges, focus, group dots, and outgoing animation icons.
    internal const int MaxMacTiles=34;
    internal static DockLayout Plan(int available,int icon,int count,bool mac){
        int width=Math.Min(2048,available);
        if(!mac)return new(icon,Math.Clamp((width-200)/(icon+15),1,29),true);
        const int room=42; // 10 left + 18 right + potential group separator 14
        const int paging=60;
        int minIcon=Math.Min(icon,20);
        if(count>0&&count<=MaxMacTiles){
            int fit=(width-room)/count-15;
            if(fit>=minIcon)return new(Math.Min(icon,fit),MaxMacTiles,false);
        }
        if(count==0)return new(icon,MaxMacTiles,false);
        int usable=Math.Max(1,Math.Min(MaxMacTiles,(width-room-paging)/(minIcon+15)));
        // If a real physical/native cap requires paging, keep all actions reachable.
        int effective=Math.Clamp((width-room-paging)/usable-15,minIcon,icon);
        return new(effective,usable,false);
    }
}
