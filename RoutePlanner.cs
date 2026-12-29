using System.Windows.Automation;

namespace Studio;

static partial class ChromeDemo {
    // Prerequisites only. The caller rechecks the bound window and runs each
    // through the regular Step dispatcher, without recursively planning it.
    public static string[] FromHome(string action)=>Plan(new Uri("https://easysong.ru/webapp/"),action);

    static bool UnderTools(string tag)=>tag is "@СТИХИ" or "@ОБРЕЗАТЬ_ПЕСНЮ" or "@УБРАТЬ_ВОКАЛ"
        or "@ТОНАЛЬНОСТЬ" or "@КАРАОКЕ" or "@ВИДЕООБЛОЖКА" or "@СТЕМЫ" or "@КЛОНИРОВАТЬ_ГОЛОС";

    // Hidden grid children disappear from Chrome's tree. Off-screen children
    // stay accessible, so a scroll must never turn an expanded grid back off.
    static bool ToolsExpanded(Page page){
        if(Route(page.Url)!="home")return false;
        var names=Steps["@УБРАТЬ_ВОКАЛ"].Match.Names.Concat(Steps["@ОБРЕЗАТЬ_ПЕСНЮ"].Match.Names)
            .Concat(["Клонировать голос Свой голос для песен","Клонировать голосСвой голос для песен"]);
        var filter=new AndCondition(By(AutomationElement.ControlTypeProperty,ControlType.Button),ByNames(names));
        return Search(page.Document,filter,CancellationToken.None).Any(e=>ContextOf(page,e,"",out _));
    }

    static string EditorTab(string tag)=>tag switch{
        "@ПАЛИТРА_1" or "@ПАЛИТРА_3" or "@ПОДОБРАТЬ_ПО_ФОТО"=>"@ЦВЕТ",
        "@КРУГ" or "@КВАДРАТ_ФОТО" or "@СЕРДЦЕ" or "@ОВАЛ" or "@ВИНИЛ_ФОТО" or "@POLAROID"=>"@ФОРМА",
        "@РУКОПИСНЫЙ" or "@ДЕКОРАТИВНЫЙ"=>"@ШРИФТ",
        "@БЕЗ_ЭФФЕКТА" or "@СНЕГ" or "@ДОЖДЬ" or "@ИСКРЫ" or "@ПЫЛЬ" or "@ЛЕПЕСТКИ" or "@СЕРДЕЧКИ"=>"@ЭФФЕКТЫ",
        "@ВОЛНА" or "@СТОЛБИКИ" or "@КОЛЬЦО" or "@ЭКВАЛАЙЗЕР"=>"@ВИЗУАЛИЗАТОР",
        "@КОНВЕРТ" or "@КОРОБКА" or "@ЗАНАВЕС" or "@ШАРЫ"=>"@ОТКРЫТИЕ",
        "@КЛИП" or "@БИЛЕТ" or "@СТРОКИ" or "@ВИНИЛ" or "@НЕОН"=>"@ДИЗАЙН",
        _=>""
    };

    // Hover labels are never instructions. Only fixed public navigation tags
    // may precede them. A path without a query cannot identify a tool preset.
    static string HoverDestination(string path){
        if(path=="/webapp")return "@ГЛАВНАЯ";
        foreach(var tag in new[]{"@МЕДИА","@ЧАРТЫ","@ТАРИФЫ","@ОБРЕЗАТЬ_ПЕСНЮ","@ТОНАЛЬНОСТЬ",
            "@ОТКРЫТКА_GIF","@ГЕНЕРАЦИЯ_ВИДЕО","@ВИДЕО_ДЕДА_МОРОЗА","@МУЛЬТИК","@ВИДЕОШАБЛОНЫ",
            "@ОЖИВИТЬ_ФОТО","@НЕЙРОАВАТАР","@ПОЮЩЕЕ_ФОТО","@ОЖИВИТЬ_РИСУНОК","@СУБТИТРЫ","@ОЗВУЧИТЬ_ТЕКСТ"})
            if(Steps.TryGetValue(tag,out var step)&&step.Click&&step.Result=="goto:"+path)return tag;
        return "";
    }

