using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;

namespace GlassKit.Drop;

// Separate per-pixel-alpha HWND so only four visible DIP are drawn; the other
// eight have alpha=1 for a usable, visually transparent drop/hover target.
internal sealed class EdgeLineWindow:Window
{
    internal EdgeLineWindow(){
        Title="Glass Drop · Край";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;Background=Brushes.Transparent;ShowInTaskbar=false;Topmost=true;ShowActivated=false;
        WindowStartupLocation=WindowStartupLocation.Manual;Width=EdgeTransition.CompactWidth;Height=EdgeTransition.CompactHeight;
        UseLayoutRounding=true;AllowDrop=true;
    }
    internal static Button View(Brush ink,Action open,int count){
        var hit=new Grid{Background=new SolidColorBrush(Color.FromArgb(1,0,0,0))};
        hit.Children.Add(new Border{Width=EdgeTransition.LineWidth,HorizontalAlignment=HorizontalAlignment.Right,
            CornerRadius=new(2),Background=ink,Opacity=.78});
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Stretch);
        var button=new Button{Content=hit,Template=new ControlTemplate(typeof(Button)){VisualTree=presenter},Padding=new(0),
            FocusVisualStyle=null,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        AutomationProperties.SetName(button,"Открыть компактную полку");
        AutomationProperties.SetHelpText(button,$"Glass Drop. Ссылки: {count}. Наведение или Enter раскрывают список.");
        button.Click+=(_,_)=>open();return button;
    }
    internal void Position(Rect work){
        var h=new WindowInteropHelper(this).EnsureHandle();double scale=EdgeMonitor.Scale(h);
        var rect=EdgeGeometry.Place(work,scale,false);if(rect.IsEmpty)return;
        Width=rect.Width/scale;Height=rect.Height/scale;EdgeMonitor.Position(h,rect);
    }
}
