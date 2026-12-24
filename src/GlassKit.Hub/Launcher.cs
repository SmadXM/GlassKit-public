using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GlassKit.Hub;

sealed partial class Hub
{
    [DllImport("user32")] static extern bool RegisterHotKey(nint window,int id,uint modifiers,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint window,int id);
    FrameworkElement LauncherPage(){
        var o=LauncherOptions.Load(SharedLook.Root);
        var status=T("",13,kit.Secondary);
        void Check(){
            if(!o.Enabled){status.Text="Кнопка Dock открывает Windows Search.";return;}
            if(o.Modifiers==0){status.Text="Доступно открытие через Dock.";return;}
            if(!EventWaitHandle.TryOpenExisting(LauncherOptions.Conflict,out var conflict)){
                status.Text="Для глобальной комбинации запустите обновлённый Dock.";return;
            }
            using(conflict){
                bool busy=conflict.WaitOne(0);
                status.Text=busy?"Сочетание занято. Выберите другое.":"Нажмите на сочетание и задайте новое с Ctrl или Alt.";
                status.Foreground=busy?kit.Warning:kit.Secondary;
            }
        }
        Check();
        async void Save(LauncherOptions next){
            if(next.Enabled&&next.Modifiers!=0&&(!o.Enabled||next.Shortcut!=o.Shortcut)){
                var h=new WindowInteropHelper(this).Handle;
                if(!RegisterHotKey(h,185,(uint)next.Modifiers,(uint)next.Key)){
                    status.Foreground=kit.Warning;status.Text="Сочетание занято. Изменения не применены.";return;
                }
                UnregisterHotKey(h,185);
            }
            try{
                next.Save(SharedLook.Root);
                CenterLink.Signal(LauncherOptions.Change);
                RenderPage();
                await Task.Delay(260);
                if(!closed&&page==11&&next.Shortcut==LauncherOptions.Load(SharedLook.Root).Shortcut&&
                    EventWaitHandle.TryOpenExisting(LauncherOptions.Conflict,out var signal)){
                    using(signal)if(signal.WaitOne(0))RenderPage();
                }
            }catch(Exception){MessageBox.Show(this,"Не удалось сохранить параметры поиска.");}
        }
        var capture=kit.Button(o.Shortcut,null);
        capture.Click+=(_,_)=>{capture.Focus();capture.Content=T("Введите сочетание",13,kit.Accent);};
        capture.PreviewKeyDown+=(_,e)=>{
            var key=e.Key==System.Windows.Input.Key.System?e.SystemKey:e.Key;
            if(key==System.Windows.Input.Key.Tab)return;
            e.Handled=true;
            if(key==System.Windows.Input.Key.Escape){RenderPage();return;}
            int code=KeyInterop.VirtualKeyFromKey(key);
            int mods=(int)Keyboard.Modifiers;
            if((mods&3)!=0&&mods<=7&&code is 32 or >=65 and <=90 or >=48 and <=57)
                Save(o with{Modifiers=mods,Key=code});
            else status.Text="Ctrl или Alt + буква, цифра или пробел. Esc — отмена.";
        };
        var first=Stack(Toggle("Glass Launcher",o.Enabled,v=>Save(o with{Enabled=v})),Gap(10),
            Row((0,T("Горячая клавиша")),(186,capture),(6,Gap(1)),(90,kit.Button("Убрать",()=>Save(o with{Modifiers=0})))),
            Gap(6),status);
        Grid Choice(string title,string[] values,int current,Action<int> change){
            var buttons=values.Select((label,i)=>(0d,(UIElement)kit.Button(label,()=>change(i),i==current?"Primary":"Ghost",32))).ToArray();
            return Row((146,T(title)),(0,Row(buttons)));
        }
        int[] widths=[620,664,700],limits=[6,12,18,24];
        var appearance=Stack(Choice("Ширина",widths.Select(x=>x.ToString()).ToArray(),Array.IndexOf(widths,o.Width),i=>Save(o with{Width=widths[i]})),
            Gap(7),Choice("Результаты",limits.Select(x=>x.ToString()).ToArray(),Array.IndexOf(limits,o.Limit),i=>Save(o with{Limit=limits[i]})),
            Gap(7),Choice("Поиск в сети",LauncherOptions.Engines,o.Engine,i=>Save(o with{Engine=i})));
        string[] labels=["Приложения","Окна","Файлы и папки","Параметры Windows","GlassKit","Калькулятор","Действия Windows","Команды >","Адреса и web"];
        var grid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        for(int i=0;i<labels.Length;i++){
            string key=LauncherOptions.Sources[i];
            var toggle=Toggle(labels[i],o.Has(key),v=>Save(o with{Hidden=v?o.Hidden.Except([key]).ToArray():o.Hidden.Append(key).ToArray()}));
            toggle.Margin=new(0,3,14,3);grid.Children.Add(toggle);
        }
        var log=Row((0,Toggle("История запусков",o.History,v=>Save(o with{History=v}))),(12,Gap(1)),
            (144,kit.Button("Очистить",()=>{
                try{File.Delete(LauncherOptions.Log(SharedLook.Root));CenterLink.Signal(LauncherOptions.Change);status.Text="История очищена.";}
                catch(Exception){MessageBox.Show(this,"Не удалось удалить историю.");}
            })));
        return Stack(Box(first,15),Gap(12),Box(appearance,15),Gap(15),T("Источники поиска",16,null,600),Gap(8),Box(grid,14),
            Gap(12),Box(log,14),Gap(12),Row((0,kit.Button("Тема и анимации",()=>Navigate(2))),(10,Gap(1)),(0,kit.Button("По умолчанию",()=>Save(new())))));
    }
}
