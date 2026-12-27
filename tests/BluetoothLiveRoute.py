"""Source-level guard: no hardware, settings, app, or clipboard interaction."""
from pathlib import Path
src=Path('src/GlassKit.ControlCenter')
read=lambda p:(src/p).read_text('utf-8-sig')
assert (src/'BluetoothRefreshSession.cs').is_file(), 'missing actual visible lifecycle'
c=read('Center.cs');d=read('Devices.cs');r=read('BluetoothRefreshSession.cs');b=read('BluetoothInventory.cs')
assert 'BluetoothRefreshSession' in d and 'SyncBluetoothVisibility' in c and 'StartDevices' in c and 'StopDevices' in c
assert 'TimeSpan.FromSeconds(8)' in d and 'pairedTimer.Stop()' in d
assert '!inWidgets' in d and '!inNotifications' in d and 'page=="bt"' in d and 'options.Has("bluetooth")' in d
assert 'pairedTimer.IsEnabled' in d and 'IsVisible' in d
assert 'CancellationTokenSource' in r and 'generation' in r and '.Cancel()' in r and 'SequenceEqual' in r
assert "Task.Run(()=>BluetoothInventory.Read" in d
assert 'SystemPage("bluetooth")' in d and 'Radio.RequestAccessAsync()' in d
assert 'System.Devices.BatteryLife' in b and 'value is byte p&&p<=100' in b
assert not any(x in (r+d+b) for x in ('PairAsync(', 'UnpairAsync(', 'FromIdAsync(d.Id', 'GattCharacteristic'))
print('PASS: visible-only timer, cancellation and generation, no pairing, guessed charge or native Settings route removal')
