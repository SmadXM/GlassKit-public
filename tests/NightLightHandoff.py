from pathlib import Path
src=Path('src/GlassKit.ControlCenter')
s=(src/'View.cs').read_text('utf-8-sig')
assert 'night"=>Quick("Ночной свет","\\uE706","nightlight")' in s
assert 'path=="nightlight"' in s and 'Параметры Windows' in s and 'Не переключает ночной свет' in s
assert 'SystemPage(path)' in s
assert not any(x in s for x in ('Registry.SetValue','SendInput(','SetNightLight(','CloudStore'))
print('PASS: Night Light remains explicit supported Settings handoff, not a fake switch')
