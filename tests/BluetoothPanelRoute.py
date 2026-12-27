from pathlib import Path
w=Path('src')
def read(p): return (w/p).read_text('utf-8-sig')
dock=read('GlassKit.Dock/MacShell.cs')
center=read('GlassKit.ControlCenter/Center.cs')
ui=read('GlassKit.ControlCenter/Devices.cs')
assert 'case 21:ShellKeys.Settings("bluetooth")' not in dock,'native Settings still handles primary Bluetooth click'
assert 'CenterLink.OpenBluetooth()' in dock and '--bluetooth' in center
assert 'BluetoothList' in ui
assert 'Entry("\\uE702",d.Name,()=>SystemPage("bluetooth")' not in ui
provider=read('GlassKit.ControlCenter/BluetoothInventory.cs')
assert 'System.Devices.BatteryLife' in provider and 'System.Devices.Aep.IsConnected' in provider
assert 'GetDeviceSelectorFromPairingState(true)' in provider and 'DeviceInformationKind.AssociationEndpoint' in provider
assert 'Gatt' not in provider and '.PairAsync' not in provider and 'SetStateAsync' not in provider
print('PASS: top route, local rows, read-only paired BT classic+BLE inventory, no radio/connection/pairing writes')