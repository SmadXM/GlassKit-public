using System.Text.Json;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassKit.Core;
using GlassKit.Core.Studio;

namespace GlassKit.Studio;

internal static class StudioReview
{
    static int checks;
    static void Check(bool success,string label){
        if(!success)throw new InvalidOperationException(label);
        checks++;
    }
    static void Reject(Action action,string label){
        try{action();}catch(ArgumentException){Check(true,label);return;}
        Check(false,label);
    }
    static void Layout(StudioEditorView view){
        var size=new Size(1140,760);
        view.Root.Measure(size);view.Root.Arrange(new Rect(size));view.Root.UpdateLayout();
    }
    static IEnumerable<T> Descendants<T>(DependencyObject source) where T:DependencyObject{
        if(source is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(source);i++)
            foreach(var child in Descendants<T>(VisualTreeHelper.GetChild(source,i)))yield return child;
    }
    static T Find<T>(StudioEditorView v,string id) where T:DependencyObject=>Descendants<T>(v.Root).Single(b=>AutomationProperties.GetAutomationId(b)==id);
    static void Click(StudioEditorView view,string id){
        Layout(view);var b=Find<Button>(view,id);Check(b.IsEnabled,"Expected enabled "+id);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Layout(view);
    }
    static void Text(StudioEditorView view,string id,string text){Layout(view);Find<TextBox>(view,id).Text=text;}
    static void CheckGlyph(StudioEditorView view,string id,string expected){
        var button=Find<Button>(view,id);
        var glyph=button.Content as TextBlock??throw new InvalidOperationException("Missing glyph "+id);
        var shape=new FormattedText(glyph.Text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
            new Typeface(glyph.FontFamily,glyph.FontStyle,glyph.FontWeight,glyph.FontStretch),glyph.FontSize,
            glyph.Foreground,VisualTreeHelper.GetDpi(glyph).PixelsPerDip);
        Check(glyph.Text==expected&&glyph.TextTrimming==TextTrimming.None&&button.Padding.Left==0&&button.Padding.Right==0&&
            glyph.ActualWidth+.5>=shape.WidthIncludingTrailingWhitespace&&button.ActualWidth+.5>=glyph.ActualWidth,
            "Full visible glyph with sufficient actual arranged DIP width: "+id);
    }
    static void CheckGlyphs(StudioEditorView view,StudioLayout layout,bool compact=false){
        if(compact){var size=new Size(960,720);view.Root.Measure(size);view.Root.Arrange(new Rect(size));view.Root.UpdateLayout();}
        else Layout(view);
        foreach(var key in layout.CenterOrder){
            CheckGlyph(view,"Studio.Center.Toggle."+key,layout.CenterHidden.Contains(key)?"○":"✓");
            CheckGlyph(view,"Studio.Center.Up."+key,"↑");CheckGlyph(view,"Studio.Center.Down."+key,"↓");
        }
        foreach(var key in layout.WidgetOrder){
            CheckGlyph(view,"Studio.Widget.Toggle."+key,layout.WidgetHidden.Contains(key)?"○":"✓");
            CheckGlyph(view,"Studio.Widget.Up."+key,"↑");CheckGlyph(view,"Studio.Widget.Down."+key,"↓");
            CheckGlyph(view,"Studio.Widget.Wide."+key,layout.WidgetWide.Contains(key)?"Шир.":"Узк.");
        }
    }
    static Color ColorOf(Brush brush)=>brush is SolidColorBrush solid?solid.Color:throw new InvalidOperationException("Expected solid brush");
    static (Color Fill,Color Ink) SaveVisual(StudioEditorView view,bool enabled){
        Layout(view);var save=Find<Button>(view,"Studio.Save");
        Check(save.IsEnabled==enabled,"Save enabled only for reviewed draft");
        var label=save.Content as TextBlock??throw new InvalidOperationException("Save label missing");
        Check(ColorOf(label.Foreground)==ColorOf(save.Foreground),"Save label uses exact control semantic foreground");
        return (ColorOf(save.Background),ColorOf(label.Foreground));
    }
    static void CheckProfileEvidence(StudioEditorView view,StudioProfile profile,string phase){
        Layout(view);
        var names=new Dictionary<string,string>{["network"]="Wi-Fi",["bluetooth"]="Bluetooth",["quiet"]="Фокус",
            ["night"]="Ночной свет",["brightness"]="Дисплей",["volume"]="Звук",["media"]="Медиаплеер",
            ["weather"]="Погода",["cpu"]="CPU",["gpu"]="GPU",["ram"]="ОЗУ",["vram"]="VRAM",["net"]="Сеть",["disk"]="Диск",["battery"]="Заряд"};
        foreach(var mode in Enum.GetValues<StudioMode>()){
            var layout=profile.For(mode);var prefix="Studio.Change.Profile."+profile.Id+"."+phase+"."+mode+".";
            void Exact(string field,string label,IEnumerable<string> values){
                string expected=label+": "+(values.Any()?string.Join(" · ",values.Select(id=>names[id])):"нет");
                var actual=Find<TextBlock>(view,prefix+field);
                Check(actual.Text==expected&&actual.TextWrapping==TextWrapping.Wrap&&actual.TextTrimming==TextTrimming.None,
                    "Exact full non-truncated typed profile field for "+phase+" "+mode+" "+field);
            }
            Exact("CenterOrder","Порядок управления",layout.CenterOrder);Exact("CenterHidden","Скрыто управление",layout.CenterHidden);
            Exact("WidgetOrder","Порядок виджетов",layout.WidgetOrder);Exact("WidgetHidden","Скрытые виджеты",layout.WidgetHidden);
            Exact("WidgetWide","Широкие виджеты",layout.WidgetWide);
        }
    }
    static void CheckApplicabilityRows(StudioEditorView view,int blocked){
        Layout(view);
        var source=Find<TextBlock>(view,"Studio.Applicability.Source");
        Check(source.Text.Contains("ТЕСТОВЫЙ",StringComparison.Ordinal)&&source.Text.Contains("не считывались",StringComparison.OrdinalIgnoreCase),"Sample explicit; not current settings");
        var all=Descendants<TextBlock>(view.Root).Where(t=>AutomationProperties.GetAutomationId(t).EndsWith(".Status",StringComparison.Ordinal)&&AutomationProperties.GetAutomationId(t).StartsWith("Studio.Applicability.Row.",StringComparison.Ordinal)).ToArray();
        Check(all.Length==7&&all.Count(t=>t.Text=="Несовместимо") == blocked,"Seven typed sample rows and actual blocked count");
        Check(!Find<Button>(view,"Studio.Save").IsEnabled&&!Find<Button>(view,"Studio.Review").IsEnabled&&
            !Find<Button>(view,"Studio.Undo").IsEnabled&&!Find<Button>(view,"Studio.Reset").IsEnabled&&!Find<Button>(view,"Studio.Reload").IsEnabled&&
            !Find<Button>(view,"Studio.Create").IsEnabled&&!Find<Button>(view,"Studio.Center.Toggle.night").IsEnabled&&
            !Find<TextBox>(view,"Studio.NewId").IsEnabled,
            "Sample view disables every editing/persistence action");
        Check(!Descendants<Button>(view.Root).Any(b=>AutomationProperties.GetAutomationId(b).StartsWith("Studio.Applicability.Apply",StringComparison.Ordinal)),"No sample Apply action");
    }
    static void Capture(StudioEditorView view,string output,string filename){
        Layout(view);
        var bitmap=new RenderTargetBitmap(1710,1140,144,144,PixelFormats.Pbgra32);
        bitmap.Render(view.Root);
        var e=new PngBitmapEncoder();e.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=new FileStream(Path.Combine(output,filename+".png"),FileMode.CreateNew,FileAccess.Write);
        e.Save(file);
    }
    internal static int Run(string output){
        if(!Path.IsPathFullyQualified(output)||Directory.Exists(output)||File.Exists(output))return 2;
        var parent=Path.GetFullPath(Path.GetTempPath());
        var root=Path.Combine(parent,"GlassKit-StudioEditor-"+Guid.NewGuid().ToString("N"));
        var store=new StudioProfileStore(Path.Combine(root,"studio"));
        try{
            Directory.CreateDirectory(output);
            var m=new StudioEditorSession(store);
            string observedRoot=Path.Combine(root,"test-managed-settings");int readCalls=0;
            var view=new StudioEditorView(m,Theme.Light,observe:()=>{readCalls++;return new StudioReadOnlyLayoutReader(observedRoot).Capture();});
            Check(!Directory.Exists(root)&&!m.Dirty&&readCalls==0,"Startup missing no writes or observed read");
            Click(view,"Studio.Applicability.Open");CheckApplicabilityRows(view,0);
            Check(!Directory.Exists(root)&&!m.Dirty&&!m.ReviewReady,"Default sample opens without writes or review mutation");
            Click(view,"Studio.Applicability.Close");
            Check(readCalls==0,"Synthetic sample never invokes observed reader");
            Click(view,"Studio.Observed.Open");
            Check(readCalls==1&&Find<TextBlock>(view,"Studio.Observed.Unavailable").Text.Contains("недоступ",StringComparison.OrdinalIgnoreCase)&&
                !Descendants<TextBlock>(view.Root).Any(t=>AutomationProperties.GetAutomationId(t).StartsWith("Studio.Applicability.Row.",StringComparison.Ordinal))&&
                !Directory.Exists(root),"Missing observed file never falls back to sample or creates files");
            Capture(view,output,"07_Studio_Observed_Unavailable");
            Directory.CreateDirectory(observedRoot);
            string center=Path.Combine(observedRoot,"control-center-layouts-v2.json"),widgets=Path.Combine(observedRoot,"widgets-v1.json");
            var c=JsonSerializer.SerializeToUtf8Bytes(new{Version=2,Windows=new{Version=1,Order=StudioLayout.CenterIds,Hidden=new[]{"night"}},Mac=new{Version=1,Order=StudioLayout.CenterIds,Hidden=new[]{"brightness"}}});
            var w=JsonSerializer.SerializeToUtf8Bytes(new WidgetOptions{City="PRIVATE-FIXTURE",Hidden=["disk","weather"],Wide=["cpu"]});
            File.WriteAllBytes(center,c);File.WriteAllBytes(widgets,w);
            Click(view,"Studio.Observed.Refresh");
            Check(readCalls==2&&Find<TextBlock>(view,"Studio.Applicability.Source").Text.Contains("ТЕСТОВЫЕ ФАЙЛЫ",StringComparison.Ordinal)&&
                Find<TextBlock>(view,"Studio.Applicability.Row.CenterWindows.Hidden.Status").Text=="Изменилось бы"&&
                Find<TextBlock>(view,"Studio.Applicability.Row.CenterWindows.Hidden.Current").Text.Contains("Ночной свет")&&
                Find<TextBlock>(view,"Studio.Applicability.Row.WidgetsGlobal.Hidden.Current").Text.Contains("Погода"),"Observed fixture uses actual typed current layout, visibly flagged fixture");
            Check(!Descendants<TextBlock>(view.Root).Any(t=>t.Text.Contains("PRIVATE-FIXTURE"))&&!Find<Button>(view,"Studio.Save").IsEnabled&&
                !File.Exists(store.FilePath)&&File.ReadAllBytes(center).SequenceEqual(c)&&File.ReadAllBytes(widgets).SequenceEqual(w),"Observed view read-only and no provider value exposed");
            Capture(view,output,"08_Studio_Observed_ReadOnly");
            File.WriteAllText(widgets,"{");Click(view,"Studio.Observed.Refresh");
            Check(readCalls==3&&Find<TextBlock>(view,"Studio.Observed.Unavailable").Text.Contains("поврежд",StringComparison.OrdinalIgnoreCase)&&
                !Descendants<TextBlock>(view.Root).Any(t=>AutomationProperties.GetAutomationId(t).StartsWith("Studio.Applicability.Row.",StringComparison.Ordinal))&&
                File.ReadAllText(widgets)=="{","Malformed refresh clears previous observed evidence; no fallback/write");
            File.WriteAllBytes(widgets,w);
            Click(view,"Studio.Applicability.Close");
            Text(view,"Studio.NewId","night");Text(view,"Studio.NewName","Ночной профиль");
            Click(view,"Studio.Create");
            Check(m.SelectedProfile=="night"&&m.Dirty&&!File.Exists(store.FilePath),"Create through actual control remains draft");
            Text(view,"Studio.RenameName","Вечерний профиль");Click(view,"Studio.Rename");
            Check(m.Draft.Profiles["night"].Name=="Вечерний профиль","Actual rename edits draft only");
            Click(view,"Studio.Mode.MacOS");Click(view,"Studio.Center.Toggle.night");
            Click(view,"Studio.Center.Up.media");Click(view,"Studio.Widget.Toggle.weather");Click(view,"Studio.Widget.Wide.disk");
            Check(m.Layout.CenterHidden.Contains("night")&&m.Layout.WidgetHidden.Contains("weather")&&
                m.Layout.WidgetWide.Contains("disk")&&m.Layout.CenterOrder.IndexOf("media")==5,"Actual controls edit independent typed layout");
            Check(!m.Draft.Profiles["night"].Windows.CenterHidden.Contains("night"),"Windows unchanged");
            Text(view,"Studio.MonitorId","desk-a");Click(view,"Studio.Assign");
            Check(m.Draft.Assignments["desk-a"]=="night"&&m.MonitorResolution("desk-a")==StudioResolution.DefaultUnknownMonitor,
                "Manual assignment is saved preference only, never connected");
            Check(!Find<Button>(view,"Studio.Save").IsEnabled,"No unreviewed save");
            try{m.Save(DateTimeOffset.UtcNow);throw new Exception("Unexpected unreviewed save");}catch(InvalidOperationException){Check(!File.Exists(store.FilePath),"Direct unreviewed save is rejected");}
            CheckGlyphs(view,m.Layout);CheckGlyphs(view,m.Layout,compact:true);
            var dormantSave=SaveVisual(view,false);
            Capture(view,output,"01_Studio_Draft");
            Click(view,"Studio.Review");
            Check(m.ReviewReady&&!File.Exists(store.FilePath),"Review does not persist");
            CheckProfileEvidence(view,m.Draft.Profiles["night"],"After");
            var activeSave=SaveVisual(view,true);
            Check(activeSave.Fill!=dormantSave.Fill&&activeSave.Ink!=dormantSave.Ink,"Disabled Save has distinct neutral fill and muted ink");
            Capture(view,output,"02_Studio_Review");
            var detachedSave=Find<Button>(view,"Studio.Save");
            Click(view,"Studio.Applicability.Open");CheckApplicabilityRows(view,2);
            detachedSave.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Find<Button>(view,"Studio.Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(m.ReviewReady&&!File.Exists(store.FilePath),"Detached and disabled routed Save actions cannot write from sample view");
            var hidden="Studio.Applicability.Row.WidgetsGlobal.Hidden.";
            Check(Find<TextBlock>(view,hidden+"Windows").Text.Contains("Диск")&&!Find<TextBlock>(view,hidden+"Windows").Text.Contains("Погода")&&
                Find<TextBlock>(view,hidden+"MacOS").Text.Contains("Погода")&&Find<TextBlock>(view,hidden+"Representable").Text.Contains("не выбран"),"Divergent widget requests shown separately with no selected common value");
            Check(m.ReviewReady&&m.Dirty&&!File.Exists(store.FilePath),"Sample view preserves the actual approved profile draft and has no IO");
            Capture(view,output,"05_Studio_Applicability_Block");
            Click(view,"Studio.Profile.default");CheckApplicabilityRows(view,0);
            Click(view,"Studio.Profile.night");CheckApplicabilityRows(view,2);
            Click(view,"Studio.Applicability.Close");
            Check(m.ReviewReady&&Find<Button>(view,"Studio.Save").IsEnabled&&!File.Exists(store.FilePath),"Returning restores reviewed profile save without extra action");
            Click(view,"Studio.Mode.Windows");
            Check(m.ReviewReady,"Viewing same approved draft in another mode does not mutate");
            Click(view,"Studio.Center.Toggle.media");
            Check(!m.ReviewReady&&!Find<Button>(view,"Studio.Save").IsEnabled,"Edit invalidates approved preview");
            Click(view,"Studio.Review");Click(view,"Studio.Save");
            Check(!m.Dirty&&m.CanUndo&&File.Exists(store.FilePath)&&store.Read().State.Profiles.ContainsKey("night"),"Explicit reviewed save actually persists only Studio profile");
            Check(SaveVisual(view,false)==dormantSave,"After saving, primary action returns to neutral disabled style");
            Capture(view,output,"03_Studio_Saved");
            Click(view,"Studio.Undo");
            Check(!m.CanUndo&&!store.Read().State.Profiles.ContainsKey("night"),"Actual undo restores saved state, no replay");
            m.Create("night","Ночь");m.Assign("desk-a");
            m.Review();m.Save(DateTimeOffset.UtcNow);
            var deleting=m.Draft.Profiles["night"];
            m.Delete();
            Check(!m.Draft.Profiles.ContainsKey("night")&&!m.Draft.Assignments.ContainsKey("desk-a")&&
                m.Changes.Changes.Any(c=>c.Key.Field==StudioField.Assignment),"Delete draft explicitly removes dangling manual assignments");
            m.Review();CheckProfileEvidence(new StudioEditorView(m,Theme.Light),deleting,"Before");m.Save(DateTimeOffset.UtcNow);
            Check(!store.Read().State.Profiles.ContainsKey("night")&&m.SelectedProfile==StudioState.DefaultId,"Reviewed deletion persists");
            Reject(()=>m.Delete(),"Default deletion rejected");
            Reject(()=>m.Create("../escape","X"),"Invalid profile ID rejected");
            Reject(()=>m.Assign("../outside"),"Invalid monitor ID rejected");
            m.Create("wanted","Desired");m.Review();
            var other=store.Read();
            var update=other.State with{Profiles=other.State.Profiles.SetItem("default",other.State.Profiles["default"] with{Name="External"})};
            store.Commit(other,StudioPlanner.Diff(new(other.State,update)),DateTimeOffset.UtcNow);
            m.Save(DateTimeOffset.UtcNow);
            Check(m.Conflict&&m.Dirty&&!m.ReviewReady&&!store.Read().State.Profiles.ContainsKey("wanted"),"Current store conflict refuses saved draft");
            var dark=new StudioEditorView(m,Theme.Dark);CheckGlyphs(dark,m.Layout);
            var conflictSave=SaveVisual(dark,false);
            var expectedKit=new GlassKit.Design.Kit(Theme.Dark,Effects.Glass,GlassKit.Design.Material.Hybrid,false,style:GlassStyle.Liquid);
            Check(conflictSave.Fill==ColorOf(expectedKit.CardFill)&&conflictSave.Fill!=ColorOf(expectedKit.Accent)&&conflictSave.Ink==ColorOf(expectedKit.Muted),"Dark conflict Save uses neutral non-primary token");
            Capture(dark,output,"04_Studio_Conflict");
            Click(dark,"Studio.Applicability.Open");CheckApplicabilityRows(dark,0);
            Capture(dark,output,"06_Studio_Applicability_Matches");
            Click(dark,"Studio.Applicability.Close");
            Check(m.Conflict&&m.Dirty&&!Find<Button>(dark,"Studio.Save").IsEnabled,"Sample never bypasses real profile-store conflict");
            m.Reload();
            Check(!m.Conflict&&!m.Dirty&&m.Draft.Profiles["default"].Name=="External","Explicit reload adopts newer revision");
            File.WriteAllText(store.FilePath,"{");
            m.Reload();
            Check(m.Blocked&&!m.CanEdit&&!m.ReviewReady&&File.ReadAllText(store.FilePath)=="{","Malformed store blocks edit/save without replacement");
            File.WriteAllText(Path.Combine(output,"studio-editor-checks.txt"),$"PASS {checks} actual Studio session / WPF control checks; only uniquely owned temp profile store, no live shell or user settings writes.");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);if(Directory.Exists(output))File.WriteAllText(Path.Combine(output,"studio-editor-failure.txt"),e.ToString());return 1;}
        finally{
            // The test owns this one unique root only. Verify canonical parent
            // and name before cleanup; no real user profile path involved.
            if(Directory.Exists(root)&&Path.GetDirectoryName(Path.GetFullPath(root))==Path.TrimEndingDirectorySeparator(parent)&&
                Path.GetFileName(root).StartsWith("GlassKit-StudioEditor-",StringComparison.Ordinal))Directory.Delete(root,true);
        }
    }
}
