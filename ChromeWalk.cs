using System.IO;
using System.Windows.Automation;
using System.Runtime.InteropServices;
using System.Diagnostics;
using E=System.Windows.Automation.AutomationElement;
namespace Studio;

static partial class ChromeDemo {
    public sealed record Discovery(int Index,int Total,string Title,string Status,List<Seen> Controls=null);
    public sealed record WalkSummary(int Opened,int Total,List<string> Missed);
    sealed record Visit(string Tag,string Title,string Destination);
    static Page compactSource;
    static readonly HashSet<string> CompactScreens=new(StringComparer.Ordinal){"pitch","subtitles","gif","voice","cartoon","greeting","neuroavatar"};
    static readonly HashSet<string> NestedVisit=new(StringComparer.Ordinal){
        "@ВСЕ_ФУНКЦИИ","@ГЛАВНАЯ","@ЗАКРЫТЬ_МЕНЮ","@ТРЕК","@ПОДЕЛИТЬСЯ","@ПОДАРОК","@СТОРИС","@СТРАНИЦА_ПЕСНИ",
        "@ФОТО","@ТЕКСТ","@ЦВЕТ","@ФОРМА","@ШРИФТ","@ЭФФЕКТЫ","@ВИЗУАЛИЗАТОР"
    };
    // No URLs or commands come from downloaded content, labels or the map file.
    static List<Visit> WalkStops(){
        var entries=new List<Visit>();
        foreach(string tag in ("ПЕСНИ МЕДИА ЧАРТЫ АРТИСТ СОЗДАТЬ_ПЕСНЮ СОЗДАТЬ_КАВЕР СТИХИ ОБРЕЗАТЬ_ПЕСНЮ УБРАТЬ_ВОКАЛ СТЕМЫ "+
            "КАРАОКЕ ВИДЕООБЛОЖКА КЛОНИРОВАТЬ_ГОЛОС ИЗОБРАЖЕНИЯ СТИКЕР НОВОГОДНЯЯ_ОТКРЫТКА ОТКРЫТКА_УЧИТЕЛЮ ОТКРЫТКА_ПАПЕ "+
            "ОТКРЫТКА_БАБУШКЕ_И_ДЕДУШКЕ ОТКРЫТКА_ХЭЛЛОУИН ГЕНЕРАЦИЯ_ВИДЕО ВИДЕОШАБЛОНЫ ОЖИВИТЬ_ФОТО ПОЮЩЕЕ_ФОТО ОЖИВИТЬ_РИСУНОК "+
            "МОИ_ТЕКСТЫ ТАРИФЫ ЗАРАБОТАТЬ ТОНАЛЬНОСТЬ ОТКРЫТКА_GIF ВИДЕО_ДЕДА_МОРОЗА МУЛЬТИК СУБТИТРЫ ОЗВУЧИТЬ_ТЕКСТ НЕЙРОАВАТАР").Split(' ')){
            var step=Steps["@"+tag];
            string dest=step.Result.StartsWith("goto:")?step.Result[5..]:"/webapp/"+step.Result;
            entries.Add(new("@"+tag,step.Label,dest));
        }
        return entries;
    }
    static bool ScreenMatch(Uri uri,string path)=>SameOriginRoute(uri)&&uri.PathAndQuery.TrimEnd('/')==path.TrimEnd('/');
    static Page MustStay(Binding b,string path){
        var page=Current(b);
        if(page==null||!FocusOk(b.H)||path!=""&&!ScreenMatch(page.Url,path))
            throw new IOException("Окно или адрес изменились. Вернись на главную в том же окне Chrome.");
        return page;
    }
    // A confirmed new page needs time to mount its controls. Poll until two
    // consecutive scans agree, with an upper limit for animated pages.
    static async Task<List<Seen>> StableControls(Binding b,string path,CancellationToken token){
        List<Seen> last=null;
        for(int i=0;i<6;i++){
            await Task.Delay(i==0?360:310,token).ConfigureAwait(false);
            try{
                var rows=await Inspect(()=>{
                    var page=MustStay(b,path);
                    if(Search(page.Document,By(E.IsPasswordProperty,true),token).Any(Visible))
                        throw new IOException("На странице требуется вход. Войди в аккаунт вручную.");
                    return Scan(page,token);
                },token).ConfigureAwait(false);
                if(rows.Count>0&&last!=null&&last.SequenceEqual(rows))return rows;
                last=rows;
            }catch(ElementNotAvailableException){last=null;}
        }
        return last??new();
    }
    static bool OnScreen(Seen row,Rule r)=>row.Enabled&&(r.Id==""||row.Id==r.Id)
        &&(r.Names.Length==0||r.Names.Any(n=>AcceptedCaption(n,row.Label,r.Prefix)));
    static async Task<bool> Available(Binding b,string path,Rule rule,CancellationToken token,string song="")=>
        await Inspect(()=>OneTarget(MustStay(b,path),rule,song,token)!=null,token).ConfigureAwait(false);

