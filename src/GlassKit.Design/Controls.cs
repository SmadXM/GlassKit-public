using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shapes;

namespace GlassKit.Design;

public partial class Kit
{
    public TextBlock Label(string value, double size = Tokens.Body, Brush? color = null, int weight = 400)
    {
        var t = new TextBlock { Text = value, FontSize = size, FontFamily = Font, Foreground = color ?? Text,
            FontWeight = FontWeight.FromOpenTypeWeight(weight), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    public static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    public static Border Gap(int n) => new() { Height = n };
    public static Grid Row(params (double width, UIElement child)[] parts)
    {
        var g = new Grid();
        foreach (var (w, c) in parts)
        {
            Grid.SetColumn(c, g.ColumnDefinitions.Count);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) :
                w < 0 ? GridLength.Auto : new GridLength(w) });
            g.Children.Add(c);
        }
        return g;
    }

    public ScrollViewer ScrollChrome(ScrollViewer viewer)
    {
        if(Contrast){viewer.Resources.Remove(typeof(ScrollBar));viewer.Resources.Remove("GlassScrollInk");}
        else {
            viewer.Resources["GlassScrollInk"]=Muted;
            viewer.Resources[typeof(ScrollBar)]=(Style)Application.Current.FindResource("GlassScroll");
        }
        return viewer;
    }

    public ToolTip Tip(string s) => new() { Content = s, Foreground = Text, Background = Raised,
        BorderBrush = Edge, FontFamily = Font, FontSize = Tokens.Caption, Placement = PlacementMode.Top };

    public Button Button(string title, Action? action = null, string kind = "Secondary", double height = Tokens.Standard,
        UIElement? child = null)
    {
        bool primary = kind == "Primary";
        Brush fg = kind == "Danger" ? Error : Text;
        if(primary && Contrast)fg=SystemColors.HighlightTextBrush;
        else if (primary && Accent is SolidColorBrush brush)
        {
            var c = brush.Color;
            fg = c.R*.299 + c.G*.587 + c.B*.114 > 148 ? Ink("101820") : Brushes.White;
        }
        var button = new Button { Style = (Style)Application.Current.FindResource("GlassButton"),
            Height = height, Foreground = fg, Background = primary ? Accent :
                kind is "Ghost" or "Icon" ? Brushes.Transparent : CardFill,
            BorderBrush = !Contrast || kind is "Ghost" or "Icon" || primary ? Brushes.Transparent : Edge,
            Padding = new Thickness(kind == "Icon" ? 0 : 8,0,kind == "Icon" ? 0 : 8,0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = child ?? Label(title,Tokens.Control,fg,500), Cursor = Cursors.Hand };
        AutomationProperties.SetName(button,title);
        if (action != null) button.Click += (_,_) => action();
        if (Motion)
        {
            void Wash(double opacity, int duration)
            {
                if (button.Template.FindName("wash",button) is Border b)
                    b.BeginAnimation(UIElement.OpacityProperty, Curve(b.Opacity,opacity,duration));
            }
            button.MouseEnter += (_,_) => Wash(.09,Tokens.Hover);
            button.MouseLeave += (_,_) => Wash(0,Tokens.Hover);
            button.PreviewMouseDown += (_,_) => Wash(.18,Tokens.Press);
            button.PreviewMouseUp += (_,_) => Wash(.09,80);
        }
        return button;
    }

    public Button GlassIconButton(string icon, string title, Action? action = null, int size = Tokens.Icon)
    {
        var button = Button(title,action,"Icon",32,Icon(icon,size));
        button.Width = 32;
        button.ToolTip = Tip(title);
        return button;
    }

    public (string On,string Off) ToggleLabels { get; init; } = ("On","Off");
    public Button GlassToggle(string name, bool on, Action<bool>? change = null)
    {
        var shift = new TranslateTransform(on ? 16 : 0,0);
        var dot = new Ellipse { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransform = shift, Fill = Brushes.White };
        var pill = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10),
            Padding = new Thickness(3), Child = dot };
        var button = Button(name, null, "Icon",32,pill);
        void Paint()
        {
            pill.Background = on ? Accent : Track;
            dot.Fill = on && Dark && !Contrast ? Ink("28242C") : Contrast ? (on ? SystemColors.HighlightTextBrush : SystemColors.WindowBrush) : Brushes.White;
            AutomationProperties.SetName(button,name + " " + (on ? ToggleLabels.On : ToggleLabels.Off));
        }
        Paint();
        button.Click += (_,_) => { on = !on; Tween(shift,TranslateTransform.XProperty,on ? 16 : 0,Tokens.Toggle); Paint(); change?.Invoke(on); };
        return button;
    }

    public GlassSlider Slider(string name, double value, Action<double> change)
    {
        var s = new GlassSlider { Foreground = Accent, Background = Track, Value = value };
        AutomationProperties.SetName(s,name);
        s.ValueChanged += (_,_) => change(s.Value);
        return s;
    }

    public Border GlassCard(UIElement child, int padding = 12) => new() { Background = CardFill, BorderBrush=Contrast?Edge:null, BorderThickness=new Thickness(Contrast?1:0),
        CornerRadius = new CornerRadius(Tokens.MenuRadius), Padding = new Thickness(padding), Child = child };

    public Border GlassNotification(string message, bool error = false)
    {
        var card = GlassCard(Row((32,Icon(error ? "alert" : "check",18,error ? Error : Success)),(0,Label(message,13))));
        if (Motion) card.Loaded += (_,_) => card.BeginAnimation(UIElement.OpacityProperty,Curve(0,1,Tokens.Notice));
        return card;
    }

    public Button GlassNavigation(string title, string icon, bool selected, Action go)
    {
        var item = Button(title,go,"Ghost",38,Row((30,Icon(icon,18,selected ? Accent : Secondary)),
            (0,Label(title,14,selected ? Text : Secondary,selected ? 600 : 400)),
            (12,Label(selected ? "•" : "",18,Accent))));
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        if (selected) item.Background = Selection;
        return item;
    }

    public Popup GlassPopup(FrameworkElement anchor, FrameworkElement child, bool above = false)
    {
        var translate = new TranslateTransform();
        var scale = new ScaleTransform();
        var panel = new Border { Background = Raised, CornerRadius = new CornerRadius(Tokens.MenuRadius), BorderBrush = Rim,
            BorderThickness = new Thickness(1), Padding = new Thickness(4), Child = child,
            RenderTransformOrigin = new Point(.5,.5), RenderTransform = new TransformGroup { Children = { scale,translate } } };
        var popup = new Popup { PlacementTarget = anchor, Placement = PlacementMode.Custom,
            CustomPopupPlacementCallback = (s,t,_) => Positions(anchor,s,t,above), AllowsTransparency = true, StaysOpen = false, Child = panel };
        KeyboardNavigation.SetTabNavigation(panel,KeyboardNavigationMode.Cycle);
        int revision = 0;
        async void Close()
        {
            int stamp = ++revision;
            if (Motion)
            {
                panel.BeginAnimation(UIElement.OpacityProperty,Curve(panel.Opacity,0,Tokens.Close,true));
                Tween(translate,TranslateTransform.YProperty,above ? 4 : -4,Tokens.Close,true);
                await System.Threading.Tasks.Task.Delay(Tokens.Close-5);
            }
            if (stamp == revision) popup.IsOpen = false;
        }
        panel.PreviewKeyDown += (_,e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            if (e.Key is Key.Up or Key.Down && Keyboard.FocusedElement is UIElement item)
            {
                item.MoveFocus(new TraversalRequest(e.Key == Key.Up ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
                e.Handled = true;
            }
        };
        popup.Opened += (_,_) =>
        {
            revision++;
            panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            if (!Motion) return;
            scale.ScaleX = scale.ScaleY = .98;
            translate.Y = above ? 5 : -5;
            Tween(scale,ScaleTransform.ScaleXProperty,1,Tokens.Open);
            Tween(scale,ScaleTransform.ScaleYProperty,1,Tokens.Open);
            Tween(translate,TranslateTransform.YProperty,0,Tokens.Open);
            panel.BeginAnimation(UIElement.OpacityProperty,Curve(0,1,Tokens.Open));
        };
        popup.Closed += (_,_) => { revision++; if (anchor.IsVisible) anchor.Focus(); };
        anchor.Unloaded += (_,_) => popup.IsOpen = false;
        return popup;
    }

    public Popup GlassContextMenu(FrameworkElement anchor, string[] items, int selected, Action<int> select, double width)
    {
        var list = new StackPanel();
        var scroll = new ScrollViewer { Width = width-10, MaxHeight = 250, Content = list,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        var popup = GlassPopup(anchor,scroll);
        foreach (var i in Enumerable.Range(0,items.Length))
        {
            var item = Button(items[i],() => { popup.IsOpen = false; select(i); },"Ghost",34,
                Row((0,Label(items[i],13)),(22,i == selected ? Icon("check",16,Accent) : Gap(0))));
            item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            if (i == selected)item.Background=Selection;
            item.ToolTip = Tip(items[i]);
            list.Children.Add(item);
        }
        return popup;
    }

    public Button GlassDropdown(string[] items, int index, Action<int> select, string? icon = null, int height = Tokens.Selector)
    {
        var title = Label(items[index],13,Text,500);
        var face = Row((icon == null ? 4 : 30,icon == null ? Gap(0) : Icon(icon,18)),(0,title),(22,Icon("down",16,Secondary)));
        var b = Button(items[index],null,"Secondary",height,face);
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.ToolTip = Tip(items[index]);
        b.Click += (_,_) => GlassContextMenu(b,items,index,i =>
        {
            index = i; title.Text = items[i]; b.ToolTip = Tip(items[i]);
            AutomationProperties.SetName(b,items[i]); select(i);
        },Math.Max(b.ActualWidth,160)).IsOpen = true;
        return b;
    }
}
