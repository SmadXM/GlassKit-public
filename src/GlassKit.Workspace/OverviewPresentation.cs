using GlassKit.Design;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GlassKit.Workspace;

/// <summary>Overview's actual production WPF control tree, independent of HWNDs or the thumbnail provider.</summary>
internal static class OverviewPresentation
{
    internal sealed record Frame(Grid Root,UniformGrid Grid,ScrollViewer Scroll,TextBlock Status,TextBlock Count,CheckBox Previews);
    internal sealed record CardFace(Button Button,Border Preview,ContentControl LargeIcon,ContentControl SmallIcon);

    internal static Frame Build(Kit kit,Action refresh,Action close)
    {
        var root=new Grid{Margin=new Thickness(22,16,22,14),MaxWidth=OverviewPolicy.MaxContentDip};
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var heading=Kit.Stack(kit.Label("Glass Overview",12,kit.Secondary,550),
            Kit.Gap(3),kit.Label("Открытые окна",27,kit.Text,600));
        var count=kit.Label("",12,kit.Secondary);heading.Children.Add(Kit.Gap(4));heading.Children.Add(count);
        var previews=new CheckBox{Content="Превью",IsChecked=true,Foreground=kit.Text,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,10,0)};
        AutomationProperties.SetName(previews,"Показывать предпросмотр окон в обзоре");
        var refreshButton=kit.Button("Обновить",refresh,"Secondary",36);
        var closeButton=kit.Button("Закрыть",close,"Ghost",36,kit.Icon("close",16,kit.Text));
        var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        actions.Children.Add(previews);actions.Children.Add(refreshButton);actions.Children.Add(closeButton);
        var header=Kit.Row((0,heading),(-1,actions));header.Margin=new Thickness(0,0,0,12);
        root.Children.Add(header);

        var grid=new UniformGrid{Columns=1,VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Center};
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false,Content=grid};
        var frame=new Border{Child=scroll,Background=kit.ContentPlate,CornerRadius=new CornerRadius(14),Padding=new Thickness(8)};
        Grid.SetRow(frame,1);root.Children.Add(frame);
        var status=kit.Label("Выберите окно или используйте стрелки и Enter. Esc закрывает обзор.",12,kit.Secondary);
        status.TextWrapping=TextWrapping.Wrap;status.Margin=new Thickness(0,10,0,0);Grid.SetRow(status,2);root.Children.Add(status);
        return new(root,grid,scroll,status,count,previews);
    }

    internal static CardFace Card(Kit kit,string appName,string captionText,bool minimized)
    {
        var large=IconHost(kit,appName,42);var small=IconHost(kit,appName,20);
        var fallback=Kit.Stack(large,Kit.Gap(6),
            kit.Label(minimized?"Свёрнуто":"Окно приложения",12,kit.Secondary));
        fallback.HorizontalAlignment=HorizontalAlignment.Center;fallback.VerticalAlignment=VerticalAlignment.Center;
        var preview=new Border{Child=fallback,Background=kit.Inset,CornerRadius=new CornerRadius(9),Height=138,
            Margin=new Thickness(3,3,3,4),ClipToBounds=true,IsHitTestVisible=false};
        var app=kit.Label(Path.GetFileNameWithoutExtension(appName),12,kit.Secondary,550);
        app.TextTrimming=TextTrimming.CharacterEllipsis;
        var caption=kit.Label(captionText,14,kit.Text,550);
        caption.TextTrimming=TextTrimming.CharacterEllipsis;caption.MaxHeight=36;
        var appRow=Kit.Row((22,small),(5,Kit.Gap(1)),(0,app));
        var content=Kit.Stack(preview,Kit.Gap(5),appRow,caption);
        content.IsHitTestVisible=false;
        var button=kit.Button($"{appName}: {captionText}",null,"Secondary",207,content);
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Padding=new Thickness(10,4,10,4);
        button.Margin=new Thickness(6);button.BorderBrush=kit.Edge;
        button.ToolTip=kit.Tip(captionText);
        button.GotKeyboardFocus+=(_,_)=>{button.BorderBrush=kit.Accent;button.BringIntoView();};
        button.LostKeyboardFocus+=(_,_)=>button.BorderBrush=kit.Edge;
        return new(button,preview,large,small);
    }
    static ContentControl IconHost(Kit kit,string appName,double size)
    {
        var mark=kit.Label(OverviewPolicy.Monogram(appName),size*.42,kit.Secondary,650);
        mark.HorizontalAlignment=HorizontalAlignment.Center;mark.VerticalAlignment=VerticalAlignment.Center;
        mark.TextAlignment=TextAlignment.Center;
        var badge=new Border{Child=mark,CornerRadius=new CornerRadius(size*.26),Background=kit.Track,BorderBrush=kit.Edge,BorderThickness=new Thickness(1)};
        return new ContentControl{Width=size,Height=size,Content=badge,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,IsHitTestVisible=false};
    }
    internal static void SetIcon(CardFace face,ImageSource image)
    {
        if(!image.IsFrozen)return;
        face.LargeIcon.Content=new Image{Source=image,Width=42,Height=42,Stretch=Stretch.Uniform};
        face.SmallIcon.Content=new Image{Source=image,Width=20,Height=20,Stretch=Stretch.Uniform};
    }
    internal static bool ApplyMetrics(UniformGrid grid,IEnumerable<CardFace> faces,OverviewMetrics metrics)
    {
        bool changed=grid.Columns!=metrics.Columns||grid.MaxWidth!=metrics.GridWidth||grid.Width!=metrics.GridWidth;
        if(changed){grid.Columns=metrics.Columns;grid.MaxWidth=metrics.GridWidth;grid.Width=metrics.GridWidth;}
        foreach(var face in faces)
        {
            if(face.Button.Height!=metrics.CardHeight){face.Button.Height=metrics.CardHeight;changed=true;}
            if(face.Preview.Height!=metrics.PreviewHeight){face.Preview.Height=metrics.PreviewHeight;changed=true;}
        }
        return changed;
    }
}
