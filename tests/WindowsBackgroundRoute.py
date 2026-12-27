"""Source-route checks for Windows pinned background-only app click.
This is not a GUI/OS or compilation test.
"""
from pathlib import Path
import re, unittest
ROOT=Path(__file__).resolve().parents[1]
def activate():
    s=(ROOT/'src/GlassKit.Dock/Dock.cs').read_text('utf-8-sig')
    a=s.index('    protected override void Activate(int id)')
    z=s.index('    void ConfirmHover()',a)
    return s[a:z]
def no_window_route():
    s=activate()
    a=s.index('        if(t.Windows.Length==1){FinishTaskClick')
    return s[a:]
class WindowsBackgroundRoute(unittest.TestCase):
    def test_windows_normal_click_uses_launch_without_background_detection(self):
        r=no_window_route()
        self.assertRegex(r,r'if\(mode\.EffectiveMac\s*&&\s*RunningWithoutWindow\(t\.App\)\)\{Open\(i,true\);return;\}')
        self.assertEqual(r.count('RunningWithoutWindow('),1)
    def test_mac_context_provided_not_removed(self):
        r=no_window_route()
        self.assertEqual(r.count('Open(i,true);return;'),1)
        self.assertEqual(r.count('Launch(t.App);'),1)
    def test_no_window_route_preserves_throttle_and_safe_launch_order(self):
        r=no_window_route();steps=['FinishTaskClick(t.App.Key,t.Windows[0],gesture,mode)','launching.GetValueOrDefault(t.App.Key)>now','RunningWithoutWindow(t.App)','launching[t.App.Key]=now+2000','Launch(t.App);']
        self.assertEqual(len(set(steps)),5)
        self.assertEqual(sorted(r.index(x) for x in steps),[r.index(x) for x in steps])
        self.assertNotRegex(r,r'Process\.Start|Kill\(|SetForegroundWindow|OpenProcess')
    def test_repeat_and_group_routing_still_precede_zero_window_branch(self):
        s=activate()
        steps=['if(repeat){RepeatLaunch(t);return;}','if(t.Windows.Length==0||rescan.IsEnabled)','if(t.Windows.Length>1)','if(t.Windows.Length==1){FinishTaskClick','Launch(t.App);']
        self.assertEqual(sorted(s.index(x) for x in steps),[s.index(x) for x in steps])
if __name__=='__main__':unittest.main(verbosity=2)
