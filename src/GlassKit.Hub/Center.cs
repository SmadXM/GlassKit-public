namespace GlassKit.Hub;
sealed partial class Hub
{
    FrameworkElement CenterPage(){
        var options=CenterOptions.Load();
        string[] labels=["Сеть","Bluetooth","Фокус GlassKit / Не беспокоить Windows","Ночной свет","Яркость","Системный звук","Медиаплеер"];
        var list=Stack();
        void Save(CenterOptions next){
            try{next.Save();RenderPage();}
            catch(IOException e){MessageBox.Show(this,e.Message);}
        }
        foreach(string key in options.Order){
            int index=Array.IndexOf(options.Order,key);
            void Move(int delta){
                var order=options.Order.ToArray();
                (order[index],order[index+delta])=(order[index+delta],order[index]);
                Save(options with{Order=order});
            }
            var up=kit.Button("Выше",()=>Move(-1),"Icon",32,Glyph("\uE70E",kit.Secondary,13));
            var down=kit.Button("Ниже",()=>Move(1),"Icon",32,Glyph("\uE70D",kit.Secondary,13));
            up.IsEnabled=index>0;down.IsEnabled=index<options.Order.Length-1;
            var toggle=Toggle(labels[Array.IndexOf(CenterOptions.Blocks,key)],options.Has(key),on=>
                Save(options with{Hidden=on?options.Hidden.Except([key]).ToArray():options.Hidden.Append(key).Distinct().ToArray()}));
            list.Children.Add(Row((34,up),(34,down),(10,Gap(1)),(0,toggle)));list.Children.Add(Gap(5));
        }
        return Stack(T("Порядок и видимость блоков",14,kit.Secondary),Gap(12),Box(list,14),Gap(12),
            Row((0,kit.Button("Открыть панель",CenterLink.Open,"Primary")),(10,Gap(1)),
                (0,kit.Button("Тема и эффекты",()=>Navigate(2))),(10,Gap(1)),
                (0,kit.Button("Сбросить блоки",()=>Save(new())))));
    }
}
