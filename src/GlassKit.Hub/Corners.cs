using System.Windows;

namespace GlassKit.Hub;
sealed partial class Hub
{
    internal FrameworkElement CornersCard(CornerPlan initial,Action<CornerPlan> save)=>Box(CornersSettings(initial,save),16);
    FrameworkElement CornersSettings(CornerPlan initial,Action<CornerPlan> save){
        var value=initial.Checked();
        void Send(CornerPlan next){value=next;save(next);}
        string[] actions=["Нет","Glass Launcher","Пункт управления","Уведомления и виджеты","Представление задач Windows","Рабочий стол","Glass Capture · Ножницы Windows"];
        string[] modifiers=["Нет","Shift","Ctrl","Alt"];
        int[] delays=[400,500,600];
        var panel=Stack(
            T("Glass Corners",18,kit.Text,600),Gap(3),
            T("Горячие углы · основной монитор",12,kit.Secondary),Gap(10),
            Toggle("Включить горячие углы",value.Enabled,b=>Send(value with{Enabled=b})),Gap(8),
            Row((0,T("Задержка",13)),(140,kit.GlassDropdown(delays.Select(x=>$"{x} мс").ToArray(),Array.IndexOf(delays,value.DwellMs),n=>Send(value with{DwellMs=delays[n]})))),Gap(8));
        foreach(var (where,title) in new[]{
            (CornerLocation.TopLeft,"Сверху слева"),(CornerLocation.TopRight,"Сверху справа"),
            (CornerLocation.BottomLeft,"Снизу слева"),(CornerLocation.BottomRight,"Снизу справа")}){
            Button action=null!,modifier=null!;
            void ActionName(int index)=>System.Windows.Automation.AutomationProperties.SetName(action,$"Действие · {title} · {actions[index]}");
            void ModifierName(int index)=>System.Windows.Automation.AutomationProperties.SetName(modifier,$"Клавиша · {title} · {modifiers[index]}");
            action=kit.GlassDropdown(actions,(int)value.At(where).Action,n=>{Send(value.With(where,value.At(where) with{Action=(CornerAction)n}));ActionName(n);});
            modifier=kit.GlassDropdown(modifiers,(int)value.At(where).Modifier,n=>{Send(value.With(where,value.At(where) with{Modifier=(CornerModifier)n}));ModifierName(n);});
            ActionName((int)value.At(where).Action);ModifierName((int)value.At(where).Modifier);
            action.ToolTip=kit.Tip("Действие · "+title);modifier.ToolTip=kit.Tip("Удерживаемая клавиша · "+title);
            panel.Children.Add(Row((0,T(title,13)),(218,action),(8,Gap(1)),(88,modifier)));
            panel.Children.Add(Gap(6));
        }
        var note=T("Один запуск до ухода курсора. Для системных сочетаний и уведомлений удерживайте выбранную клавишу и отпустите её после задержки, не покидая угол. Игры, защищённый экран и открытые панели не перекрываются.",12,kit.Secondary);
        note.TextWrapping=TextWrapping.Wrap;panel.Children.Add(Gap(4));panel.Children.Add(note);
        return panel;
    }
}