    // Short menus and catalogue links outside the speech command list. Check
    // the same node, origin and physical point again immediately before input.
    static async Task VisitControl(Binding b,string path,Rule rule,string destination,CancellationToken token){
        if(!await Busy.WaitAsync(0,token).ConfigureAwait(false))throw new IOException("Другое движение уже выполняется.");
        try{
            var target=await Inspect(()=>{
                var page=MustStay(b,path);
                var t=Find(page,rule,"",b.Monitor,true,token);
                if(t==null||!AtPoint(t,false)||!t.Item.Current.IsEnabled)throw new IOException("Элемент закрыт или недоступен.");
                return t;
            },token).ConfigureAwait(false);
            await MiniSkydive.AimAsync(target.Pt.X,target.Pt.Y,token).ConfigureAwait(false);
            await Task.Delay(100,token).ConfigureAwait(false);
            await Inspect(()=>{
                var page=MustStay(b,path);
                var t=Find(page,rule,"",b.Monitor,false,token);
                if(t==null||!SamePage(page,target.Page)||!Same(t.Item,target.Item)||target.Name!=t.Name||
                    !t.Item.Current.IsEnabled||!AtPoint(t,true))throw new IOException("Элемент изменился. Останавливаю изучение.");
                Click(t,token);return true;
            },token).ConfigureAwait(false);
            if(destination==""){await Task.Delay(240,token).ConfigureAwait(false);return;}
            var timer=Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<5200){
                await Task.Delay(210,token).ConfigureAwait(false);
                try{
                    if(await Inspect(()=>{
                        var p=Current(b);
                        if(p==null||!FocusOk(b.H))return false;
                        if(ScreenMatch(p.Url,destination))return true;
                        if(!ScreenMatch(p.Url,path))throw new IOException("Сайт открыл другой раздел. Проверь Chrome.");
                        return false;
                    },token).ConfigureAwait(false))return;
                }catch(ElementNotAvailableException){}
            }
            throw new IOException("Переход не подтверждён. Проверь Chrome.");
        }finally{Busy.Release();}
    }
    static readonly Rule CreateMenu=new(["Создать"],Id:"createFab",Css:"create-fab");
    static readonly Rule PhotoGallery=new(["Готовые шаблоны Фотосессии, фильмы, сериалы и игры с вами","Готовые шаблоны"],Id:"tplBanner",Css:"tplb");
    static readonly Rule VideoHub=new(["Создать видео Клипы, оживление и поющее фото","Создать видеоКлипы, оживление и поющее фото","Создать видео"],Css:"act");
    static Rule CompactBack(string route)=>new(["Назад"],"compactBack","backBtn","iconbtn");
    static async Task ReturnFromCompact(Binding b,string path,CancellationToken token){
        var name=path.Split('/').Last();
        if(!CompactScreens.Contains(name))throw new IOException("Неизвестный раздел.");
        // Only after a verified transition from home by this instance.
        if(name=="neuroavatar"){
            await VisitControl(b,path,CompactBack(name),"/webapp/video-hub",token);
            await RunOne("@ГЛАВНАЯ","",b,token);
        }else await VisitControl(b,path,CompactBack(name),"/webapp/",token);
    }

    public static Task<WalkSummary> ExploreAsync(Binding b,string song,Action<Discovery> update,CancellationToken token)=>
        Explore(b,song,WalkStops(),update,token);

    static async Task<WalkSummary> Explore(Binding b,string song,List<Visit> stops,Action<Discovery> update,CancellationToken token){
        const string home="/webapp/";
        int pos=0,total=stops.Count+1,opened=0;
        List<string> missed=new();
        string current="Главная";
        void Report(string status,List<Seen> rows=null){
            token.ThrowIfCancellationRequested();
            update(new Discovery(pos,total,current,status,rows));
        }
        async Task<List<Seen>> ReadHere(string path,string state=""){
            var rows=await StableControls(b,path,token).ConfigureAwait(false);
            if(state!="")rows=rows.Select(e=>e.State==""?e with{State=state}:e).ToList();
            Report("Считано элементов — "+rows.Count,rows);
            return rows;
        }
        async Task Go(string tag){
            if(!NestedVisit.Contains(tag)&&!stops.Any(v=>v.Tag==tag))throw new IOException("Такой переход не входит в изучение.");
            await RunOne(tag,song,b,token).ConfigureAwait(false);
        }
        pos=1;
        Report("Ищу главное меню");
        var initial=await ReadHere(home);
        if(!initial.Any(e=>e.Id is "toolsToggleBtn" or "createSongBtn"))throw new IOException("Открой главную страницу Сонграйтера после входа.");
        opened++;
        var menu=new List<Seen>(initial);
        if(initial.Any(e=>e.Id=="toolsToggleBtn"&&e.Enabled)){
            await Go("@ВСЕ_ФУНКЦИИ");
            menu=await ReadHere(home);
        }
        var visible=stops.Where(s=>menu.Any(e=>OnScreen(e,Steps[s.Tag].Match))).ToArray();
        foreach(var stop in stops){
            current=stop.Title;pos++;
            token.ThrowIfCancellationRequested();
            if(!visible.Contains(stop)){
                missed.Add(stop.Title);Report("Нет доступной кнопки");continue;
            }
            Report("Открываю раздел");
            await Inspect(()=>MustStay(b,home),token);
            if(UnderTools(stop.Tag))await Go("@ВСЕ_ФУНКЦИИ");
            if(!await Available(b,home,Steps[stop.Tag].Match,token)){
                missed.Add(stop.Title);Report("Сейчас недоступно");continue;
            }
            await Go(stop.Tag);
            string path=stop.Destination;
            string context=path.Contains('?')?stop.Title:"";
            var controls=await ReadHere(path,context);
            if(controls.Count>0)opened++;else missed.Add(stop.Title);
            if(stop.Tag=="@ПЕСНИ"){
                if(controls.Any(x=>x.Id=="createFab"&&x.Enabled)&&await Available(b,path,CreateMenu,token)){
                    if(!controls.Any(e=>e.Label=="Создать инструментал"&&e.Kind=="Пункт меню")){
                        await VisitControl(b,path,CreateMenu,"",token);
                        await ReadHere(path);
                        await VisitControl(b,path,CreateMenu,"",token);
                    }
                }
                if(SafeTitle(song)){
                    foreach(var format in new[]{"@ПОДАРОК","@СТОРИС","@СТРАНИЦА_ПЕСНИ"}){
                        Report("Проверяю формат · "+Steps[format].Label);
                        if(!await Inspect(()=>TrackItem(MustStay(b,path),song,"track",token)!=null,token)){
                            missed.Add("Не нашёл песню для редакторов");break;
                        }
                        await Go("@ТРЕК");await ReadHere(path);
                        if(!await Available(b,path,Steps["@ПОДЕЛИТЬСЯ"].Match,token,song)){
                            await Go("@ЗАКРЫТЬ_МЕНЮ");missed.Add("Меню оформления");break;
                        }
                        await Go("@ПОДЕЛИТЬСЯ");var choices=await ReadHere(path);
                        if(!choices.Any(x=>x.Enabled&&x.Id==Steps[format].Match.Id)){
                            await VisitControl(b,path,new(["Отмена"],Id:"scCancel"),"",token);
                            missed.Add(Steps[format].Label);continue;
                        }
                        await Go(format);
                        string editor=await Inspect(()=>MustStay(b,"").Url.PathAndQuery,token);
                        await ReadHere(editor);
                        foreach(string tab in new[]{"@ЦВЕТ","@ФОТО","@ТЕКСТ","@ЭФФЕКТЫ","@ФОРМА","@ШРИФТ","@ВИЗУАЛИЗАТОР"}){
                            if(!await Available(b,editor,Steps[tab].Match,token))continue;
                            await Go(tab);await ReadHere(editor);
                        }
                        await Go("@ПЕСНИ");await ReadHere(path);
                    }
                }
            }else if(stop.Tag=="@ИЗОБРАЖЕНИЯ"&&await Available(b,path,PhotoGallery,token)){
                await VisitControl(b,path,PhotoGallery,"/webapp/photo-styles",token);
                path="/webapp/photo-styles";await ReadHere(path);
            }else if(stop.Tag=="@МЕДИА"&&await Available(b,path,VideoHub,token)){
                await VisitControl(b,path,VideoHub,"/webapp/video-hub",token);
                path="/webapp/video-hub";await ReadHere(path);
            }
            Report("Возвращаюсь на главную");
            await Inspect(()=>MustStay(b,path),token);
            await Go("@ГЛАВНАЯ");
            await Task.Delay(440,token).ConfigureAwait(false);
        }
        return new WalkSummary(opened,total,missed);
    }
    static void CheckWalk(Action<bool,string> check){
        var stops=WalkStops();
        check(stops.Count>30&&stops.Select(s=>s.Destination).Distinct().Count()==stops.Count&&stops.All(v=>{
            var s=Steps[v.Tag];
            return s.Click&&s.Routes.Split(' ').Contains("home")&&Allowed("https://easysong.ru"+v.Destination,out _)
               &&(s.Result.StartsWith("goto:")||s.Result is "songs" or "artist" or "voice-clone");
        }),"walk limited to reviewed navigation routes");
        check(NestedVisit.All(k=>Steps[k].Click&&Steps[k].Result is "home" or "songs" or "track" or "formats" or "dismiss"
            or "tools" or "tab" or "gift" or "story" or "simple")&&
            !stops.Any(x=>x.Destination.Contains("song_id")||x.Destination.Contains("publish")||x.Destination.Contains("payment")),
            "walk never invokes a paid, file, playback or generation action");
    }
}
