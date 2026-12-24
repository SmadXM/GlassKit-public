using System.Windows.Automation;
namespace GlassKit.Clipboard;

internal static class IconCheck
{
    // Called on the already synthetic Inspector, not a second application window.
    internal static bool Matches(Inspector window,FrameworkElement visual)
    {
        if(window.Title!=ClipboardMark.DisplayName||window.Icon is not DrawingImage mark||!mark.IsFrozen||mark.Width!=32||mark.Height!=32)return false;
        static IEnumerable<DependencyObject> Tree(DependencyObject node){
            yield return node;for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                foreach(var c in Tree(VisualTreeHelper.GetChild(node,i)))yield return c;
        }
        var nodes=Tree(visual).ToArray();
        return nodes.OfType<Image>().Any(i=>ReferenceEquals(i.Source,mark)&&AutomationProperties.GetName(i)==ClipboardMark.DisplayName)
            &&nodes.OfType<TextBlock>().Any(t=>t.Text==ClipboardMark.DisplayName);
    }
}
