namespace GlassKit.ControlCenter;
sealed partial class Center{
    // Pure fake reads. No Windows radio, device list, timer, settings or window.
    internal static async Task ReviewBluetoothRefresh(Action<bool,string> check){
        var calls=new List<(CancellationToken Token,TaskCompletionSource<BluetoothRead> Completion)>();
        var arrivals=Enumerable.Range(0,8).Select(_=>new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        Task<BluetoothRead> Provider(CancellationToken token){
            var s=new TaskCompletionSource<BluetoothRead>(TaskCreationOptions.RunContinuationsAsynchronously);
            int i=calls.Count;calls.Add((token,s));arrivals[i].SetResult(true);return s.Task;
        }
        int changes=0;var state=new BluetoothRefreshSession(Provider,()=>changes++);
        static BluetoothRead Snapshot(bool connected,byte? battery)=>new([new BluetoothRow("Test device",connected,battery)],false,false);
        await state.Refresh();check(calls.Count==0,"hidden periodic/manual requests do not enumerate");
        var first=state.SetVisible(true);
        check(calls.Count==1&&state.Loading,"opening creates exactly one read");
        await state.Refresh();await state.Refresh(true);
        check(calls.Count==1,"visible timer/manual requests coalesce while one read is pending");
        var battery=Snapshot(true,65);calls[0].Completion.SetResult(battery);await first;
        check(!state.Loading&&state.Current.Rows.Single().Battery==65,"actual reported charge appears");
        var same=state.Refresh();var before=changes;calls[1].Completion.SetResult(Snapshot(true,65));await same;
        check(changes==before,"same periodic rows do not request visual rebuild");
        var disconnect=state.Refresh();calls[2].Completion.SetResult(Snapshot(false,null));await disconnect;
        check(state.Current.Rows.Single() is {Connected:false,Battery:null},"disconnected snapshot removes old battery");
        var old=state.Refresh();await state.SetVisible(false);
        check(calls[3].Token.IsCancellationRequested&&state.Current.Rows.Length==0&&!state.Loading,"hide cancels and clears current snapshot");
        var reopen=state.SetVisible(true);await reopen;
        check(calls.Count==4,"reopening waits for stale provider to drain without parallel enumeration");
        calls[3].Completion.SetResult(Snapshot(true,99));
        await arrivals[4].Task.WaitAsync(TimeSpan.FromSeconds(2));
        check(calls.Count==5&&state.Current.Rows.Length==0,"late hidden result cannot repaint and starts only the queued new read");
        calls[4].Completion.SetResult(Snapshot(true,21));await old;
        check(state.Current.Rows.Single().Battery==21,"reopened visible generation owns results");
        var pending=state.Refresh();await state.Invalidate();
        check(calls[5].Token.IsCancellationRequested&&state.Current.Rows.Length==0,"radio change clears stale displayed charge immediately");
        calls[5].Completion.SetResult(Snapshot(true,91));
        await arrivals[6].Task.WaitAsync(TimeSpan.FromSeconds(2));
        check(calls.Count==7&&state.Current.Rows.Length==0,"cancelled radio generation cannot publish");
        calls[6].Completion.SetException(new IOException("fixture read denied"));await pending;
        check(state.Current.Unavailable&&state.Current.Rows.Length==0&&!state.Loading,"provider failure does not retain prior charge");
        await state.SetVisible(false);before=changes;
        for(int i=0;i<50;i++)await state.Refresh();
        check(calls.Count==7&&changes==before,"hidden refresh loop has no reads or visual callbacks");
    }
}
