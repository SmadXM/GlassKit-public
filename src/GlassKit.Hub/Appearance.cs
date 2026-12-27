namespace GlassKit.Hub;
sealed partial class Hub
{
    SharedLook style;
    int sample=68;
    void Change(SharedLook next){
        if(reviewSave!=null){reviewSave(next);style=next;Draw();return;}
        Run(async ()=>{
        // Run owns the busy gate for this edit. Capture the immutable baseline on the UI
        // thread, wait for the real atomic write without blocking the message pump,
        // then publish and notify modules on the UI thread only after success.
        var original=style;
        style=await next.SaveAsync(original);Draw();
        var missed=new List<string>();
        foreach(var id in ids.Where(id=>ProcessId(id)!=0)){
            try{await ModuleControl.Ask(id,"appearance");}
            catch(Exception){missed.Add(id);}
        }
        if(missed.Count!=0)throw new IOException("Настройки сохранены. Нет ответа от "+string.Join(", ",missed));
        });
    }
    FrameworkElement Selectors(){
        var theme=kit.GlassDropdown(["Системная","Светлая","Тёмная"],(int)style.Theme,i=>Change(style with{Theme=(Theme)i}));
        var effect=kit.GlassDropdown(["Balanced","Eco","Glass"],(int)style.Effects,i=>Change(style with{Effects=(Effects)i}));
        return Box(Row((0,Stack(T("Тема",13,kit.Muted),Gap(6),theme)),(18,Gap(1)),
            (0,Stack(T("Эффекты",13,kit.Muted),Gap(6),effect))),16);
    }
    FrameworkElement Materials(){
        Button Option(GlassStyle material,string name,string hint){
            var m=new Kit(style.Theme,style.Effects,Material.Hybrid,false,style:material);
            var active=style.Material==material;
            // Each sample uses the very same material brushes as the live windows.
            var sample=new Grid{Height=38,Background=m.ContentPlate};
            // A neutral underlay lets the selected material read without inventing wallpaper gradients.
            var underlay=new Border{Width=42,HorizontalAlignment=HorizontalAlignment.Left,Background=m.Selection};
            sample.Children.Add(underlay);
            var chip=new Border{CornerRadius=new(8),Margin=new(6,4,6,4),Background=m.Solid?m.Raised:m.Shell,
                BorderBrush=m.Edge,BorderThickness=new(m.Contrast?1:0),
                Child=Row((30,m.Icon("layers",14,m.Accent)),(0,m.Label("GlassKit",12,m.Text,600)))};
            sample.Children.Add(chip);
            var caption=Row((0,T(name,14,null,630)),(18,active?kit.Icon("check",15,kit.Accent):Gap(1)));
            var button=kit.Button(name,()=>{if(style.Material!=material)Change(style with{Material=material});},"Ghost",100,
                Stack(sample,Gap(5),caption,T(hint,11,kit.Secondary)));
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Padding=new(8,0,8,0);
            button.Background=active?kit.Selection:kit.Inset;button.BorderBrush=kit.Contrast?kit.Text:Brushes.Transparent;
            button.ToolTip=kit.Tip(name+(active?" · выбран":" · применить ко всем модулям"));return button;
        }
        return Row((0,Option(GlassStyle.Liquid,"Liquid","Прозрачное стекло")),(8,Gap(1)),
            (0,Option(GlassStyle.Frosted,"Frosted","Матовое стекло")),(8,Gap(1)),
            (0,Option(GlassStyle.Graphite,"Graphite","Дымчатое стекло")));
    }
    Grid Toggle(string title,bool value,Action<bool> apply)=>Row((0,T(title)),(42,kit.GlassToggle(title,value,apply)));
    FrameworkElement AppearancePage(){
        var percent=T(sample+"%",14,null,600);
        var slider=kit.Slider("Предпросмотр",sample,v=>{sample=(int)v;percent.Text=sample+"%";});
        var demo=Box(Row((52,Mark("Audio",38)),(0,Stack(T("Glass Audio",15,null,620),slider)),(52,percent)),16,
            kit.Solid?kit.Raised:kit.Shell);
        demo.MaxWidth=394;
        var scene=Box(demo,18,kit.Inset,12);
        FrameworkElement Profile(Effects profile,string hint){
            var preview=new Kit(style.Theme,profile,Material.Hybrid,style.Motion,style:style.Material);
            var active=profile==style.Effects;
            var surface=Row((0,preview.Label(profile.ToString(),15,null,600)),
                (19,Glyph(active?"\uE73E":"\uEA3A",active?kit.Accent:kit.Muted,14)));
            var b=kit.Button(profile.ToString(),()=>Change(style with{Effects=profile}),"Ghost",80,Stack(surface,Gap(6),T(hint,12,kit.Secondary)));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.Margin=new(2,0,2,0);b.Padding=new(10,0,10,0);
            b.Background=active?kit.Selection:kit.Inset;b.BorderBrush=kit.Contrast?kit.Text:Brushes.Transparent;
            return b;
        }
        return Stack(T("Материал",17,null,625),Gap(3),T("Применяется ко всем панелям. Тема и эффекты настраиваются отдельно.",13,kit.Secondary),Gap(10),Materials(),Gap(16),
            T("Предпросмотр не меняет громкость приложений",13,kit.Secondary),Gap(8),scene,Gap(15),Selectors(),Gap(12),
            Row((0,Profile(Effects.Eco,"Сплошной фон")),(0,Profile(Effects.Balanced,"Мягкая глубина")),(0,Profile(Effects.Glass,"Оптическое стекло"))),
            Gap(12),Toggle("Анимации интерфейса",style.Motion,x=>Change(style with{Motion=x})),
            Gap(14),T("Использовать общую тему и эффекты",17,null,600),Gap(6),
            T("Отключите для возврата к индивидуальным настройкам.",13,kit.Secondary),Gap(7),
            Row((0,Toggle("Glass Audio",style.Audio,x=>Change(style with{Audio=x}))),(30,Gap(1)),
                (0,Toggle("Glass Dock",style.Dock,x=>Change(style with{Dock=x})))));
    }
    FrameworkElement Integration(){
        var dock=modules.GetValueOrDefault("Dock");var audio=modules.GetValueOrDefault("Audio");
        var l=dock?.Reply?.Link;
        var both=audio?.Path!=null&&dock?.Path!=null;
        var state=!both?"Установите оба модуля":l==null||audio?.Reply==null?"Один из модулей недоступен":
            !l.Audio?"Интеграция отключена":l.Connected?"Соединение активно":"Ожидание соединения";
        FrameworkElement End(Module? m,string id)=>Row((57,Mark(id,44)),(0,Stack(T("Glass "+id,16,null,610),T(m?.State??"Проверка",13,kit.Secondary))));
        var panel=Stack(T("Связь между приложениями GlassKit",14,kit.Secondary),Gap(24),
            Box(Stack(Row((0,End(dock,"Dock")),(68,Glyph("\uE8AB",kit.Accent,24)),(0,End(audio,"Audio"))),Gap(23),
                T(state,15,l?.Connected==true&&l.Audio?kit.Success:kit.Warning,560))),Gap(22));
        if(l==null){
            panel.Children.Add(kit.Button("Открыть управление модулями",()=>Navigate(1)));return panel;
        }
        void Update(LinkOptions value)=>Run(async ()=>{
            var next=await ModuleControl.Ask("Dock","integration",value,l);
            if(next.Pid!=dock?.Pid||next.Link is not {} actual||!SettingsTransaction.Confirmed(actual with{Bar=null,Connected=false},l with{Bar=null,Connected=false},value with{Bar=null,Connected=false}))throw new IOException("Dock не сохранил параметры");
        });
        var options=Stack(Toggle("Громкость колёсиком над значком",l.Wheel,x=>Update(l with{Wheel=x})),Gap(8),
            Toggle("Индикатор аудиоактивности",l.Indicators,x=>Update(l with{Indicators=x})));
        options.IsEnabled=l.Audio;
        panel.Children.Add(Box(Stack(Toggle("Интеграция Glass Audio с Dock",l.Audio,x=>Update(l with{Audio=x})),Gap(8),options)));
        return panel;
    }
}
