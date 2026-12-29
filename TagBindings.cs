namespace Studio;

static partial class ChromeDemo {
    // Only read these fixed captions as static text. Do not collect arbitrary
    // document text, track titles, form values or time-sensitive deadlines.
    static readonly Lazy<Dictionary<string,string>> PublicHeadings=new(()=>Steps.Values
        .Where(s=>s.Match.Kind is "heading" or "text")
        .SelectMany(s=>s.Match.Names.Select(name=>(name,s.Label)))
        .ToDictionary(pair=>pair.name,pair=>pair.Label,StringComparer.Ordinal));

    // A design thumbnail renders a miniature including a private track title.
    // Keep only the fixed design name, never a prefix copied from the song.
    static string ThumbnailCaption(string section,string label){
        var route=section switch{"Видео для сторис"=>"story","Страница песни"=>"simple",_=>""};
        if(route=="")return "";
        return Steps.Values.Where(s=>s.Match.Css=="thumb"&&s.Routes.Split(' ').Contains(route)
            &&OptionLabel(label,s.Label,true)).Select(s=>s.Label).SingleOrDefault()??"";
    }

    // An observation is evidence for a label, not permission to send input.
    // The dispatcher still verifies the active document, actual target and
    // all class, parent scope, link, track and hit-testing requirements.
    public static IEnumerable<string> MatchingTags(Seen item){
        if(item?.Path is not {Length:>0 and <=128}||string.IsNullOrWhiteSpace(item.Label)||
            !ReadAllowed("https://easysong.ru"+item.Path,out var uri)||uri.AbsolutePath!=item.Path)yield break;
        string route=Route(uri),state=item.State??"",section=state.Split(" · ")[0];
        if(section is "Диалог" or "Пополнение")yield break;
        if(uri.AbsolutePath.TrimEnd('/')=="/webapp/share-editor"){
            // The local map deliberately omits song_id and mode. The captured
            // editor name preserves the distinction between the two screens.
            route=section switch{"Страница песни"=>"simple","Песня в подарок"=>"gift",_=>""};
            if(route=="")yield break;
        }
        string scope=section switch{
            "Фотоконкурс" or TrackCaption or "Как поделиться песней"=>section,
            "Студия обработки звука" or "Студия звука"=>"studio",
            _=>""
        };
        foreach(var (tag,step) in Steps){
            if(!step.Routes.Split(' ').Contains(route)||StepScope(step)!=scope||step.Click&&!item.Enabled)continue;
            var r=step.Match;
            if(r.Id!=""&&item.Id!=r.Id)continue;
            if(r.Kind=="track"){
                if(item.Kind=="Кнопка"&&item.Label=="Действия")yield return tag;
                continue;
            }
            // A saved sound button carries no track type or identity. It can
            // establish a caption, never eligibility for either studio click.
            if(r.Kind=="sound"&&tag!="@УЛУЧШИТЬ_ЗВУЧАНИЕ")continue;
            bool role=r.Kind switch{
                "heading" or "text"=>item.Kind=="Раздел",
                "link"=>item.Kind=="Ссылка",
                "any" when r.Id=="promptField"=>item.Kind is "Поле" or "Поле ввода",
                _ when r.Scope=="tabs"=>item.Kind is "Вкладка" or "Кнопка",
                _=>item.Kind=="Кнопка"
            };
            if(!role)continue;
            var tab=EditorTab(tag);
            if(tab!=""&&state.Contains(" · ")&&state!=section+" · "+Steps[tab].Label)continue;
            // A thumbnail may contain the user's song title. Never identify
            // arbitrary captured text solely by a common final word.
            if(r.Css=="opt"?PresetCaption(item.Label,r):r.Names.Length==0?r.Id!="":r.Names.Any(n=>
                AcceptedCaption(n,item.Label,r.Prefix||r.Kind=="share")||
                r.Kind=="option"&&r.Css=="chip"&&OptionLabel(item.Label,n,false)))
                yield return tag;
        }
    }

    public static string TagFor(Seen item){
        if(item==null)return "";
        var matches=MatchingTags(item).Where(t=>t!="@НАВЕСТИ").ToArray();
        if(matches.Length==1)return matches[0];
        // A format card exposes both hover and click. Prefer its explicit
        // hover tag in the map. Never pick an arbitrary action by row order.
        var points=matches.Where(t=>!Steps[t].Click).ToArray();
        if(points.Length==1)return points[0];
        var hover="@ПОКАЗАТЬ "+item.Path+" | "+item.Label;
        return TextTools.HoverTag(hover)&&!item.Label.StartsWith("Без подписи №",StringComparison.Ordinal)?hover:"";
    }

