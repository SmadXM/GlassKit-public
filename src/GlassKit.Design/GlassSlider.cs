using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation.Peers;

namespace GlassKit.Design;

public sealed class GlassSlider : RangeBase
{
    public GlassSlider()
    {
        Height = 32;
        MinWidth = 64;
        Maximum = 100;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }

    public bool Capsule { get; set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new RangeBaseAutomationPeer(this);
    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double y = ActualHeight / 2, w = Math.Max(0, ActualWidth - 18);
        double x = w * (Value - Minimum) / Math.Max(.001, Maximum - Minimum);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.PushOpacity(IsEnabled ? 1 : .45);
        if(Capsule){
            var bounds=new Rect(1,y-12,Math.Max(1,ActualWidth-2),24);
            var clip=new RectangleGeometry(bounds,12,12);
            dc.DrawGeometry(Background,null,clip);
            dc.PushClip(clip);
            double fill=bounds.Width*Math.Clamp((Value-Minimum)/Math.Max(.001,Maximum-Minimum),0,1);
            if(fill>0)dc.DrawRectangle(Foreground,null,new Rect(bounds.X,bounds.Y,fill,bounds.Height));
            dc.Pop();
            if(IsMouseOver||IsMouseCaptured||IsKeyboardFocused){
                var edge=IsKeyboardFocused?Foreground:Background;
                dc.DrawRoundedRectangle(null,new Pen(edge,IsKeyboardFocused?2:1),bounds,12,12);
            }
            if(IsKeyboardFocused)dc.DrawRoundedRectangle(null,new Pen(Foreground,1),new Rect(0,y-15,ActualWidth,30),15,15);
            dc.Pop();return;
        }
        dc.DrawRoundedRectangle(Background, null, new Rect(7, y-2.5, w+4, 5), 2.5, 2.5);
        dc.DrawRoundedRectangle(Foreground, null, new Rect(7, y-2.5, x+4, 5), 2.5, 2.5);
        var center = new Point(x+9,y);
        double r = IsMouseCaptured ? 6 : IsMouseOver ? 8 : 7;
        if (IsMouseOver || IsMouseCaptured)
        {
            dc.PushOpacity(IsMouseCaptured ? .38 : .20);
            dc.DrawEllipse(Foreground,null,center,IsMouseCaptured ? 14 : 12,IsMouseCaptured ? 14 : 12);
            dc.Pop();
        }
        dc.DrawEllipse(SystemParameters.HighContrast?SystemColors.HighlightBrush:Foreground,null,center,r,r);
        dc.DrawEllipse(SystemParameters.HighContrast?SystemColors.HighlightTextBrush:Brushes.White,null,center,r*.37,r*.37);
        if (IsKeyboardFocused)
            dc.DrawRoundedRectangle(null, new Pen(Foreground, 1.5), new Rect(1,1,ActualWidth-2,ActualHeight-2), 8, 8);
        dc.Pop();
    }

    private void Seek(MouseEventArgs e) => Value = Math.Round(Minimum + (Maximum-Minimum) *
        Math.Clamp(Capsule?(e.GetPosition(this).X-1)/Math.Max(1,ActualWidth-2):(e.GetPosition(this).X-9)/Math.Max(1,ActualWidth-18), 0, 1));
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus(); CaptureMouse(); Seek(e); InvalidateVisual(); e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Seek(e); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); InvalidateVisual(); }
    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnMouseWheel(MouseWheelEventArgs e) { Value += Math.Sign(e.Delta)*2; e.Handled = true; }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        double? next = e.Key switch {
            Key.Up or Key.Right => Value + 1, Key.Left or Key.Down => Value - 1,
            Key.Home => Minimum, Key.End => Maximum, Key.PageUp => Value + 10, Key.PageDown => Value - 10, _ => null
        };
        if (next.HasValue) { Value = Math.Clamp(next.Value, Minimum, Maximum); e.Handled = true; }
    }
}
