using System.IO;
using System.Windows.Automation;

namespace Studio;

static partial class ChromeDemo {
    // Only synthetic keys circulate between the speech decoder and the dispatcher.
    // UI data (including locally learned routes) is never interpreted as a selector.
    internal sealed record Choice(string Tag,string Label,int Rank,Seen Item=null,string Trail=null);
    internal sealed class ButtonScreen(Binding window,Uri url,int[] document,string scope){
        public readonly Binding Window=window;
        public readonly Uri Url=url;
        public readonly int[] Document=document;
        public readonly string Scope=scope;
        public readonly List<Seen> Rows=new();
        readonly Dictionary<(string,bool),Choice> choices=new();
        readonly HashSet<(string,bool)> conflicts=new();
        public void Offer(string name,bool click,Choice candidate){
            if(string.IsNullOrEmpty(name)||name.Length>85)return;
            var key=(name,click);
            if(choices.TryGetValue(key,out var prior)){
                if(prior.Rank>candidate.Rank)return;
                if(prior.Rank==candidate.Rank){
                    if(prior.Tag!=candidate.Tag||prior.Trail!=candidate.Trail||!ReferenceEquals(prior.Item,candidate.Item))
                        conflicts.Add(key);
                    return;
                }
            }
            conflicts.Remove(key);choices[key]=candidate;
        }
        public Choice Find(string name,bool click)=>conflicts.Contains((name,click))?null:choices.GetValueOrDefault((name,click));
        // Send only reviewed capabilities alongside the acoustic vocabulary.
        // A learned label or a local tab cannot grant a new destination.
        public string[] Names=>choices.Keys.Where(k=>!conflicts.Contains(k)).Select(k=>k.Item1).Distinct()
            .Concat(IntentRu.Endpoints.Where(e=>Find(e.Name,true)?.Tag==e.Tag).Select(e=>IntentRu.Marker+e.Tag)).ToArray();
        public string[] Examples(bool click)=>choices.Where(x=>x.Key.Item2==click&&!conflicts.Contains(x.Key))
            .OrderByDescending(x=>x.Value.Rank).Select(x=>x.Value.Label).Distinct().ToArray();
    }

    static string VoiceScope(List<Seen> rows){
        if(rows.Count==0)throw new IOException("Жду доступные кнопки. Проверь загрузку страницы.");
        if(rows.Any(e=>e.State is "Пополнение" or "Диалог"))
            throw new IOException("В Chrome открыто окно. Закрой его вручную и включи команды снова.");
        foreach(var scope in new[]{"Фотоконкурс","Как поделиться песней",TrackCaption})
            if(rows.Any(x=>x.State==scope))return scope;
        if(rows.Any(x=>x.State=="Студия звука"||SongsPage(x.Path)&&x.Label=="Позиция в отрывке"))return "studio";
        return "";
    }
    static string StepScope(Step step){
        var r=step.Match;
        if(r.Scope=="nyDialog")return "Фотоконкурс";
        if(r.Kind=="share"||r.Scope is "trackMenuModal" or "trackMenuList")return TrackCaption;
        if(r.Id is "scPage" or "scStory" or "scSimple")return "Как поделиться песней";
        return r.Css=="opt"||step.Result=="studioClosed"?"studio":"";
    }
    static bool SpeechLabel(Seen row)=>row.Enabled&&row.Kind is ("Кнопка" or "Кнопка с меню" or "Вкладка" or
        "Ссылка" or "Пункт меню" or "Раскрывающийся список" or "Переключатель" or "Вариант" or "Флажок")
        &&LearnedMap.SafeCaption(row.Label)&&!row.Label.StartsWith('#')&&!row.Label.EndsWith('…')&&row.Label.Length<=68;

