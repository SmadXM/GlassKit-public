"""Source integration gates for native middle-button callback and independent Dock gesture.
Does not claim C++/C# compilation or physical testing.
"""
from pathlib import Path
import unittest,re
R=Path(__file__).resolve().parents[1]
def read(n):return (R/n).read_text('utf-8-sig')
class WindowsMiddleClickRoute(unittest.TestCase):
    def test_native_dispatch_dock_only(self):
        p=read('src/GlassKit.Rendering.Native/Panel.cpp')
        self.assertTrue('(kind==1&&(m==WM_MBUTTONDOWN||m==WM_MBUTTONUP))' in p,'Dock native callback does not forward middle input')
        self.assertNotIn('case WM_MBUTTONDOWN:',p)
    def test_production_no_button_down_launch_and_release_uses_existing_validated_path(self):
        s=read('src/GlassKit.Dock/Dock.cs')
        self.assertTrue('        if(m is 0x207 or 0x208)' in s,'Dock managed pointer does not handle middle input')
        a=s.index('        if(m is 0x207 or 0x208)')
        z=s.index('        // Observe the real foreground',a)
        p=s[a:z]
        self.assertIn('if(m==0x207)',p)
        self.assertEqual(p.count('RepeatLaunch('),1)
        self.assertLess(p.index('middleTask.Begin('),p.index('middleTask.Release('))
        self.assertLess(p.index('middleTask.Release('),p.index('RepeatLaunch('))
        self.assertIn('!mode.EffectiveMac',p)
        self.assertIn('middleTask.Cancel()',s[s.index('    void Hide()'):s.index('    long outside;')])
    def test_refresh_cancels_stale_geometry_capture(self):
        s=read('src/GlassKit.Dock/Dock.cs')
        r=s[s.index('    void Refresh(){'):s.index('    void Hide(){')]
        self.assertIn('if(previous!=monitor)middleTask.Cancel();',r)
        self.assertIn('if(!EffectiveShellMode.AllowsTileInput(Utilities)){\n            middleTask.Cancel();',r)
        self.assertIn('if(changed)middleTask.Cancel();',r)
    def test_no_conflict_with_left_modifier_or_native_hooks(self):
        s=read('src/GlassKit.Dock/Dock.cs')
        self.assertIn('bool RepeatModifier(int mouseFlags)=>(mouseFlags&0x0c)==0x04',s)
        self.assertIn('bool CycleModifier(int mouseFlags)=>(mouseFlags&0x0c)==0x08',s)
        self.assertNotIn('SetWindowsHookEx',s)
if __name__=='__main__':unittest.main(verbosity=2)