    static void CheckTagBindings(Action<bool,string> check){
        static Seen Row(string path,string name,string state="",string id="",string kind="Кнопка")=>
            new("/webapp"+path,state,kind,name,id,false,true);
        static bool Only(Seen row,params string[] tags)=>MatchingTags(row).ToHashSet().SetEquals(tags);
        check(Only(Row("","Фото AI",kind:"Раздел"),"@ФОТО_AI")&&Only(Row("/","БЫСТРЫЙ ДОСТУП",kind:"Раздел"),"@БЫСТРЫЙ_ДОСТУП")&&
            Only(Row("/","Моя артист-страница"),"@АРТИСТ")&&Only(Row("/","Фотоконкурс ›",id:"contest"),"@ФОТОКОНКУРС"),
            "section headings are distinct from nearby buttons");
        var rules=Row("/","Правила конкурса","Фотоконкурс");
        check(Only(rules,"@ПРАВИЛА")&&Only(rules with{Kind="Раздел"})&&Only(rules with{State=""})&&
            Only(rules with{Kind="Раздел",Label="Отправить работу можно"},"@ДАТЫ")&&Only(rules with{Label="Назад"},"@КОНКУРС_НАЗАД")&&
            Only(rules with{State="Диалог",Label="Закрыть"})&&Only(rules with{Enabled=false}),
            "rules and deadline text need the correct role and contest dialog");
        var gift=Row("/songs","Песня в подарок","Как поделиться песней","scPage");
        check(Only(gift,"@ПОДАРОК","@НАВЕСТИ","@НАВЕСТИ_ПОДАРОК")&&TagFor(gift)=="@НАВЕСТИ_ПОДАРОК"&&
            Steps["@НАВЕСТИ"]==Steps["@НАВЕСТИ_ПОДАРОК"]&&!Steps["@НАВЕСТИ"].Click&&Only(gift with{State=TrackCaption})&&
            Only(gift with{Id="scStory"}),"legacy gift hover and explicit click stay distinct");
        check(Only(Row("/songs","✦ Улучшить звучание"),"@УЛУЧШИТЬ_ЗВУЧАНИЕ")&&Only(Row("/songs","Сравнить версии"))&&
            Only(Row("/songs","Сравнить версии",kind:"Раздел"))&&Only(Row("/songs","Закрыть",TrackCaption),"@ЗАКРЫТЬ_МЕНЮ")&&
            Only(Row("/songs","Закрыть"))&&Only(Row("/songs","Улучшить звучание за 1 алмаз")),
            "studio and menu bindings reject unrelated or paid captions");
        var open=Row("/artist","Открыть страницу",id:"apMgrOpen");
        check(Only(open,"@ОТКРЫТЬ_СТРАНИЦУ")&&!Steps["@ОТКРЫТЬ_СТРАНИЦУ"].Click&&Only(open with{Id="apFinalOpen"})&&
            Only(open with{Kind="Ссылка"})&&Only(open with{Label="Опубликовать страницу"}),
            "artist manager only, no wizard or publish");
        check(Only(Row("/","Чарты",kind:"Ссылка"),"@ЧАРТЫ")&&Only(Row("/","Чарты"))&&
            Only(Row("/","Чарты Лучшие треки недели"),"@ЧАРТЫ_НЕДЕЛИ")&&Only(Row("/","ЧартыЛучшие треки недели"),"@ЧАРТЫ_НЕДЕЛИ")&&
            Only(Row("/songs","Чарты Лучшие треки недели"))&&Steps["@ЧАРТЫ_НЕДЕЛИ"].Result==Steps["@ЧАРТЫ"].Result,
            "weekly chart tile requires its subtitle and uses the charts destination");
        var vinyl=Row("/share-editor","Винил","Песня в подарок · Форма");
        check(Only(vinyl,"@ВИНИЛ_ФОТО")&&Only(vinyl with{State="Страница песни · Дизайн"},"@ВИНИЛ")&&
            Only(vinyl with{State="Страница песни · Форма"})&&Only(vinyl with{State=""})&&
            Only(vinyl with{State="Песня в подарок · Текст"})&&Only(Row("/story-editor","Неон","Видео для сторис · Дизайн"))&&
            Only(Row("/share-editor","Клип","Страница песни · Дизайн")),
            "selected editor and tab disambiguate identical captions");
        check(ThumbnailCaption("Видео для сторис","PRIVATE Клип")=="Клип"&&
            ThumbnailCaption("Страница песни","PRIVATE 0:00 Винил")=="Винил"&&
            ThumbnailCaption("Страница песни","PRIVATE Клип")==""&&ThumbnailCaption("Песня в подарок","PRIVATE Винил")=="",
            "thumbnail observations strip private prefixes only in the correct editor");
        var voices=SpokenCatalog("*",true,true).ToList();
        check(voices.Any(v=>v.Tag=="@ФОТО_AI"&&!v.Click&&v.Name=="фото эй ай")&&
            !voices.Any(v=>v.Tag=="@ФОТО_AI"&&v.Name=="фотоконкурс"||v.Tag=="@БЫСТРЫЙ_ДОСТУП"&&v.Name=="артист страница")&&
            voices.Any(v=>v.Tag=="@ДАТЫ"&&v.Name=="даты конкурса")&&voices.Any(v=>v.Tag=="@ЧАРТЫ_НЕДЕЛИ"&&v.Name=="чарты недели"),
            "speech names preserve separate hover targets and chart meanings");
    }
}