    // The map can reveal short paths to structural panels. Never replay arbitrary
    // saved text, personal song menus, dialog chains or outbound links by voice.
    static IEnumerable<(string Name,string Trail)> MemoryPanels(IEnumerable<Seen> learned){
        foreach(var row in learned){
            if(!row.Enabled||!PublicTrail(row))continue;
            var parts=Parts(row.Trail);
            if(parts.Length is 0 or >5||parts.Any(k=>!k.StartsWith("D|",StringComparison.Ordinal)&&!k.StartsWith("T|",StringComparison.Ordinal)&&
                k is not ("@СОЗДАТЬ_ПЕСНЮ" or "@МЕДИА" or "@ПЕСНИ" or "@ГЕНЕРАЦИЯ_ВИДЕО" or "@МУЛЬТИК")))continue;
            for(int i=0;i<parts.Length;i++){
                if(parts[i].StartsWith('@'))continue;
                var label=EdgeTitle(parts[i]);
                if(label is "Создать" or "Меню" or "Ещё +" or "Подробнее" or "Все" or "Свернуть"||Risk.IsMatch(label))continue;
                yield return (label,string.Join('>',parts.Take(i+1)));
            }
        }
    }
    static void FillScreen(ButtonScreen screen,List<Seen> rows,bool track,bool instrument,IEnumerable<Seen> learned){
        string route=Route(screen.Url),scope=screen.Scope;
        screen.Rows.AddRange(rows);
        var available=SpokenCatalog(route,track,instrument).ToList();
        if(StudyRoute(screen.Url)&&route is not ("publish" or "releases")&&!available.Any(x=>x.Tag=="@ГЛАВНАЯ"))
            available.AddRange(SpokenCatalog("home",false,false).Where(x=>x.Tag=="@ГЛАВНАЯ"));
        foreach(var entry in available){
            var step=Steps[entry.Tag];
            if(StepScope(step)!=scope)continue;
            bool local=step.Routes.Split(' ').Contains(route);
            if(!local&&ReachedRoute(screen.Url,step.Result))continue;
            if(!local&&route is "create" or "publish" or "releases")continue;
            bool seen=local&&rows.Any(row=>OnScreen(row,step.Match)&&
                (step.Match.Kind!="link"||row.Kind=="Ссылка")&&
                (step.Match.Names.Length>0||step.Match.Id!=""));
            var choice=new Choice(entry.Tag,entry.Tag=="@ЧАРТЫ_НЕДЕЛИ"?"Чарты недели":step.Label,seen?50:local?30:20);
            screen.Offer(entry.Name,entry.Click,choice);
            // "Наведи" can also point to an ordinary navigation control, but
            // only on this page, without opening any prerequisites.
            if(entry.Click&&local)screen.Offer(entry.Name,false,choice with{Rank=22});
        }

        if(scope==""){
            foreach(var jump in ExtraJumps(screen.Url.AbsolutePath)){
                if(!rows.Any(x=>OnScreen(x,jump.Control))&&jump.Edge!="+instrument")continue;
                string label=EdgeTitle(jump.Edge);
                foreach(var name in PanelAliases(label))
                    screen.Offer(name,true,new Choice(jump.Edge,label,65));
            }
            if(route=="home"){
                foreach(var name in PanelAliases("Создать инструментал"))
                    screen.Offer(name,true,new Choice("+instrument","Создать инструментал",20));
                // Help the user get to a previously studied tab, only from Home.
                // A saved route cannot supply a new kind of click to Follow().
                foreach(var (label,trail) in MemoryPanels(learned).Distinct().Take(45))
                    foreach(var name in PanelAliases(label))
                        screen.Offer(name,true,new Choice("$trail",label,5,null,trail));
            }
            if(route is "publish" or "releases"&&rows.Any(e=>OnScreen(e,ExitWizard)))
                foreach(var name in new[]{"главная","главную","главная страница","главную страницу"})
                    screen.Offer(name,true,new Choice("+exit","Главная",65));
        }

        foreach(var row in rows.Where(SpeechLabel).OrderByDescending(x=>x.Shown).Take(180)){
            if(scope!=""&&row.State!=(scope=="studio"?"Студия звука":scope)||row.Label=="На главную"&&route is "publish" or "releases")continue;
            var panel=Capability(row);
            // No field contents. Keep a bounded local vocabulary on large pages.
            if(panel==null&&(!row.Shown||row.Label.Length>46||row.Label.Count(c=>c==' ')>5))continue;
            foreach(var name in PanelAliases(row.Label)){
                if(name is "на главную" or "все")continue;
                screen.Offer(name,false,new Choice("$hover",row.Label,15,row));
                if(panel!=null)screen.Offer(name,true,new Choice("$panel",row.Id=="modelTrigger"?"Выбор модели":row.Label=="Все"?"Все медиа":row.Label,60,row));
            }
        }
    }
    static List<Seen> CheckScreen(Page page,CancellationToken token){
        if(Search(page.Document,By(AutomationElement.IsPasswordProperty,true),token).Any(Visible))
            throw new IOException("Для управления сначала войди на сайт вручную.");
        var rows=Scan(page,token);
        token.ThrowIfCancellationRequested();
        return rows;
    }
    public static Task<ButtonScreen> ReadButtons(Binding b,string track,string instrument,Seen[] learned,CancellationToken token)=>Inspect(()=>{
        var page=MustStay(b,"");
        var rows=CheckScreen(page,token);
        var screen=new ButtonScreen(b,page.Url,page.Document.GetRuntimeId(),VoiceScope(rows));
        FillScreen(screen,rows,SafeTitle(track),SafeTitle(instrument),learned);
        if(screen.Names.Length==0)throw new IOException("Здесь пока нет доступных голосовых команд. Вернись на главную.");
        return screen;
    },token);

