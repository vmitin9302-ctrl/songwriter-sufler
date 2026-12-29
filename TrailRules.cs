using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace Studio;

static partial class ChromeDemo {
    // Only these public, read-only topics may be followed as new links.
    // Never infer a target from the href of an arbitrary button or from a script.
    static readonly Regex TopicPath=new(@"\A/webapp/(?:help|faq|guide|instructions|tutorials|manual|about|tools|catalog|templates|features|examples|library)(?:/[a-z][a-z0-9_-]{0,32}){0,3}/?\z");
    static readonly Regex Risk=new(@"оплат|плат[её]ж|кошел|купить|баланс|обменять|подписа|продлит|пополн|вывод|оформить|начать|отправ|генерир|добавить|опублик|удал|стереть|очист|сброс|отмен|отозв|выбрать файл|записать|загрузить|скачать|скажи|запуст|сменить|сохран|повторить|примен|подтверд|заказ|обработать|разрешить|профиль|выход|войти|выйти|настройки|уч[её]тн|аккаунт|пароль|поделиться|залить|воспроиз|играть|прослуш|личн|пожаловаться|сообщен|модератор|чат|владельц|pay|buy|bill|purchase|credit|checkout|destroy|delete|remove|send|create|save|logout|login|account|personal|settings|sign[-_ ]?(in|up|out)|secret|unsubscribe|subscribe|auth|token|download|upload|submit|share|publish|accept|reset|confirm|reject|admin|record|execute|danger|generate|profile|export|import|remove|clear|cancel|play\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool Topic(string path)=>path is {Length:>0 and <=124}&&TopicPath.IsMatch(path)&&!Risk.IsMatch(path);
    static bool StudyRoute(Uri url)=>SameOriginRoute(url)&&(url.PathAndQuery is "/webapp/create?mode=instrumental" or "/webapp/publish" or "/webapp/releases"
        ||url.Query==""&&Topic(url.AbsolutePath));
    static bool NavName(string s)=>LearnedMap.SafeCaption(s)&&!Risk.IsMatch(s)&&s.Any(char.IsLetter)
        &&s==s.Trim()&&!s.Contains('…')&&!s.Contains("💎");
    static readonly HashSet<string> NavCaptions=new(StringComparer.OrdinalIgnoreCase){
        "Разделы","Подробнее","Дополнительно","Ещё","Еще","Справка","Информация","Как это работает","Как это работает?",
        "Как пользоваться","Как пользоваться?","Инструкция","Инструкции","Подсказка","Подсказки","Помощь","Вопросы и ответы",
        "Частые вопросы","Меню","Все разделы","Функции","Инструменты","Список","Категории","Примеры","Примеры работ",
        "О сервисе","О приложении","Развернуть","Показать больше","Показать все","Форматы","Описание","Обзор","Возможности",
        "Оглавление","Показать ещё","Показать еще","Правила","Советы","Обучение","Дополнительная информация","FAQ"
    };
    // Paths are a sequence of symbolic edges. No coordinates, URL queries,
    // typed data, titles of songs or account identifiers are needed for replay.
    static string Push(string trail,string key)=>trail==""?key:trail+">"+key;
    static string[] Parts(string trail)=>string.IsNullOrEmpty(trail)?[]:trail.Split('>');
    static readonly Dictionary<string,string> ExtraNames=new(){
        ["+gallery"]="Готовые шаблоны",["+hub"]="Создать видео",["+photo"]="Создать или изменить фото",
        ["+instrument"]="Создать инструментал",["+intro"]="Загрузить на площадки",["+releases"]="Мои релизы",
        ["+help"]="Подсказка по описанию"
    };
    static bool StudyTag(string key)=>Steps.TryGetValue(key,out var step)&&step.Click&&(
        (step.Routes.Split(' ').Contains("home")&&(step.Result.StartsWith("goto:",StringComparison.Ordinal)||step.Result is "artist" or "songs" or "voice-clone" or "tools"))
        ||step.Result is "tab" or "formats" or "gift" or "simple" or "story" or "track"||key=="@СТУДИЯ_ВОКАЛ");
    static bool ValidEdge(string key){
        if(StudyTag(key)||ExtraNames.ContainsKey(key))return true;
        var p=key.Split('|');
        if(p.Length!=3||!LearnedMap.SafeCaption(p[2]))return false;
        if(p[0]=="L")return Topic(p[1])&&NavName(p[2]);
        if(p[0]=="V")return p[1]==""&&VideoTools.Contains(p[2]);
        return p[0] is "D" or "T"&&Regex.IsMatch(p[1],@"\A(?:[A-Za-z][a-zA-Z0-9_-]{0,62})?\z")&&
            (p[1]==""||LearnedMap.SafeCaption(p[1]));
    }
    internal static bool ValidTrail(string trail)=>trail is {Length:<=4096}&&
        (trail==""||trail.Count(c=>c=='>')<32&&Parts(trail).All(ValidEdge));
    static string EdgeTitle(string key)=>Steps.TryGetValue(key,out var step)?step.Label:
        ExtraNames.TryGetValue(key,out var extra)?extra:key.StartsWith("V|",StringComparison.Ordinal)?Steps["@"+key.Split('|')[2]].Label:key.Split('|')[2];
    public static string TrailTitle(Seen e)=>!ValidTrail(e?.Trail)?"":string.Join(" → ",Parts(e.Trail).Select(EdgeTitle).Prepend("Главная"));
    public static bool PublicTrail(Seen e){
        if(!ValidTrail(e?.Trail))return false;
        foreach(string key in Parts(e.Trail)){
            if(key=="@СТУДИЯ_ВОКАЛ")return false;
            if(StudyTag(key)||ExtraNames.ContainsKey(key)||key.StartsWith("V|",StringComparison.Ordinal))continue;
            string name=EdgeTitle(key);
            if(NavCaptions.Contains(name))continue;
            var p=key.Split('|');
            if(p[0]=="D"&&p[1]=="createFab"&&name=="Создать")continue;
            if(p[0]=="T"&&ReviewedPanel("/webapp/media","Кнопка",name,p[1],"chip")=="tab:media")continue;
            if(name is "Ещё +" or "Показать все жанры" or "Выбрать язык" or "3. Что прозвучит в мультике")continue;
            return false;
        }
        return true;
    }
    public static string TrailTag(Seen e){
        if(!ValidTrail(e?.Trail)||string.IsNullOrWhiteSpace(e.Label)||e.Label.StartsWith("Без подписи №",StringComparison.Ordinal))return "";
        string unique=string.Join('\n',e.Path.TrimEnd('/'),e.Kind,e.Label,e.Id,e.State,e.Trail);
        return "@МАРШРУТ "+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(unique)),0,8);
    }
    static readonly HashSet<string> VideoTools=new(StringComparer.Ordinal){"ГЕНЕРАЦИЯ_ВИДЕО","ВИДЕОШАБЛОНЫ","ОЖИВИТЬ_ФОТО","НЕЙРОАВАТАР","ПОЮЩЕЕ_ФОТО","ОЖИВИТЬ_РИСУНОК","СУБТИТРЫ"};
    static void CheckTrails(Action<bool,string> check){
        var outside=new Seen("/webapp/songs","","Кнопка","Закрыть","",true,true);
        var inside=outside with{State=TrackCaption};
        var inMenu=inside with{Trail="@ПЕСНИ>@ТРЕК"};
        check(ReplayTarget([outside,inside],inMenu)==inside&&ReplayTarget([outside],inMenu)==null&&
            ReplayTarget([inside,inside],inMenu)==null&&ReplayTarget([inside with{Enabled=false}],inMenu)==null,
            "replay requires the exact live dialog, an enabled target and no ambiguity");
        bool guarded=false;
        try{ReplayTarget([outside,inside],outside with{Trail="@ПЕСНИ"});}catch(System.IO.IOException){guarded=true;}
        check(guarded,"an unexpected dialog blocks background replay");
        var studio=inside with{State="Студия звука"};
        check(HasModal([studio])&&ReplayTarget([outside,studio],studio with{Trail="@ПЕСНИ>@СТУДИЯ_ВОКАЛ"})==studio&&
            ReplayTarget([outside],studio with{Trail="@ПЕСНИ>@СТУДИЯ_ВОКАЛ"})==null,
            "the sound studio cannot be replaced by a background control");
        var panel=new Seen("/webapp/create","","Кнопка","Разделы","sections",true,true);
        var targetRow=outside with{Path=panel.Path,Label="Проверить"};
        var nested=targetRow with{Trail="@СОЗДАТЬ_ПЕСНЮ>D|sections|Разделы",State="Разделы"};
        var collapsed=panel with{Shown=false};
        Navigation.Add(panel,new Panel("D|sections|Разделы","toggle",true,CanReadState:true));
        Navigation.Add(collapsed,new Panel("D|sections|Разделы","toggle",false,CanReadState:true));
        check(ReplayTarget([panel,targetRow],nested)==targetRow&&ReplayTarget([collapsed,targetRow],nested)==null&&
            ReplayTarget([targetRow],nested)==null&&ReplayTarget([panel,panel,targetRow],nested)==null,
            "replay waits for the exact expanded parent, never a duplicate or collapsed disclosure");
        var target=new Seen("/webapp/songs","","Пункт меню","Создать инструментал","",false,true){Trail="@ПЕСНИ>D|createFab|Создать"};
        var tag=TrailTag(target);
        check(TextTools.RouteTag(tag)&&TextTools.Parse("Проверяем маршрут\n"+tag).Single().Action==tag&&
            TrailTag(target with{Shown=true})==tag&&TrailTag(target with{Trail=null})==""&&
            TrailTag(target with{Trail="@ПЕСНИ"})!=tag&&TrailTitle(target)=="Главная → Песни → Создать"&&
            PublicTrail(target),"route identity, persisted navigation and spoken marker");
        check(!TextTools.RouteTag(tag+" @ПЕСНИ")&&!ValidTrail("@ПЕСНИ>@ССЫЛКА_НАВЕСТИ")&&!ValidTrail("PRIVATE")&&
            !ValidTrail("@ПЕСНИ>@ПОДЕЛИТЬСЯ>@СНЕГ")&&!ValidTrail("L|/webapp/help/checkout|Вопросы")&&
            !ValidTrail("L|/webapp/help?user=1|Вопросы")&&!ValidTrail("D|id|user@example.org")&&
            !PublicTrail(target with{Trail="@ПЕСНИ>@СТУДИЯ_ВОКАЛ"})&&
            !PublicTrail(target with{Trail="@ПЕСНИ>D|menu|Индивидуальное имя"})&&
            !NavName("Удалить песню")&&!NavName("Оплатить")&&NavName("Подсказки"),"no arbitrary click commands, identifiers or private route captions");
    }
}
