using System.Text.RegularExpressions;
using System.Windows.Automation;
using E=System.Windows.Automation.AutomationElement;

namespace Studio;

// Runs on the automation worker. This file only reads the accessibility tree,
// scrolls the matching item into view, and checks hit testing. It never invokes.
static partial class ChromeDemo {
    sealed record Rule(string[] Names,string Kind="button",string Id="",string Css="",string Scope="",bool Prefix=false);
    const string EditorCaption="Оформление песни", TrackCaption="Действия с треком";
    static string CleanLabel(string text)=>Regex.Replace(text??"",@"\s+"," ").Trim();
    static bool Css(E el,string key)=>(el.Current.ClassName??"").Split(' ',StringSplitOptions.RemoveEmptyEntries).Contains(key.TrimStart('.'));
    static bool ScopeIs(E e,string key)=>e.Current.AutomationId==key.TrimStart('#')||Css(e,key);
    static bool EditorUrl(Uri uri)=>uri.AbsolutePath.TrimEnd('/') is "/webapp/share-editor" or "/webapp/story-editor";

    // Chromium may concatenate adjacent text and subtitle spans. Allow only
    // the observed captions and counters, never arbitrary starts-with matches.
    static bool AcceptedCaption(string label,string raw,bool prefix){
        var name=CleanLabel(raw);
        if(label==name)return name.Length>0;
        if(!prefix||string.IsNullOrWhiteSpace(label)||!name.StartsWith(label,StringComparison.Ordinal))return false;
        var suffix=name[label.Length..].TrimStart();
        return label switch{
            "Моя артист-страница"=>suffix is "Публичная страница треков" or "Публичная страница ваших треков",
            "Поделиться песней"=>suffix is "NEW" or "new",
            "Песня в подарок"=>suffix=="Музыкальное письмо с анимацией открытия",
            "Страница песни"=>suffix=="Обложка, текст и плеер по ссылке",
            "Видео для сторис"=>suffix=="Вертикальный клип 9:16 с музыкой",
            "Фотоконкурс" or "Завершить голосование"=>suffix=="›",
            "Все функции"=>suffix=="Караоке, минус, обрезка и др.",
            "Клонировать голос"=>suffix is "Создайте Ваш голос для песен" or "Свой голос для песен",
            "Треки на странице"=>Regex.IsMatch(suffix,@"^\([0-9]+\)$"),
            "Мои релизы"=>Regex.IsMatch(suffix,@"^[0-9]+ релиз(?:а|ов)?(?: · доход [0-9][0-9 ]* ₽(?:, можно вывести)?)?$"),
            "✦ Улучшить звучание" or "Улучшить звучание"=>Regex.IsMatch(suffix,@"^(?:\([0-9]+\)|[0-9]+)$"),
            _=>false
        };
    }
    static bool OptionLabel(string name,string label,bool thumb){
        if(string.IsNullOrWhiteSpace(label))return false;
        name=CleanLabel(name);
        if(!name.EndsWith(label,StringComparison.Ordinal))return false;
        if(thumb)return label is "Винил" or "Билет" or "Строки" or "Неон" or "Клип";
        string mark=name[..^label.Length].Trim().Replace("\uFE0F","");
        if(mark=="♡")return label=="Конверт";
        return mark is "" or "○" or "❄" or "╱" or "✦" or "⋯" or "❀" or "♥"
            or "↺" or "▣" or "●" or "⬮" or "◉" or "Аа" or "≋" or "▂▅▇▃" or "◌" or "▥"
            or "✉" or "🎁" or "🎭" or "🎈" or "♫";
    }
    static E ParentOf(E el)=>TreeWalker.RawViewWalker.GetParent(el);
    // Reject foreign documents, including iframe ads and nested editor frames.
    // The UIA Document for a srcdoc can be unnamed. Its iframe wrapper owns
    // the accessible name, while the Document exposes the about:srcdoc URL.
    static bool ContextOf(Page page,E item,string scope,out E editor){
        editor=null;
        bool inScope=scope=="",namedFrame=false;
        E frameOwner=null;
        var node=item;
        for(int depth=0;node!=null&&depth<56;depth++,node=ParentOf(node)){
            if(Same(node,page.Document))return inScope&&(editor==null||namedFrame);
            var type=node.Current.ControlType;
            // Chromium represents a page dialog as UIA Window, and a single
            // iframe as two adjacent Documents (RootWebArea + frame owner).
            if(type==ControlType.Window&&node.Current.AutomationId!="nyDialog"&&node.Current.Name!=TrackCaption)return false;
            if(type==ControlType.Document){
                if(editor==null){
                    if(!EditorUrl(page.Url)||Value(node)!="about:srcdoc")return false;
                    editor=node;frameOwner=ParentOf(node);
                    namedFrame=CleanLabel(node.Current.Name)==EditorCaption||
                        frameOwner!=null&&CleanLabel(frameOwner.Current.Name)==EditorCaption;
                    if(!namedFrame)return false;
                }else if(frameOwner==null||!Same(frameOwner,node)||node.Current.AutomationId=="RootWebArea"
                    ||CleanLabel(node.Current.Name)!=EditorCaption)return false;
            }
            if(depth>0&&!inScope&&(ScopeIs(node,scope)||
                scope is "trackMenuModal" or "trackMenuList"&&node.Current.Name==TrackCaption&&(type==ControlType.Window||type==ControlType.Group)))inScope=true;
        }
        return false;
    }
    static Condition By(AutomationProperty property,object value)=>new PropertyCondition(property,value);
    static Condition ByNames(IEnumerable<string> names){
        var filters=names.Distinct().Select(n=>By(E.NameProperty,n)).ToArray();
        return filters.Length switch{0=>Condition.FalseCondition,1=>filters[0],_=>new OrCondition(filters)};
    }
    static IEnumerable<E> Search(E from,Condition filter,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var found=from.FindAll(TreeScope.Descendants,filter);
        foreach(E e in found){
            token.ThrowIfCancellationRequested();
            yield return e;
        }
    }
    static bool Has(Page page,string label){
        if(string.IsNullOrWhiteSpace(label))return false;
        return Search(page.Document,By(E.NameProperty,label),CancellationToken.None)
            .Any(e=>Visible(e)&&ContextOf(page,e,"",out _));
    }
    static bool InTrackMenu(E item){
        for(var p=ParentOf(item);p!=null&&p.Current.ControlType!=ControlType.Document;p=ParentOf(p))
            if(p.Current.AutomationId is "trackMenuList" or "trackMenuModal"||p.Current.Name==TrackCaption)return true;
        return false;
    }
    static bool UniqueEditorBack(E button,E editor,CancellationToken token){
        if(editor==null||!Visible(button)||button.Current.Name!=""||!Css(button,"circ")||Css(button,"back"))return false;
        var siblings=Search(editor,By(E.ControlTypeProperty,ControlType.Button),token).Take(2).ToList();
        if(siblings.Count!=2||!Same(siblings[0],button)||siblings[1].Current.Name!="Избранное"||!Visible(siblings[1]))return false;
        var left=button.Current.BoundingRectangle;var right=siblings[1].Current.BoundingRectangle;
        return left.Right<right.Left&&Math.Abs(left.Top-right.Top)<Math.Max(left.Height,right.Height)
            &&!Search(editor,By(E.NameProperty,"К оформлению"),token).Any(Visible);
    }
    static bool DesignContext(Page page,E item,string label,CancellationToken token){
        if(!ContextOf(page,item,"",out var editor)||editor==null||!Css(item,"thumb"))return false;
        string route=Route(page.Url);
        if(route is not ("simple" or "story"))return false;
        if(!ActiveOption(OneTarget(page,Steps["@ДИЗАЙН"].Match,"",token)))return false;
        // The miniature preceding its visible caption can expose a song
        // title, lyric, and playback position in the accessible button name.
        // Match by complete, ordered set of labels, never by index alone.
        string[] expected=route=="story"?["Клип","Строки","Винил"]:["Винил","Билет","Строки","Неон"];
        var buttons=Search(editor,By(E.ControlTypeProperty,ControlType.Button),token).Where(b=>Css(b,"thumb")).Take(5).ToArray();
        if(buttons.Length!=expected.Length)return false;
        for(int i=0;i<buttons.Length;i++){
            var e=buttons[i];
            if(!OptionLabel(e.Current.Name,expected[i],true)&&
               !Search(e,By(E.ControlTypeProperty,ControlType.Text),token).Any(t=>CleanLabel(t.Current.Name)==expected[i]))return false;
            if(Same(item,e)!=(expected[i]==label))return false;
        }
        return expected.Contains(label);
    }
    static bool Eligible(Page page,E item,Rule r,CancellationToken token){
        var type=item.Current.ControlType;
        if(type==ControlType.Document||type==ControlType.Window&&r.Kind!="any")return false;
        if(!item.Current.IsEnabled&&r.Kind is not ("any" or "heading" or "text"))return false;
        if(r.Id!=""&&item.Current.AutomationId!=r.Id.TrimStart('#'))return false;
        string raw=item.Current.Name??"";
        if(!ContextOf(page,item,r.Scope=="tabs"?"":r.Scope,out var editor))return false;
        if(r.Css!=""&&!Css(item,r.Css)){
            // Chromium sometimes omits an HTML class. A stable ID can still
            // identify a node, but a conflicting class must not be ignored.
            if(!string.IsNullOrEmpty(item.Current.ClassName)||r.Id=="")return false;
        }
        if(r.Kind=="editorBack")return type==ControlType.Button&&UniqueEditorBack(item,editor,token);
        if(r.Scope=="tabs"){
            if(editor==null||type!=ControlType.Button)return false;
            // Chrome flattens unnamed divs. Require the actual ordered tab strip
            // in the named editor, independent of the surrounding CSS container.
            var strip=Search(editor,By(E.ControlTypeProperty,ControlType.Button),token).Take(48).ToList();
            string[] labels=[Route(page.Url)=="gift"?"Открытие":"Дизайн","Цвет","Фото","Текст","Эффекты","Форма","Шрифт","Визуализатор"];
            int pos=strip.FindIndex(b=>Same(b,item))-Array.IndexOf(labels,raw);
            if(pos<0||pos+labels.Length>strip.Count||!strip.Skip(pos).Take(labels.Length).Select(b=>b.Current.Name).SequenceEqual(labels))return false;
        }
        if(r.Kind=="option"){
            bool thumb=Css(item,"thumb");
            return type==ControlType.Button&&editor!=null&&(thumb||Css(item,"chip"))
                &&r.Names.Any(n=>thumb?DesignContext(page,item,n,token):OptionLabel(raw,n,false));
        }
        if(r.Names.Length==0){
            if(r.Id=="")return false;
        }else if(r.Css=="opt"?!PresetCaption(raw,r):!r.Names.Any(n=>AcceptedCaption(n,raw,r.Prefix||r.Kind=="share")))return false;
        if(r.Kind!="any"&&item.Current.AutomationId is ("edSave" or "edPreview" or "edDelete" or "stCreate" or "apPubSwitch"
            or "apCreateBtn" or "apAddTrack" or "stDeleteLink" or "stRetryLink" or "stCopyLink" or "lmCopyBtn"
            or "stSaveGallery" or "stDownloadFile" or "stOpenLink"))return false;
        if(r.Kind=="compactBack"){
            if(!CompactScreens.Contains(Route(page.Url))||item.Current.AutomationId!="backBtn"||raw!="Назад"||!Css(item,"iconbtn"))return false;
            if(type==ControlType.Hyperlink)return Allowed(Value(item),out var destination)&&Route(destination) is "home" or "video-hub";
            return type==ControlType.Button||type==ControlType.Group||type==ControlType.Custom;
        }
        if(type==ControlType.Hyperlink){
            if(!Allowed(Value(item),out var uri)||!NavLinkMatches(raw,uri))return false;
            if(raw=="Песни"&&!SongsPage(uri.AbsolutePath)||raw=="Главная"&&uri.AbsolutePath.TrimEnd('/')!="/webapp")return false;
        }
        if(r.Kind is "button" or "share"&&type!=ControlType.Button)return false;
        if(r.Kind!="any"&&(Css(item,"danger")||Css(item,"is-disabled")))return false;
        return r.Kind switch{
            "menuChoice"=>type==ControlType.MenuItem&&Route(page.Url)=="songs"&&raw=="Создать инструментал"&&Css(item,"create-menu-row"),
            "button"=>true,
            "link"=>type==ControlType.Hyperlink,
            "text"=>type==ControlType.Text,
            "heading"=>type==ControlType.Text||type==ControlType.Group||type==ControlType.Custom||type==ControlType.Pane,
            "any"=>true,
            "share"=>AcceptedCaption("Поделиться песней",raw,true)&&InTrackMenu(item)
                &&(Css(item,"act-row")||string.IsNullOrEmpty(item.Current.ClassName)),
            _=>false
        };
    }
    static IEnumerable<E> Candidates(Page page,Rule r,CancellationToken token){
        Condition filter;
        if(r.Id!="")filter=By(E.AutomationIdProperty,r.Id.TrimStart('#'));
        else if(r.Kind=="editorBack")filter=new AndCondition(By(E.ControlTypeProperty,ControlType.Button),By(E.NameProperty,""));
        else if(r.Names.Length==0)yield break;
        else if(r.Css=="opt")filter=By(E.ControlTypeProperty,ControlType.Button);
        else if(r.Kind is "option" or "share"||r.Prefix)
            filter=r.Kind is "heading" or "any"?Condition.TrueCondition:
                By(E.ControlTypeProperty,r.Kind=="link"?ControlType.Hyperlink:r.Kind=="text"?ControlType.Text:ControlType.Button);
        else filter=ByNames(r.Names);
        foreach(var item in Search(page.Document,filter,token)){
            if(r.Css=="opt"&&!PresetCaption(item.Current.Name,r))continue;
            if(r.Css=="thumb"&&(!Css(item,"thumb")||
                !r.Names.Any(n=>OptionLabel(item.Current.Name,n,true)||
                    Search(item,By(E.NameProperty,n),token).Any(e=>e.Current.ControlType==ControlType.Text))))continue;
            if(r.Css!="thumb"&&(r.Kind is "option" or "share"||r.Prefix)&&r.Names.Length>0&&!r.Names.Any(n=>
                r.Kind=="option"?CleanLabel(item.Current.Name).EndsWith(n,StringComparison.Ordinal):
                AcceptedCaption(n,item.Current.Name,true)))continue;
            if(Eligible(page,item,r,token))yield return item;
        }
    }
    static bool SoundLabel(string label)=>AcceptedCaption("✦ Улучшить звучание",label,true)
        ||AcceptedCaption("Улучшить звучание",label,true)||CleanLabel(label)=="Сравнить версии";
    // Chrome may omit every non-semantic DIV including .song-card.
    // In the accessibility order each row starts with play, then its unique
    // title and menu. Never cross the next row or accept an unrelated button.
    static E FlatTrack(Page page,string track,string kind,CancellationToken token){
        var filter=new OrCondition(By(E.ControlTypeProperty,ControlType.Button),By(E.NameProperty,track));
        var req=new CacheRequest();
        req.Add(E.NameProperty);req.Add(E.ClassNameProperty);req.Add(E.ControlTypeProperty);
        List<E> nodes;
        using(req.Activate())nodes=Search(page.Document,filter,token).ToList();
        bool Lead(E e)=>e.Cached.ControlType==ControlType.Button&&
            (e.Cached.Name is "Слушать" or "Пауза"||e.Cached.Name=="Скачать"&&e.Cached.ClassName=="song-dl");
        var titles=nodes.Where(x=>x.Cached.Name==track&&x.Cached.ControlType==ControlType.Text).ToList();
        Unique(titles.Count);
        if(titles.Count!=1||!ContextOf(page,titles[0],"",out _))return null;
        int index=nodes.IndexOf(titles[0]);
        if(index<1||!Lead(nodes[index-1]))return null;
        var row=nodes.Skip(index+1).TakeWhile(e=>!Lead(e)).ToList();
        var menus=row.Where(e=>e.Cached.Name=="Действия"&&e.Cached.ClassName.Split(' ').Contains("song-menu")).ToList();
        if(menus.Count!=1)return null;
        var menu=menus[0];
        var play=nodes[index-1].Current.BoundingRectangle;
        var title=titles[0].Current.BoundingRectangle;
        var bounds=menu.Current.BoundingRectangle;
        if(title.IsEmpty||bounds.IsEmpty||play.IsEmpty||title.Left<play.Left||title.Left>=bounds.Left||
            title.Bottom<bounds.Top-12||title.Top>bounds.Bottom+12||play.Bottom<bounds.Top||play.Top>bounds.Bottom)return null;
        if(kind=="title")return titles[0];
        if(kind!="sound")return menu;
        var sounds=row.Skip(row.IndexOf(menu)+1).Where(e=>SoundLabel(e.Cached.Name)&&e.Cached.ClassName.Split(' ').Contains("soundbtn")).ToList();
        return sounds.Count==1?sounds[0]:null;
    }
    static E TrackItem(Page page,string track,string kind,CancellationToken token){
        if(!SongsPage(page.Url.AbsolutePath)||!SafeTitle(track))return null;
        List<(E title,E item)> rows=new();
        foreach(var title in Search(page.Document,By(E.NameProperty,track),token)){
            if(title.Current.ControlType!=ControlType.Text&&!Css(title,"song-title"))continue;
            if(!ContextOf(page,title,"",out _))continue;
            for(var p=ParentOf(title);p!=null&&!Same(p,page.Document);p=ParentOf(p)){
                token.ThrowIfCancellationRequested();
                if(p.Current.ControlType==ControlType.Document||ScopeIs(p,"songsList")||Css(p,"songs-list"))break;
                bool row=Css(p,"song-card")||kind!="sound"&&Css(p,"song-main");
                bool unnamed=string.IsNullOrWhiteSpace(p.Current.ClassName);
                if(!row&&!unnamed)continue;
                var buttons=Search(p,By(E.ControlTypeProperty,ControlType.Button),token).ToList();
                // A raw-tree group with precisely one menu and one play button
                // may stand in for the card when Chrome omits the CSS class.
                var menus=buttons.Where(e=>e.Current.Name=="Действия"&&
                    (Css(e,"song-menu")||string.IsNullOrEmpty(e.Current.ClassName))).ToList();
                if(!row&&(menus.Count!=1||buttons.Count(e=>e.Current.Name is "Слушать" or "Пауза")!=1
                    ||!ContextOf(page,title,"songsList",out _)))continue;
                if(menus.Count>1)Unique(menus.Count);
                if(menus.Count!=1)break;
                E item;
                if(kind=="sound"){
                    var sounds=buttons.Where(e=>SoundLabel(e.Current.Name)&&
                        (Css(e,"soundbtn")||string.IsNullOrEmpty(e.Current.ClassName))).ToList();
                    Unique(sounds.Count);
                    if(sounds.Count==0&&unnamed)continue;
                    item=sounds.SingleOrDefault();
                }else item=kind=="title"?title:menus[0];
                if(rows.Any(pair=>Same(pair.title,title)||Within(title,pair.title)||Within(pair.title,title)))break;
                rows.Add((title,item));Unique(rows.Count);break;
            }
        }
        var result=rows.Count==0?FlatTrack(page,track,kind,token):rows.SingleOrDefault().item;
        return result!=null&&result.Current.IsEnabled&&ContextOf(page,result,"",out _)&&!Css(result,"is-disabled")?result:null;
    }
    // The web app reuses the dialog and its title for different songs, but
    // rebuilds its action rows. A row identity and an uninterrupted input
    // generation link the dialog to the exact button used to open it.
    sealed record MenuOwner(Target Opener,string Track,long Revision,bool Formats,int[] Marker);
    static volatile MenuOwner activeTrack;
    internal static void ForgetMenu()=>activeTrack=null;
    static int[] MenuMarker(Page page,bool formats,CancellationToken token){
        if(formats){
            if(!Has(page,"Как поделиться песней?")||Has(page,TrackCaption))return null;
            var choice=Search(page.Document,By(E.AutomationIdProperty,"scPage"),token).Where(Visible).Take(2).ToArray();
            return choice.Length==1?choice[0].GetRuntimeId():null;
        }
        if(!Has(page,TrackCaption))return null;
        var actions=new OrCondition(By(E.ClassNameProperty,"act-row"),By(E.NameProperty,"Переименовать"),
            ByNames(Steps["@СКАЧАТЬ_НАВЕСТИ"].Match.Names));
        return Search(page.Document,actions,token)
            .FirstOrDefault(e=>e.Current.ControlType==ControlType.Button&&InTrackMenu(e))?.GetRuntimeId();
    }
    static bool SameSelection(long revision,string selected,string requested,int[] marker,int[] current)=>
        revision==PresenterControl.Revision&&selected==requested&&marker is {Length:>0}&&current!=null&&marker.SequenceEqual(current);
    static bool MatchesTrack(Page page,string track,CancellationToken token,bool formats=false){
        var saved=activeTrack;
        if(saved==null||saved.Formats!=formats||saved.Revision!=PresenterControl.Revision||
           !SamePage(page,saved.Opener.Page)||saved.Track!=track)return false;
        var again=TrackItem(page,track,"track",token);
        return again!=null&&Same(again,saved.Opener.Item)&&
            SameSelection(saved.Revision,saved.Track,track,saved.Marker,MenuMarker(page,formats,token))&&activeTrack==saved;
    }
    static MenuOwner CaptureOwner(Page page,Target clicked,string track,long revision,bool formats,CancellationToken token){
        var opener=formats?activeTrack?.Opener:clicked;
        var marker=MenuMarker(page,formats,token);
        if(marker is not {Length:>0}||opener==null||!SamePage(page,opener.Page)||revision!=PresenterControl.Revision)return null;
        return new MenuOwner(opener,track,revision,formats,marker);
    }
    static E OneTarget(Page page,Rule r,string track,CancellationToken token){
        if(r.Kind is "title" or "track" or "sound"){
            if(r.Kind=="track"&&Has(page,TrackCaption))return null;
            var row=TrackItem(page,track,r.Kind,token);
            if(row==null||r.Id!=""&&row.Current.AutomationId!=r.Id.TrimStart('#')||
                r.Css!=""&&!Css(row,r.Css)||r.Scope!=""&&!ContextOf(page,row,r.Scope,out _))return null;
            if(r.Names.Length!=0&&!r.Names.Any(n=>AcceptedCaption(n,row.Current.Name,r.Prefix)))return null;
            return row;
        }
        if(r.Kind=="share"&&!MatchesTrack(page,track,token))return null;
        List<E> choices=new();
        foreach(var candidate in Candidates(page,r,token)){
            // A single h1/h2 can be represented by both a Group and its
            // StaticText in the raw tree. Collapse only genuine descendants.
            if(r.Kind is "heading" or "text" or "any"){
                if(choices.Any(parent=>Within(candidate,parent)))continue;
                choices.RemoveAll(child=>Within(child,candidate));
            }
            choices.Add(candidate);
        }
        if(choices.Count>1&&r.Kind=="link"&&r.Names.Length==1&&r.Names[0] is "Главная" or "Песни" or "Медиа" or "Чарты" or "Тарифы" or "Заработать"){
            // Both responsive navigation bars can be exposed by Chromium.
            // A single visible link wins only when all destinations agree.
            var shown=choices.Where(Visible).ToList();
            if(shown.Count==1&&choices.All(e=>Value(e)==Value(shown[0])))return shown[0];
            // A desktop breadcrumb and navbar can be visible at the same time.
            // Only when both links point at the identical validated destination.
            if(shown.Count>1&&choices.All(e=>Value(e)==Value(shown[0]))&&shown.Count(e=>Css(e,"back-crumb"))==shown.Count-1)
                return shown.Single(e=>!Css(e,"back-crumb"));
        }
        Unique(choices.Count);
        return choices.SingleOrDefault();
    }
    static Target Position(Page page,E item,long monitor){
        if(item==null||!Visible(item))return null;
        var bounds=item.Current.BoundingRectangle;
        bounds.Intersect(page.Document.Current.BoundingRectangle);
        if(bounds.IsEmpty||bounds.Width<2||bounds.Height<2)return null;
        // Prefer the caption strip below a live miniature. If part of the
        // horizontal rail is clipped, probe the same button at other insets.
        // Each point must hit the target itself or a genuine descendant.
        bool thumbnail=EditorUrl(page.Url)&&Css(item,"thumb");
        var center=new XY((int)Math.Floor(bounds.Left+bounds.Width/2),(int)Math.Floor(bounds.Top+bounds.Height/2));
        if(MonitorFromPoint(center,0).ToInt64()!=monitor)return null;
        var target=new Target(page,item,item.Current.Name,center);
        if(thumbnail){
            foreach(var (x,y) in new[]{(.5,.9),(.5,.5),(.24,.88),(.76,.88)}){
                var point=new XY((int)(bounds.Left+bounds.Width*x),(int)(bounds.Top+bounds.Height*y));
                var probe=target with{Pt=point};
                if(MonitorFromPoint(point,0).ToInt64()==monitor&&AtPoint(probe,false))return probe;
            }
        }
        return target;
    }
    static Target Find(Page page,Rule r,string track,long monitor,bool scroll,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(page==null||monitor==0||r?.Names==null||!Allowed(Value(page.Document),out var current)||current!=page.Url)return null;
        var item=OneTarget(page,r,track,token);
        if(item==null)return null;
        var target=Position(page,item,monitor);
        if(!scroll||target!=null&&AtPoint(target,false))return target;
        // A blocked visible button is not a reason to manipulate another
        // window. Restrict scrolling to the same selected Chrome document.
        if(target!=null&&GetAncestor(WindowFromPoint(target.Pt),2)!=page.H)return null;
        // Scroll the specific node, including horizontal tabs, never the pointer
        // or the browser at large. Do not re-target a recycled virtual-list row.
        if(!item.TryGetCurrentPattern(ScrollItemPattern.Pattern,out var obj))return null;
        token.ThrowIfCancellationRequested();
        if(!Allowed(Value(page.Document),out var before)||before!=page.Url||!ContextOf(page,item,"",out _))return null;
        GuardInput(page);PresenterControl.Check();token.ThrowIfCancellationRequested();
        ((ScrollItemPattern)obj).ScrollIntoView();
        for(int i=0;i<5;i++){
            token.WaitHandle.WaitOne(85);token.ThrowIfCancellationRequested();
            var placed=Position(page,item,monitor);
            if(placed==null||!AtPoint(placed,false))continue;
            if(!Allowed(Value(page.Document),out var after)||after!=page.Url)return null;
            var fresh=OneTarget(page,r,track,token);
            return fresh!=null&&Same(fresh,item)?Position(page,fresh,monitor):null;
        }
        return null;
    }
    static bool AtPoint(Target t,bool cursor){
        var p=t.Pt;
        if(cursor){
            if(!GetPhysicalCursorPos(out var actual)||Math.Abs(actual.X-p.X)>3||Math.Abs(actual.Y-p.Y)>3)return false;
            p=actual;
        }
        if(GetAncestor(WindowFromPoint(p),2)!=t.Page.H||!Visible(t.Item)||
            !t.Item.Current.BoundingRectangle.Contains(p.Point)||!t.Page.Document.Current.BoundingRectangle.Contains(p.Point))return false;
        var hit=E.FromPoint(p.Point);
        bool matched=hit!=null&&Within(hit,t.Item,true);
#if BROWSER_CHECK
        if(!matched&&testRoot!=null)System.IO.File.AppendAllText("smoke.txt",$"HIT {t.Name} at {p.X},{p.Y} vs {hit?.Current.ControlType.ProgrammaticName} {hit?.Current.Name} {hit?.Current.BoundingRectangle} cursor={cursor}\n");
#endif
        return matched;
    }
    static void CheckFind(Action<bool,string> check){
        check(AcceptedCaption("Фотоконкурс","Фотоконкурс ›",true)
            &&AcceptedCaption("Видео для сторис","Видео для сторисВертикальный клип 9:16 с музыкой",true)
            &&AcceptedCaption("Все функции","Все функции Караоке, минус, обрезка и др.",true)
            &&AcceptedCaption("Мои релизы","Мои релизы 12 релизов",true)
            &&!AcceptedCaption("Мои релизы","Мои релизы 12 релизов оплатить",true)
            &&!AcceptedCaption("Песня в подарок","Песня в подарок и оплата",true),"strict labels with subtitles");
        check(OptionLabel("❄ Снег","Снег",false)&&OptionLabel("♥Сердце","Сердце",false)
            &&OptionLabel("Сонграйтер Песня Винил","Винил",true)&&OptionLabel("♫ Занавес","Занавес",false)
            &&OptionLabel("♡ Конверт","Конверт",false)&&!OptionLabel("♡ Шары","Шары",false)
            &&!OptionLabel("Отправить Сердце","Сердце",false)&&!OptionLabel("♥ Сердечки","Сердце",false),"editor option labels");
        check(SoundLabel("✦ Улучшить звучание")&&SoundLabel("Сравнить версии")
            &&!SoundLabel("Улучшить звучание за 1 алмаз"),"specific sound controls");
    }
}
