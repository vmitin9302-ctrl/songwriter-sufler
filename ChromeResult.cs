using System.IO;
using System.Windows.Automation;
using E=System.Windows.Automation.AutomationElement;

namespace Studio;

static partial class ChromeDemo {
    // Check the page in place. Never scroll, navigate or touch a form in this
    // path. It is also called before planning after a presenter takes over.
    static bool AlreadyDone(Page page,Step step,string track,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(page==null||!step.Click||!ReadCurrent(page)||!IsExpected(page,step))return false;
        return EffectVisible(page,step,track,token,false);
    }

    static bool ActiveOption(E e){
        if(e==null||!e.Current.IsEnabled)return false;
        if(e.TryGetCurrentPattern(TogglePattern.Pattern,out var toggle))
            return ((TogglePattern)toggle).Current.ToggleState==ToggleState.On;
        if(e.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var selected))
            return ((SelectionItemPattern)selected).Current.IsSelected;
        return Css(e,"selected")||Css(e,"on")||Css(e,"active");
    }
    static bool ReadyDocument(Page page,CancellationToken token){
        if(!ReadCurrent(page)||!Visible(page.Document))return false;
        var controls=new OrCondition(By(E.ControlTypeProperty,ControlType.Button),By(E.ControlTypeProperty,ControlType.Hyperlink));
        return Search(page.Document,controls,token).Any(e=>Visible(e)&&e.Current.IsEnabled&&ContextOf(page,e,"",out _));
    }
    static bool StudioPresent(Page page,CancellationToken token)=>
        Search(page.Document,By(E.AutomationIdProperty,"sm"),token).Any(Visible)||
        Has(page,"Студийный звук")||Has(page,"Позиция в отрывке");

    static bool ContestPresent(Page page,CancellationToken token)=>
        Search(page.Document,By(E.AutomationIdProperty,"nyDialog"),token).Any(Visible);

    static bool InsideContest(Page page,string name,CancellationToken token)=>
        Search(page.Document,By(E.NameProperty,name),token).Any(e=>ContextOf(page,e,"nyDialog",out _));

    static bool GiftPreview(Page page)=>Route(page.Url)=="gift"&&Has(page,"К оформлению")&&Has(page,"Открытие подарка");
    static bool EditorReady(Page page,CancellationToken token){
        if(!EditorUrl(page.Url))return false;
        var key=Route(page.Url)=="gift"?"@ОТКРЫТИЕ":"@ДИЗАЙН";
        return OneTarget(page,Steps[key].Match,"",token)!=null;
    }
    static bool EditorChoice(Page page,Step step,CancellationToken token){
        if(!EditorUrl(page.Url))return false;
        if(step.Label=="К оформлению")return !Has(page,"К оформлению")&&Has(page,"Избранное")&&
            ActiveOption(OneTarget(page,Steps["@ОТКРЫТИЕ"].Match,"",token));
        if(step.Label=="Подобрать по фото"&&Has(page,"Палитра подобрана по фото"))return true;
        if(step.Label=="Открытие"&&GiftPreview(page))return true;
        var choice=OneTarget(page,step.Match,"",token);
        // selectK replaces the editor subtree. OneTarget checks the current
        // tab and miniature caption again before querying its selection.
        return ActiveOption(choice);
    }

    // The badge text is a sibling of song-main, before its play button.
    // Chromium may flatten both unnamed card groups into a list. In that
    // case only an adjacent badge in the same row is evidence.
    static bool InstrumentBadge(Page page,string track,CancellationToken token){
        if(!SafeTitle(track)||!SongsPage(page.Url.AbsolutePath))return false;
        var title=TrackItem(page,track,"title",token);
        if(title==null)return false;
        for(var p=ParentOf(title);p!=null&&!Same(p,page.Document);p=ParentOf(p)){
            if(ScopeIs(p,"songsList"))break;
            if(!Css(p,"song-card"))continue;
            return Search(p,By(E.NameProperty,"Инструментал"),token)
                .Any(e=>e.Current.ControlType==ControlType.Text&&!Same(title,e));
        }
        var filter=new OrCondition(By(E.ControlTypeProperty,ControlType.Button),By(E.ControlTypeProperty,ControlType.Text));
        var req=new CacheRequest();
        req.Add(E.ControlTypeProperty);req.Add(E.NameProperty);
        List<E> items;
        using(req.Activate())items=Search(page.Document,filter,token).ToList();
        int i=items.FindIndex(e=>e.Cached.Name==track&&Same(title,e));
        return i>=2&&items[i-1].Cached.ControlType==ControlType.Button&&items[i-1].Cached.Name is "Слушать" or "Пауза"&&
            items[i-2].Cached.ControlType==ControlType.Text&&items[i-2].Cached.Name=="Инструментал";
    }
    static bool InstrumentStep(Step step)=>step.Label==Steps["@СТУДИЯ_МУЗЫКА"].Label||step.Label==Steps["@ИНСТРУМЕНТАЛ"].Label;
    static void RequireTrackMode(Page page,Step step,string track,CancellationToken token){
        if(step.Match.Kind!="sound")return;
        if(InstrumentBadge(page,track,token)!=InstrumentStep(step))
            throw new IOException("Требуется ведущий. Проверь тип трека и отметку «Инструментал» в списке «Песни».");
    }
    // Chromium can append the active option's CSS checkmark and replace
    // the subtitle while the fragment loads. Keep every other suffix strict.
    static bool PresetCaption(string raw,Rule rule){
        string caption=CleanLabel(raw);
        if(caption.EndsWith("✓",StringComparison.Ordinal))caption=caption[..^1].TrimEnd();
        return rule.Css=="opt"&&rule.Names.Contains(caption);
    }
    static bool StudioMode(bool music,bool vocal,int count,bool master,bool original)=>
        original&&master&&vocal!=music&&count==(music?5:6);
    // In-memory only. A new or manually replaced studio must prove its mode
    // and exact track name again before any preset or close is targeted.
    sealed record StudioContext(Page Page,Step Open,string Track);
    static volatile StudioContext rememberedStudio;
    static void RememberStudio(Page page,Step step,string track){
        if(step.Result=="studio")rememberedStudio=new(page,step,track);
        else if(step.Result is "studioClosed" or "home" or "songs")rememberedStudio=null;
    }
    static void RequireStudioOwner(Page page,CancellationToken token){
        var owner=rememberedStudio;
        if(owner==null||!SamePage(page,owner.Page)||!StudioMatches(page,owner.Open,owner.Track,token))
            throw new IOException("Требуется действие ведущего. Проверь трек и вернись к реплике открытия студии.");
    }
    static bool StudioMatches(Page page,Step step,string track,CancellationToken token){
        if(!SafeTitle(track)||!SongsPage(page.Url.AbsolutePath)||!Has(page,"Студийный звук")||!Has(page,"Позиция в отрывке"))return false;
        var roots=Search(page.Document,By(E.AutomationIdProperty,"sm"),token).Where(Visible).ToList();
        Unique(roots.Count);
        var root=roots.SingleOrDefault()??page.Document;
        // DIV wrappers can disappear from the tree. Restrict the track title
        // to the studio deck following its close button, never the library.
        var req=new CacheRequest();
        req.Add(E.NameProperty);req.Add(E.ClassNameProperty);req.Add(E.ControlTypeProperty);
        List<E> controls;
        using(req.Activate())controls=Search(root,new OrCondition(By(E.ControlTypeProperty,ControlType.Button),
            By(E.ControlTypeProperty,ControlType.Text),By(E.NameProperty,"Позиция в отрывке")),token).ToList();
        int slider=controls.FindIndex(e=>e.Cached.Name=="Позиция в отрывке");
        if(slider<1)return false;
        int close=controls.FindLastIndex(slider,e=>e.Cached.Name=="✕"&&e.Cached.ControlType==ControlType.Button);
        if(close<0||!controls.Skip(close+1).Take(slider-close-1).Any(e=>e.Cached.ControlType==ControlType.Text&&e.Cached.Name==track))return false;
        var options=controls.Skip(slider+1).Where(e=>e.Cached.ControlType==ControlType.Button&&
            (e.Cached.ClassName??"").Split(' ').Contains("opt")).ToArray();
        bool HasOne(string key)=>options.Count(e=>PresetCaption(e.Cached.Name,Steps["@ВЫДЕЛИТЬ_"+key].Match))==1;
        bool music=InstrumentStep(step);
        if(!StudioMode(music,HasOne("ВОКАЛ"),options.Length,HasOne("МАСТЕРИНГ"),HasOne("ОРИГИНАЛ")))return false;
        if(!HasOne("БАС")||!HasOne("БАЛАНС")||!HasOne("ОБЪЁМ"))return false;
        return !options.Any(e=>e.Cached.Name.Contains(music?"Все четыре дорожки":"Сведение инструментов"));
    }

    static bool EffectVisible(Page page,Step step,string track,CancellationToken token,bool clicked){
        string result=step.Result;
        switch(result){
            case "editor":case "tab":return EditorChoice(page,step,token);
            case "studio":return StudioMatches(page,step,track,token);
            case "studioClosed":return !StudioPresent(page,token)&&ReadyDocument(page,token);
            case "contest":return ContestPresent(page,token)&&InsideContest(page,"Новый год моей мечты",token)&&
                InsideContest(page,"Правила конкурса",token)&&!InsideContest(page,"Как подтвердить заявку?",token);
            case "rules":return ContestPresent(page,token)&&InsideContest(page,"Как подтвердить заявку?",token)&&InsideContest(page,"Назад",token);
            case "closed":return !ContestPresent(page,token)&&ReadyDocument(page,token);
            case "track":return clicked?Has(page,TrackCaption):MatchesTrack(page,track,token);
            case "dismiss":return !Has(page,TrackCaption)&&!Has(page,"Как поделиться песней?")&&ReadyDocument(page,token);
            case "formats":return (clicked||MatchesTrack(page,track,token,true))&&
                Has(page,"Как поделиться песней?")&&!Has(page,TrackCaption)&&
                Search(page.Document,By(E.AutomationIdProperty,"scPage"),token).Any(Visible);
            case "story":case "simple":case "gift":return EditorReady(page,token);
            case "tools":return ToolsExpanded(page);
            case "home":return !ContestPresent(page,token)&&ReadyDocument(page,token);
            case "songs":return !StudioPresent(page,token)&&!Has(page,TrackCaption)&&!Has(page,"Как поделиться песней?")&&ReadyDocument(page,token);
            case "photo":return page.Url.Query=="?contest=1"&&ReadyDocument(page,token);
            default:return ReadyDocument(page,token);
        }
    }

    static string MissingReason(Page page,string action,Step step,string track,CancellationToken token){
        if(page==null)return "Превышено время ожидания окна Chrome.";
        if(step.Match.Kind=="sound"&&SongsPage(page.Url.AbsolutePath)){
            var title=TrackItem(page,track,"title",token);
            if(title==null)return InstrumentStep(step)
                ?"Цель не найдена. Открой «Песни» → «Минуса» или найди инструментал по точному названию."
                :"Цель не найдена. Найди исходную песню в загруженном списке и проверь название.";
            var sound=TrackItem(page,track,"sound",token);
            if(sound!=null&&CleanLabel(sound.Current.Name)=="Сравнить версии")
                return "Элемент недоступен. Выбрана обработанная копия. Нужен исходный трек с «Улучшить звучание».";
            return "Элемент недоступен. Убедись, что у исходного трека есть активная кнопка «Улучшить звучание».";
        }
        if(action=="@МОИ_РАБОТЫ"&&ContestPresent(page,token)&&InsideContest(page,"Новый год моей мечты",token)&&
           !InsideContest(page,"Выбрать из моих работ",token))
            return InsideContest(page,"Создать картинку",token)
                ?"Элемент недоступен. «Выбрать из моих работ» появляется при наличии доступных работ в период приёма."
                :"Элемент недоступен. Проверь приём работ и наличие подходящих изображений.";
        if(step.Match.Names.Length>0&&Search(page.Document,ByNames(step.Match.Names),token)
            .Any(e=>!e.Current.IsEnabled&&ContextOf(page,e,step.Match.Scope,out _)))
            return "Элемент недоступен. Кнопка «"+step.Label+"» отключена.";
        if(OneTarget(page,step.Match,track,token)!=null)
            return "Элемент недоступен. Цель «"+step.Label+"» перекрыта или находится вне видимой области.";
        return "Цель не найдена. Проверь раздел и доступность «"+step.Label+"».";
    }
    static void CheckResultLogic(Action<bool,string> check){
        var revision=PresenterControl.Revision;
        check(SameSelection(revision,"А","А",[1,2],[1,2])&&!SameSelection(revision,"А","А",[1,2],[1,3])&&
              !SameSelection(revision-1,"А","А",[1,2],[1,2])&&!SameSelection(revision,"А","Б",[1,2],[1,2])&&
              !SameSelection(revision,"А","А",[1,2],null),"changing a track, menu item or input generation invalidates anonymous selection");
        var option=Steps["@ВЫДЕЛИТЬ_МАСТЕРИНГ"].Match;
        check(PresetCaption("Мастеринг Сведение инструментов ✓",option)&&
            PresetCaption("МастерингВ подготовке✓",option)&&!PresetCaption("Мастеринг · списать 1 ✓",option),
            "preset can show its checkmark or preparation state, never a paid label");
        check(StudioMode(true,false,5,true,true)&&StudioMode(false,true,6,true,true)&&
            !StudioMode(true,true,6,true,true)&&!StudioMode(false,false,5,true,true)&&!StudioMode(true,false,5,false,true),
            "studio mode, original and mastering verified separately");
        check(InstrumentStep(Steps["@СТУДИЯ_МУЗЫКА"])&&InstrumentStep(Steps["@ИНСТРУМЕНТАЛ"])&&
            !InstrumentStep(Steps["@СТУДИЯ_ВОКАЛ"])&&!InstrumentStep(Steps["@УЛУЧШИТЬ_ЗВУЧАНИЕ"]),
            "instrumental and vocal track mode guards");
    }
}
