namespace GlassKit.Hub;

sealed partial class Hub
{
    FrameworkElement LookPage()=>LookPage(ChoosePreview,path=>{
        var center=PointToScreen(new Point(ActualWidth/2,ActualHeight/2));
        return LookLink.Open(path,(int)center.X,(int)center.Y);
    });
    string? ChoosePreview(){
        var dialog=new OpenFileDialog{Title="Выберите локальный файл для предпросмотра",Multiselect=false,
            AddToRecent=false,DereferenceLinks=false,CheckFileExists=true,Filter="Все файлы|*.*|Изображения|*.png;*.jpg;*.jpeg|Документы PDF|*.pdf|Видео MP4|*.mp4|Текст и код|*.txt;*.md;*.json;*.cs;*.py;*.xml;*.csv"};
        return dialog.ShowDialog(this)==true?dialog.FileName:null;
    }
    // Same button path in the isolated click test, with no picker/child process or user data.
    internal FrameworkElement LookPage(Func<string?> choose,Func<string,bool> open){
        var status=T("",13,kit.Secondary);
        status.TextWrapping=TextWrapping.Wrap;
        var pick=kit.Button("Выбрать файл…",()=>{
            status.Text="";
            if(choose() is not {} path)return;
            if(!LookLink.IsLocalCandidate(path))status.Text="Для просмотра выберите файл на локальном диске.";
            else if(!open(path))status.Text="Не удалось открыть Glass Look. Распакуйте весь комплект, включая папку Look.";
        },"Primary",40);
        return Stack(T("Быстрый просмотр файлов",20,null,625),Gap(6),
            T("Посмотреть содержимое, не запуская связанное приложение.",14,kit.Secondary),Gap(18),
            Box(Stack(T("Один файл, одно окно",16,null,600),Gap(6),
                T("Изображения, текст и код, страницы PDF и кадр из MP4. Esc закрывает просмотр.",13,kit.Secondary)),15),
            Gap(12),pick,Gap(4),status,Gap(15),
            T("Также в поиске Glass Launcher: выберите файл → Tab → «Быстрый просмотр» → Enter.",13,kit.Muted));
    }
}