    static async Task OpenInstrument(Binding b,string path,CancellationToken token){
        if(path.TrimEnd('/')=="/webapp"){
            await RunOne("@ПЕСНИ","",b,token);path="/webapp/songs";
        }
        if(path!="/webapp/songs")throw new IOException("Открой раздел «Песни».");
        if(!await Available(b,path,NewInstrument,token)){
            const string key="D|createFab|Создать";
            if(!await ClickPanel(b,path,key,"toggle",false,token))throw new IOException("Проверь меню «Создать».");
            await Task.Delay(150,token);
        }
        await VisitControl(b,path,NewInstrument,"/webapp/create?mode=instrumental",token);
    }
    public static async Task<string> SpeakAsync(ButtonScreen screen,string name,bool click,string track,string instrument,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var chosen=screen.Find(name,click);
        if(chosen==null)throw new IOException(screen.Find(name,false)!=null
            ?"«"+name+"» доступно только для наведения. Скажи «Наведи на "+name+"»."
            :"Нет однозначной команды «"+name+"» на этой странице.");
        var b=screen.Window;
        string path=screen.Url.PathAndQuery;
        var tag=chosen.Tag;
        var live=await Inspect(()=>{
            var page=MustStay(b,path);
            GuardInput(page);
            if(page.Url!=screen.Url||!Automation.Compare(page.Document.GetRuntimeId(),screen.Document))
                throw new IOException("Вкладка сменилась. Включи команды заново.");
            var rows=CheckScreen(page,token);
            if(VoiceScope(rows)!=screen.Scope)throw new IOException("В Chrome сменилось меню. Команда отменена.");
            // A newly opened local tab with the same name must never steal a
            // previously recognised instruction (or cause a fallback to home).
            var current=new ButtonScreen(b,page.Url,screen.Document,screen.Scope);
            FillScreen(current,rows,SafeTitle(track),SafeTitle(instrument),[]);
            var fresh=current.Find(name,click);
            if(tag=="$trail"?fresh!=null:fresh?.Tag!=tag||fresh.Label!=chosen.Label||
                Capability(fresh.Item)!=Capability(chosen.Item))
                throw new IOException("Кнопки на экране изменились. Проверь страницу.");
            return page;
        },token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if(!click){
            if(tag=="$hover"){
                await PointAsync(b.Monitor,chosen.Item,token);
            }else{
                if(!Steps.ContainsKey(tag))throw new IOException("Нет цели для наведения.");
                var song=tag is "@ИНСТРУМЕНТАЛ" or "@СТУДИЯ_МУЗЫКА"?instrument:track;
                await RunOne(tag,song,b,token,true,live);
            }
            return "Указатель на «"+chosen.Label+"».";
        }
        if(tag=="$panel"){
            var panel=Capability(chosen.Item)??throw new IOException("Меню изменилось.");
            if(panel.Open&&panel.Group.StartsWith("tab:",StringComparison.Ordinal))return "Вкладка уже открыта.";
            bool collapse=chosen.Label is "Свернуть" or "Скрыть все жанры";
            if(!await ClickPanel(b,path,panel.Key,panel.Group,collapse,token))
                throw new IOException("Не удалось однозначно открыть «"+chosen.Label+"».");
            if(panel.Group!="link")await Task.Delay(165,token);
        }else if(tag=="$trail"){
            await Follow(b,chosen.Trail,"",token);
        }else if(tag=="+exit"){
            await VisitControl(b,path,ExitWizard,HomePath,token);
        }else if(tag=="+instrument"){
            await OpenInstrument(b,path,token);
        }else if(Steps.TryGetValue(tag,out var s)&&s.Click){
            return await RunBound(tag,tag=="@СТУДИЯ_МУЗЫКА"?instrument:track,b,live,token);
        }else{
            var jump=ExtraJumps(live.Url.AbsolutePath).SingleOrDefault(j=>j.Edge==tag)
                ??throw new IOException("Нет проверенного перехода.");
            await VisitControl(b,path,jump.Control,jump.Destination,token);
            if(CompactScreens.Contains(jump.Destination.Split('/').Last())){
                compactSource=await Inspect(()=>MustStay(b,jump.Destination),token);
                compactViaHub=tag.StartsWith("V|",StringComparison.Ordinal);
            }
        }
        return "Готово · "+chosen.Label;
    }

    public static void CheckCommandAudio(string folder,Action<bool,string> check){
        var home=new ButtonScreen(null,new Uri("https://easysong.ru/webapp/"),[],"");
        FillScreen(home,[],false,false,[]);
        foreach(var (file,bare,expected) in new (string File,bool Bare,string Expected)[]{
            ("open",false,"+все функции"),("point",false,"-песни"),("stop",false,""),("no",false,""),
            ("label",false,""),("label",true,"+песни")
        }){
            using var buttons=new ButtonListener(Voice.ModelInstance.Value,home.Names,bare);
            var results=new List<string>();
            var pcm=File.ReadAllBytes(Path.Combine(folder,file+".pcm"));
            using var reading=bare?null:Voice.Make(Voice.ModelInstance.Value,MatchRu.Words("Покажу раздел с песнями"));
            Voice.Decode(reading,pcm.Chunk(Voice.PacketBytes),true,()=>false,_=>{},(_,_)=>{},buttons,(name,click)=>{
                if(home.Find(name,click)==null)throw new IOException("No action for spoken result.");
                results.Add((click?"+":"-")+name);
            });
            check(string.Join(",",results)==expected,"local speech to button "+file+" bare="+bare+" result="+string.Join(",",results));
        }
    }
    static void CheckSpokenRoutes(Action<bool,string> check){
        var screen=new ButtonScreen(null,new Uri("https://easysong.ru/webapp/"),[],"");
        var hidden=new Seen("/webapp/create","","Кнопка","Пример","",false,true){Trail="@СОЗДАТЬ_ПЕСНЮ>D|sections|Разделы>T|hints|Подсказки"};
        FillScreen(screen,[new Seen(HomePath,"","Кнопка","Оплатить","pay",true,true),
            new Seen(HomePath,"","Кнопка","Удалить","erase",true,true)],false,false,[hidden]);
        var help=new ButtonScreen(null,new Uri("https://easysong.ru/webapp/help/home"),[],"");
        FillScreen(help,[],false,false,[]);
        check(help.Find("убрать вокал",true)==null&&help.Find("главная",true)?.Tag=="@ГЛАВНАЯ","help subpages cannot impersonate a command route");
        check(screen.Find("песни",true)?.Tag=="@ПЕСНИ"&&screen.Find("песни",false)!=null&&
            screen.Find("убрать вокал",true)?.Tag=="@УБРАТЬ_ВОКАЛ"&&screen.Find("создать инструментал",true)?.Tag=="+instrument",
            "direct speech, hover and implicit navigation");
        check(new IntentRu.Screen(new(screen.Names)).Match("переходим к песням")=="песни"&&
            new IntentRu.Screen(new(help.Names)).Match("переходим к песням")==null,
            "paraphrase cannot bypass current route");
        check(screen.Find("подсказки",true)?.Trail==hidden.Trail&&!MemoryPanels([hidden with{Trail="@ТРЕК>D|x|Подсказки"}]).Any(),
            "voice memory limited to public structural panels");
        check(screen.Find("удалить",true)==null&&screen.Find("оплатить",true)==null&&screen.Find("правила конкурса",true)==null&&
            screen.Find("скачать",true)==null&&screen.Find("публикация музыки",true)==null,"no voice action by caption or behind a modal");
        screen.Offer("тест",true,new Choice("a","один",10));
        screen.Offer("тест",true,new Choice("b","два",10));
        check(screen.Find("тест",true)==null&&!screen.Names.Contains("тест"),"no first-match fallback on ambiguity");
        check(VoiceScope([hidden with{State=TrackCaption}])==TrackCaption,"voice uses current dialog");
        check(VoiceScope([hidden with{Path="/webapp/songs",State="Студия звука",Label="Сравнить версии"}])=="studio",
            "version comparison without a slider blocks background voice commands");
    }
}
