namespace Studio;

// Only this catalogue may cause a click. Search results and the script are not selectors.
static partial class ChromeDemo {
    sealed record Step(string Label,string Routes,Rule Match,bool Click=false,string Result="");
    static readonly Dictionary<string,Step> Steps=BuildSteps();
    public static string Describe(string name)=>TextTools.RouteTag(name)?DescribeTrail(name):TextTools.HoverTag(name)?"Навести · "+name.Split('|')[^1].Trim():Steps.TryGetValue(name,out var s)?
        (s.Click?"Открыть · ":"Навести · ")+s.Label:"";
    public static IEnumerable<string> Tags=>Steps.Keys;
    static Dictionary<string,Step> BuildSteps(){
        var all=new Dictionary<string,Step>(StringComparer.Ordinal);
        void Add(string tag,string label,string paths,Rule rule,bool click=false,string result="")=>
            all.Add("@"+tag,new Step(label,paths,rule,click,result));
        const string home="home",song="songs",gift="gift",editor="gift story simple";
        var contest=new Rule(["Фотоконкурс"],Id:"contest",Prefix:true);
        var artist=new Rule(["Моя артист-страница"],Prefix:true);
        Add("ГЛАВНАЯ","Главная","home artist songs photo voice-clone",new(["Главная"],"link"),true,"home");
        Add("ФОТО_AI","Фото AI",home,new(["Фото AI","ФОТО AI"],"heading"));
        Add("ФОТОКОНКУРС","Фотоконкурс",home,contest,true,"contest");
        void Dialog(string tag,string label,bool click=false,string result="")=>
            Add(tag,label,home,new([label],Scope:"nyDialog"),click,result);
        Dialog("ПРАВИЛА","Правила конкурса",true,"rules");
        Dialog("КОНКУРС_НАЗАД","Назад",true,"contest");
        Dialog("ЗАКРЫТЬ_КОНКУРС","Закрыть",true,"closed");
        Dialog("СОЗДАТЬ_КАРТИНКУ","Создать картинку",true,"photo");
        Dialog("МОИ_РАБОТЫ","Выбрать из моих работ");
        void Guide(string tag,string title)=>Add(tag,title,home,new([title],"heading",Scope:"nyDialog"));
        // The first text node in .dates precedes a bold, time-sensitive deadline.
        // The browser can retain the trailing space before that inline element.
        Add("ДАТЫ","Отправить работу можно",home,new(["Отправить работу можно","Отправить работу можно "],"text",Scope:"nyDialog"));
        Guide("ПОДТВЕРЖДЕНИЕ","Как подтвердить заявку?");
        Guide("ЧЕСТНОСТЬ","Как мы обеспечиваем честное голосование?");
        Guide("ПРОГРЕСС","Когда можно голосовать?");
        Guide("РЕЙТИНГ","Как определим победителей?");
        Add("КВАДРАТ","Формат 1:1","photo",new(["1:1"],"any","size_1_1"));
        Add("МОДЕЛЬ","Выбор модели","photo",new([],"any","modelOptGpt"));
        Add("ШАБЛОНЫ","Готовые шаблоны","photo",new([],"any","tplBanner"));
        Add("ОПИСАНИЕ","Описание","photo",new([],"any","promptField"));
        Add("БЫСТРЫЙ_ДОСТУП","Быстрый доступ",home,new(["Быстрый доступ","БЫСТРЫЙ ДОСТУП"],"heading"));
        Add("АРТИСТ","Моя артист-страница","home songs",artist,true,"artist");
        Add("ПРОФИЛЬ","Профиль","artist",new([],"any","apProfileToggle"));
        Add("ТРЕКИ_АРТИСТА","Треки на странице","artist",new(["Треки на странице","Треки на странице ("],"heading",Prefix:true));
        Add("ОТКРЫТЬ_СТРАНИЦУ","Открыть страницу","artist",new(["Открыть страницу"],"button","apMgrOpen"));
        Add("ПЕСНИ","Песни","home artist songs photo voice-clone "+editor,new(["Песни"],"link"),true,"songs");
        Add("ТРЕК","Действия с треком",song,new([],"track"),true,"track");
        Add("ПОДЕЛИТЬСЯ","Поделиться песней",song,new(["Поделиться песней"],"share"),true,"formats");
        Add("СКАЧАТЬ_НАВЕСТИ","Скачать",song,new(["Скачать MP3 WAV","Скачать MP3WAV","СкачатьMP3WAV","Скачать"],Scope:"trackMenuList"));
        Add("ЗАКРЫТЬ_МЕНЮ","Закрыть меню",song,new(["Закрыть"],Scope:"trackMenuModal"),true,"dismiss");
        void Format(string tag,string hover,string id,string label,string dest){
            var button=new Rule([label],Id:id,Prefix:true);
            Add(tag,label,song,button,true,dest);
            Add(hover,label,song,button);
        }
        Format("ПОДАРОК","НАВЕСТИ_ПОДАРОК","scPage","Песня в подарок","gift");
        Format("СТОРИС","НАВЕСТИ_СТОРИС","scStory","Видео для сторис","story");
        Format("СТРАНИЦА_ПЕСНИ","НАВЕСТИ_СТРАНИЦА","scSimple","Страница песни","simple");
        all.Add("@НАВЕСТИ",all["@НАВЕСТИ_ПОДАРОК"]); // old scripts point to the same target
        foreach(string tab in new[]{"Фото","Текст","Цвет","Форма","Шрифт","Эффекты","Визуализатор","Открытие","Дизайн"})
            Add(tab.ToUpperInvariant(),tab,tab=="Дизайн"?"story simple":tab=="Открытие"?gift:editor,
                new([tab],Scope:"tabs"),true,"tab");
        foreach(string name in new[]{"Палитра 1","Палитра 3"})
            Add(name.ToUpperInvariant().Replace(' ','_'),name,gift,new([name],Css:"pal"),true,"editor");
        Add("ПОДОБРАТЬ_ПО_ФОТО","Подобрать по фото",gift,new(["✦ Подобрать по фото","Подобрать по фото"],Css:"minor"),true,"editor");
        string[] choices={"Круг","Квадрат","Сердце","Овал","Винил","Polaroid","Рукописный","Декоративный",
            "Без эффекта","Снег","Дождь","Искры","Пыль","Лепестки","Сердечки","Волна","Столбики","Кольцо",
            "Эквалайзер","Конверт","Коробка","Занавес","Шары"};
        foreach(var name in choices){
            string tag=name.ToUpperInvariant().Replace(' ','_')+(name is "Винил" or "Квадрат"?"_ФОТО":"");
            Add(tag,name,gift,new([name],"option",Css:"chip"),true,"editor");
        }
        foreach(var name in new[]{"Клип","Билет","Строки","Винил","Неон"})
            Add(name.ToUpperInvariant(),name,name switch{"Клип"=>"story","Билет" or "Неон"=>"simple",_=>"story simple"},
                new([name],"option",Css:"thumb"),true,"editor");
        Add("К_ОФОРМЛЕНИЮ","К оформлению",gift,new(["К оформлению"],Css:"minor"),true,"editor");
        Add("ИЗБРАННОЕ_НАВЕСТИ","В избранное",gift,new(["В избранное"],Css:"tool"));
        Add("ССЫЛКА_НАВЕСТИ","Сохранить и скопировать ссылку",gift,new([],"any","edSave"));
        var sound=new Rule(["✦ Улучшить звучание","Улучшить звучание"],"sound",Prefix:true);
        Add("УЛУЧШИТЬ_ЗВУЧАНИЕ","Улучшить звучание",song,sound);
        Add("ИНСТРУМЕНТАЛ","Улучшить звучание · инструментал",song,sound);
        Add("ВСЕ_ФУНКЦИИ","Все функции",home,new(["Все функции"],Id:"toolsToggleBtn",Prefix:true),true,"tools");
        Add("КЛОНИРОВАТЬ_ГОЛОС","Клонировать голос",home,new(["Клонировать голос"],Css:"act",Prefix:true),true,"voice-clone");
        Add("ПУБЛИКАЦИЯ","Публикация музыки",home,new(["Публикация музыки","ПУБЛИКАЦИЯ МУЗЫКИ"],"heading"));
        Add("ЗАГРУЗИТЬ_НАВЕСТИ","Загрузить на площадки",home,new(["Загрузить на площадки"],Css:"pub-cta"));
        Add("МОИ_РЕЛИЗЫ_НАВЕСТИ","Мои релизы",home,new(["Мои релизы"],Css:"pub-item",Prefix:true));
        // Opening the studio prepares a free fragment. Neither playback nor a full-song order is invoked.
        var preview=sound with{Css="soundbtn"};
        Add("СТУДИЯ_ВОКАЛ","Студия · вокал",song,preview,true,"studio");
        Add("СТУДИЯ_МУЗЫКА","Студия · инструментал",song,preview,true,"studio");
        Add("ЗАКРЫТЬ_СТУДИЮ","Закрыть студию",song,new(["✕"],Css:"close"),true,"studioClosed");
        void Preset(string tag,string name,params string[] detail){
            var labels=detail.Append("В подготовке").SelectMany(d=>new[]{name+" "+d,name+d}).Prepend(name);
            Add("ВЫДЕЛИТЬ_"+tag,name,song,new(labels.ToArray(),Css:"opt"));
        }
        Preset("ВОКАЛ","Студийный вокал","Голос на первом плане");
        Preset("МАСТЕРИНГ","Мастеринг","Сведение инструментов","Все четыре дорожки");
        Preset("БАС","Мощный бас","Бас и удар бочки");
        Preset("БАЛАНС","Баланс","Мягкая коррекция");
        Preset("ОБЪЁМ","Объёмный звук","Шире в наушниках");
        Preset("ОРИГИНАЛ","Оригинал","Без обработки");
        AddRoutes(all);
        var more=string.Join(' ',all.Values.Where(x=>x.Result.StartsWith("goto:",StringComparison.Ordinal)).Select(x=>x.Result.Split('/').Last().Split('?')[0]).Distinct());
        foreach(var key in new[]{"@ГЛАВНАЯ","@ПЕСНИ","@МЕДИА","@ЧАРТЫ","@ТАРИФЫ","@ЗАРАБОТАТЬ"})
            all[key]=all[key] with {Routes=all[key].Routes+" "+more+" songs artist voice-clone photo-styles video-hub"};
        return all;
    }
}