    static string[] Plan(Uri url,string action){
        if(string.IsNullOrWhiteSpace(action)||!SameOriginRoute(url)||!Allowed(url.OriginalString,out _))return [];
        var source=Route(url);
        if(EditorUrl(url)){
            var tab=EditorTab(action);
            return tab!=""&&Steps.TryGetValue(action,out var option)&&option.Routes.Split(' ').Contains(source)
                &&Steps.TryGetValue(tab,out var target)&&target.Result=="tab"&&target.Routes.Split(' ').Contains(source)
                ?[tab]:[];
        }

        bool hover=TextTools.HoverTag(action);
        if(hover){
            var path=action["@ПОКАЗАТЬ ".Length..action.IndexOf(" | ",StringComparison.Ordinal)].TrimEnd('/');
            if(path==url.AbsolutePath.TrimEnd('/'))return [];
            action=HoverDestination(path);
        }
        if(!Steps.TryGetValue(action,out var step))return [];
        // Do not enter dialog flows, select a track, prepare audio, expose
        // profile details or sign up for anything as a prerequisite.
        if(!step.Result.StartsWith("goto:",StringComparison.Ordinal)&&
            action is not ("@ГЛАВНАЯ" or "@ВСЕ_ФУНКЦИИ" or "@КЛОНИРОВАТЬ_ГОЛОС" or "@АРТИСТ" or
                "@БЫСТРЫЙ_ДОСТУП" or "@ФОТО_AI" or "@ФОТОКОНКУРС"))return [];

        var plan=new List<string>(3);
        if(!step.Routes.Split(' ').Contains(source)){
            if(!Steps["@ГЛАВНАЯ"].Routes.Split(' ').Contains(source)||!step.Routes.Split(' ').Contains("home"))return [];
            plan.Add("@ГЛАВНАЯ");
        }
        if(UnderTools(action))plan.Add("@ВСЕ_ФУНКЦИИ");
        if(hover)plan.Add(action);
        return plan.ToArray();
    }

    static readonly string[] UnresolvedHoverPaths=["split","video-cover","create","postcards","photo","songs","artist","texts","earn","publish","unknown"];
    static void CheckPlans(Action<bool,string> check){
        static bool Is(string page,string action,params string[] expected)=>
            Plan(new Uri("https://easysong.ru/webapp/"+page),action).SequenceEqual(expected);
        const string pitch="@ПОКАЗАТЬ /webapp/pitch | Выбрать файл";
        check(FromHome(pitch).SequenceEqual(["@ВСЕ_ФУНКЦИИ","@ТОНАЛЬНОСТЬ"])&&
            Is("songs",pitch,"@ГЛАВНАЯ","@ВСЕ_ФУНКЦИИ","@ТОНАЛЬНОСТЬ")&&Is("pitch",pitch),
            "named hover routes only to reviewed tools");
        check(Is("songs","@ОБРЕЗАТЬ_ПЕСНЮ","@ГЛАВНАЯ","@ВСЕ_ФУНКЦИИ")&&
            Is("split?tool=stems","@КАРАОКЕ","@ГЛАВНАЯ","@ВСЕ_ФУНКЦИИ")&&
            Is("","@СТЕМЫ","@ВСЕ_ФУНКЦИИ")&&Is("","@ВСЕ_ФУНКЦИИ")&&
            Is("songs","@ВСЕ_ФУНКЦИИ","@ГЛАВНАЯ")&&Is("songs","@ЧАРТЫ")&&Is("songs","@МУЛЬТИК","@ГЛАВНАЯ"),
            "fixed tool and direct link prerequisites");
        check(UnresolvedHoverPaths.All(path=>Is("","@ПОКАЗАТЬ /webapp/"+path+" | Кнопка"))&&
            Is("","@ПОКАЗАТЬ /webapp/split?tool=stems | Текст")&&Is("","@ПОКАЗАТЬ /webapp/ | @КАРАОКЕ"),
            "no guesses for presets, private screens or arbitrary hover text");
        const string gift="share-editor?song_id=42&mode=gift",simple="share-editor?song_id=42&mode=simple",story="story-editor?song_id=42";
        check(Is(gift,"@ПАЛИТРА_3","@ЦВЕТ")&&Is(gift,"@ВИНИЛ_ФОТО","@ФОРМА")&&Is(gift,"@СНЕГ","@ЭФФЕКТЫ")&&
            Is(gift,"@КОРОБКА","@ОТКРЫТИЕ")&&Is(gift,"@ВИНИЛ")&&Is(simple,"@ВИНИЛ","@ДИЗАЙН")&&Is(simple,"@НЕОН","@ДИЗАЙН")&&
            Is(story,"@КЛИП","@ДИЗАЙН")&&Is(simple,"@КЛИП")&&Is(story,"@НЕОН")&&Is(story,"@БИЛЕТ")&&
            Is(story,"@СНЕГ")&&Is(story,pitch)&&Is(gift,"@СТЕМЫ")&&Is(simple,"@ПЕСНИ"),
            "editor prerequisites stay in the matching editor");
        check(Is("settings",pitch)&&Is("songs?extra=1","@КАРАОКЕ")&&Is("","@СТУДИЯ_ВОКАЛ")&&Is("","@ТРЕК")&&
            Is("songs","@ЗАГРУЗИТЬ_НАВЕСТИ")&&Is("","@НЕИЗВЕСТНО")&&Plan(new Uri("https://example.com/webapp/"),pitch).Length==0,
            "no implicit sensitive steps or unapproved starting URLs");
    }
}
