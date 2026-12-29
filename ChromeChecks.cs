#if BROWSER_CHECK
using System.Windows.Automation;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Studio;
// This file is excluded from the installed binary. Only inspect our fixture
// process, its temporary Chrome profile, and files in the CI test directory.
static partial class ChromeDemo {
    static string testRoot;
    static readonly string[] ExpectedWalkScreens=["/webapp/","/webapp/songs","/webapp/create","/webapp/split"];
    static readonly string[] ExpectedNestedPath=["Главная","Разделы","Подсказки","Подробнее"];
    static readonly string[] ExpectedHelpPath=[..ExpectedNestedPath,"Справка"];
    public static async Task<string> TestBrowserAsync(CancellationToken token){
        // A cold Chrome profile may not expose the accessibility tree on
        // first launch. Retry startup only, never a click or a failed test.
        try{return await TestProfileAsync(false,token);}
        catch(TimeoutException e)when(e.Message=="Chrome test window not found"){
            File.AppendAllText("smoke.txt","Retrying Chrome startup with a fresh profile.\n");
            return await TestProfileAsync(true,token);
        }
    }
    static async Task<string> TestProfileAsync(bool tab,CancellationToken token){
        testRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"fixtures"));
        var path=Path.Combine(testRoot,"home.html");
        if(!File.Exists(path))throw new FileNotFoundException("Missing browser fixtures");
        var exe=new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}
            .Select(dir=>Path.Combine(Environment.GetFolderPath(dir),"Google","Chrome","Application","chrome.exe")).First(File.Exists);
        var profile=Directory.CreateTempSubdirectory("SuflerTest-");
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        foreach(var a in new[]{"--user-data-dir="+profile.FullName,"--no-first-run","--no-default-browser-check","--disable-background-networking",
            "--disable-sync","--disable-component-update","--force-renderer-accessibility","--disable-webgl","--start-maximized",(tab?"":"--app=")+new Uri(path).AbsoluteUri})
            start.ArgumentList.Add(a);
        using var process=Process.Start(start)??throw new IOException("Cannot launch Chrome");
        void Log(string line)=>File.AppendAllText("smoke.txt",line+Environment.NewLine);
        Binding b=null;
        try{
            using var pointer=MiniSkydive.Prepare();
            var watch=Stopwatch.StartNew();
            while(b==null&&watch.ElapsedMilliseconds<30000&&!process.HasExited){
                await Task.Delay(260,token).ConfigureAwait(false);
                try{
                    b=await Inspect(()=>{
                        var h=Windows(0,process.Id).FirstOrDefault(w=>Read(w)!=null);
                        return h==0?null:new Binding(MonitorFromWindow(h,0).ToInt64(),h,process.Id);
                    },token).ConfigureAwait(false);
                }catch(ElementNotAvailableException){}
            }
            if(b==null){
                Log($"Chrome startup timed out, elapsed={watch.ElapsedMilliseconds} ms, exited={process.HasExited}, windows={Windows(0,process.Id).Count}");
                throw new TimeoutException("Chrome test window not found");
            }
            await Task.Delay(600,token);
            var scan=await ScanBoundAsync(b,token);
            Log("Chrome control map: "+scan.Count);
            if(!scan.Any(i=>i.Id=="contest"))throw new IOException("Contest missing from scan.");
            if(!GetPhysicalCursorPos(out _)||GetForegroundWindow()==IntPtr.Zero)throw new IOException("No interactive desktop.");
            var beforePreview=MouseAnchor();
            await PreviewAsync("@ФОТОКОНКУРС","",b,token);
            await PreviewAsync("@ПЕСНИ","",b,token);
            if(!Near(beforePreview,MouseAnchor(),0)||predicted?.Tag!="@ПЕСНИ"||
                !await Inspect(()=>AtPoint(predicted.Target,false)&&!ToolsExpanded(MustStay(b,HomePath)),token))
                throw new IOException("Read-only preview changed the page or lost the visible button.");
            if(await ReadyForRetake("@СТУДИЯ_ВОКАЛ","Проверка звука",b,token))
                throw new IOException("Retake should not enter the studio or select a track.");
            Log("Visible and offscreen preview, retake refuses a different screen OK");
            await PointAsync(b.Monitor,scan.First(i=>i.Id=="toolsToggleBtn"),token);
            Log("Chrome map hover OK");
            using(var sight=RehearsalSight.Begin(300)){
                await RunStationAsync("@ПОКАЗАТЬ /webapp/ | Песни","",b,token);
                if(sight.Points!=1||sight.Clicks!=0)throw new IOException("Rehearsal hover count");
                Log("Rehearsal hover ring OK");
            }
            Log("Chrome voice map marker OK");
            async Task<ButtonScreen> Listen()=>await ReadButtons(b,"","",[],token);
            async Task Command(string name,bool click=true){
                var current=await Listen();
                Log("SPOKEN "+name+" => "+current.Find(name,click)?.Tag);
                await SpeakAsync(current,name,click,"","",token);
            }
            var original=await Listen();
            // Speech and navigation in one test: the recognizer must use
            // the same live controls and the actual offline model as the app.
            async Task AudioCommand(string file,bool bare,string expected){
                var current=await Listen();
                var folder=Path.GetDirectoryName(Environment.GetEnvironmentVariable("SUFLER_SPEECH_TEST"));
                var pcm=File.ReadAllBytes(Path.Combine(folder,file+".pcm"));
                using var decoder=new ButtonListener(Voice.ModelInstance.Value,current.Names,bare);
                var actions=new List<(string Name,bool Click)>();
                Voice.Decode(null,pcm.Chunk(Voice.PacketBytes),true,()=>false,_=>{},(_,_)=>{},decoder,(n,c)=>actions.Add((n,c)));
                var decision=string.Join(",",actions.Select(a=>(a.Click?"+":"-")+a.Name));
                if(decision!=expected)throw new IOException("Unexpected audio result for "+file+" "+decision);
                foreach(var action in actions)await SpeakAsync(current,action.Name,action.Click,"","",token);
                Log("PCM to Chrome OK "+file+" "+decision);
            }
            await AudioCommand("no",false,"");
            await AudioCommand("stop",false,"");
            await AudioCommand("point",false,"-песни");
            await Inspect(()=>MustStay(b,"/webapp/"),token);
            await AudioCommand("label",true,"+песни");
            await Inspect(()=>MustStay(b,"/webapp/songs"),token);
            var tracks=await TrackStatusAsync("Проверка звука","Нет такого трека",b,token);
            if(!tracks.Contains("название найдено")||!tracks.Contains("нет точного совпадения"))
                throw new IOException("Track preflight missed the known or missing row.");
            if(!await ReadyForRetake("@ПЕСНИ","",b,token))
                throw new IOException("Retake did not return to the checked home page.");
            await Inspect(()=>MustStay(b,HomePath),token);
            await PreviewAsync("@ПЕСНИ","",b,token);
            using(var sight=RehearsalSight.Begin(300)){
                await RunStationAsync("@ПЕСНИ","",b,token);
                if(sight.Points!=0||sight.Clicks!=1)throw new IOException("Rehearsal click count");
                Log("Rehearsal click ring OK");
            }
            await Inspect(()=>MustStay(b,"/webapp/songs"),token);
            Log("Read-only track preflight, last link reversal and prepared command OK");
            bool blocked=false;
            try{await SpeakAsync(original,"главная",true,"","",token);}
            catch(IOException){blocked=true;}
            if(!blocked)throw new IOException("Voice accepted command from stale page.");
            await Command("создать инструментал");
            await Inspect(()=>MustStay(b,"/webapp/create?mode=instrumental"),token);
            await Command("главная");
            await Command("мои релизы");
            await Inspect(()=>MustStay(b,"/webapp/releases"),token);
            await Command("главная");
            await Command("создать песню");
            await Command("разделы");
            await Command("подсказки");
            var panel=await Listen();
            if(panel.Find("подробнее",true)==null||panel.Find("удалить",true)!=null||panel.Find("оплатить",true)!=null)
                throw new IOException("Spoken structural panel check failed.");
            await Command("главная");
            await Command("фотоконкурс");
            await Command("правила конкурса");
            await Command("закрыть конкурс");
            await Inspect(()=>MustStay(b,"/webapp/"),token);
            Log("Chrome spoken commands, hover, instrument, releases, contest, tabs, stale page and blocked clicks OK");
            foreach(var (tag,dest) in new[]{("@УБРАТЬ_ВОКАЛ","/webapp/split?tool=vocal"),
                ("@СОЗДАТЬ_ПЕСНЮ","/webapp/create"),("@ГЛАВНАЯ","/webapp/")}){
                Log("AUTO "+tag);
                if(tag=="@УБРАТЬ_ВОКАЛ")await Command("убрать вокал");else await RunAsync(tag,"",b,token);
                await Task.Delay(220,token);
                await Inspect(()=>MustStay(b,dest),token);
            }
            var stops=WalkStops().Where(v=>new[]{"@ПЕСНИ","@СОЗДАТЬ_ПЕСНЮ","@УБРАТЬ_ВОКАЛ","@СТЕМЫ"}.Contains(v.Tag)).ToList();
            var reports=new List<Discovery>();
            using(var canceled=new CancellationTokenSource()){
                canceled.Cancel();
                try{
                    await Explore(b,"",stops,reports.Add,canceled.Token);
                    throw new IOException("Walk ignored prior cancellation.");
                }catch(OperationCanceledException) when(canceled.IsCancellationRequested){}
                if(reports.Count!=0)throw new IOException("Canceled walk reported progress.");
            }
            await Inspect(()=>MustStay(b,"/webapp/"),token);
            using(var stopAtHome=CancellationTokenSource.CreateLinkedTokenSource(token)){
                try{
                    await Explore(b,"",stops,d=>{if(d.Controls!=null)stopAtHome.Cancel();},stopAtHome.Token);
                    throw new IOException("Walk ignored cancellation after the first snapshot.");
                }catch(OperationCanceledException) when(stopAtHome.IsCancellationRequested){token.ThrowIfCancellationRequested();}
                if(await Inspect(()=>ToolsExpanded(MustStay(b,"/webapp/")),token))
                    throw new IOException("A canceled walk opened the tool grid.");
            }
            // Start with the user's grid already expanded. The stored route
            // must still work from a fresh home page with the grid collapsed.
            await RunAsync("@ВСЕ_ФУНКЦИИ","",b,token);
            var result=await Explore(b,"",stops,d=>{
                reports.Add(d);
                Log($"WALK {d.Index}/{d.Total} {d.Title} {d.Status}");
            },token,true);
            if(result.Opened<4||result.Total<5||result.Opened>=result.Total||
                !result.Missed.SequenceEqual([Steps["@СТЕМЫ"].Label]))
                throw new IOException("Walk must read home and three destinations, skipping missing stems.");
            var progress=reports.Select(d=>d.Index).ToArray();
            if(progress.Distinct().Count()<5||progress.First()!=1||!progress.SequenceEqual(progress.Order())||
                reports.Any(d=>d.Index>d.Total||d.Total<1)||reports[^1].Index!=reports[^1].Total)
                throw new IOException("Walk progress incomplete or out of order.");
            var rows=reports.Where(d=>d.Controls!=null).SelectMany(d=>d.Controls).ToList();
            var vocal=rows.Where(e=>e.Path=="/webapp/"&&OnScreen(e,Steps["@УБРАТЬ_ВОКАЛ"].Match)).ToArray();
            if(vocal.Length!=1||vocal[0].Trail!="@ВСЕ_ФУНКЦИИ"||
                !rows.Any(e=>e.Path=="/webapp/split"&&e.Trail=="@ВСЕ_ФУНКЦИИ>@УБРАТЬ_ВОКАЛ"))
                throw new IOException("An already expanded grid lost its reveal step.");
            if(!ExpectedWalkScreens.All(p=>rows.Any(e=>e.Path==p))
                ||!rows.Any(e=>e.Path=="/webapp/split"&&e.State==Steps["@УБРАТЬ_ВОКАЛ"].Label)
                ||!rows.Any(e=>e.Path=="/webapp/songs"&&e.Label=="Создать инструментал"))
                throw new IOException("Walk missed a screen, preset or song creation menu.");
            await Inspect(()=>MustStay(b,"/webapp/"),token);
            Log("Chrome automatic navigation, walk progress, menus, missing stop and cancellation OK");
            if(!rows.Any(e=>e.Path=="/webapp/publish"&&e.Label=="На главную")||
               !rows.Any(e=>e.Path=="/webapp/releases"&&e.Label=="На главную")||
               !rows.Any(e=>e.Path=="/webapp/create"&&e.State=="Создать инструментал"&&e.Label=="Пример инструментала"))
                throw new IOException("Missing nested instrumental preset or release wizard.");
            Log("Chrome instrumental mode, publish, releases and confirmed return home OK");
            await CheckDeepWalk(b,reports,rows,token);
            Log("Chrome nested disclosures, tab, help link cycle, saved route, verified hover and no unsafe clicks OK");
            await CheckPlayback(b,Log,token);
            string[] sequence=("ФОТО_AI ФОТОКОНКУРС МОИ_РАБОТЫ ПРАВИЛА ДАТЫ ПРОГРЕСС ПОДТВЕРЖДЕНИЕ ЧЕСТНОСТЬ РЕЙТИНГ КОНКУРС_НАЗАД СОЗДАТЬ_КАРТИНКУ "+
                "КВАДРАТ МОДЕЛЬ ШАБЛОНЫ ОПИСАНИЕ ГЛАВНАЯ ФОТОКОНКУРС ЗАКРЫТЬ_КОНКУРС БЫСТРЫЙ_ДОСТУП АРТИСТ ПРОФИЛЬ ТРЕКИ_АРТИСТА ОТКРЫТЬ_СТРАНИЦУ "+
                "ПЕСНИ ТРЕК СКАЧАТЬ_НАВЕСТИ ЗАКРЫТЬ_МЕНЮ ТРЕК ПОДЕЛИТЬСЯ НАВЕСТИ НАВЕСТИ_ПОДАРОК НАВЕСТИ_СТОРИС НАВЕСТИ_СТРАНИЦА ПОДАРОК "+
                "ФОТО ТЕКСТ ЦВЕТ ПАЛИТРА_1 ПОДОБРАТЬ_ПО_ФОТО ПАЛИТРА_3 ФОРМА КРУГ КВАДРАТ_ФОТО СЕРДЦЕ ОВАЛ ВИНИЛ_ФОТО POLAROID ШРИФТ РУКОПИСНЫЙ ДЕКОРАТИВНЫЙ ЭФФЕКТЫ БЕЗ_ЭФФЕКТА СНЕГ ДОЖДЬ ИСКРЫ ПЫЛЬ ЛЕПЕСТКИ СЕРДЕЧКИ ВИЗУАЛИЗАТОР ВОЛНА СТОЛБИКИ КОЛЬЦО ЭКВАЛАЙЗЕР ИЗБРАННОЕ_НАВЕСТИ ОТКРЫТИЕ КОНВЕРТ КОРОБКА ЗАНАВЕС ШАРЫ К_ОФОРМЛЕНИЮ ССЫЛКА_НАВЕСТИ "+
                "ПЕСНИ ТРЕК ПОДЕЛИТЬСЯ СТОРИС ДИЗАЙН КЛИП СТРОКИ ВИНИЛ ПЕСНИ ТРЕК ПОДЕЛИТЬСЯ СТРАНИЦА_ПЕСНИ ДИЗАЙН ВИНИЛ БИЛЕТ СТРОКИ НЕОН ПЕСНИ УЛУЧШИТЬ_ЗВУЧАНИЕ ИНСТРУМЕНТАЛ "+
                "СТУДИЯ_ВОКАЛ ВЫДЕЛИТЬ_ВОКАЛ ВЫДЕЛИТЬ_БАС ВЫДЕЛИТЬ_БАЛАНС ВЫДЕЛИТЬ_ОБЪЁМ ВЫДЕЛИТЬ_ОРИГИНАЛ ЗАКРЫТЬ_СТУДИЮ "+
                "СТУДИЯ_МУЗЫКА ВЫДЕЛИТЬ_МАСТЕРИНГ ЗАКРЫТЬ_СТУДИЮ ГЛАВНАЯ СОЗДАТЬ_ПЕСНЮ ГЛАВНАЯ ВСЕ_ФУНКЦИИ УБРАТЬ_ВОКАЛ ГЛАВНАЯ ПУБЛИКАЦИЯ ЗАГРУЗИТЬ_НАВЕСТИ МОИ_РЕЛИЗЫ_НАВЕСТИ ВСЕ_ФУНКЦИИ КЛОНИРОВАТЬ_ГОЛОС ПЕСНИ ГЛАВНАЯ ЧАРТЫ_НЕДЕЛИ ГЛАВНАЯ ЧАРТЫ ГЛАВНАЯ").Split(' ');
            ResetForRehearsal();
            using(var sight=RehearsalSight.Begin(230)){
                foreach(var tag in sequence){
                    Log("STEP "+tag);
                    var r=await RunStationAsync("@"+tag,tag is "ИНСТРУМЕНТАЛ" or "СТУДИЯ_МУЗЫКА"?"Без вокала":"Проверка звука",b,token);
                    if(r==null)throw new IOException("Missing fixture button "+tag);
                    await QuietDelay(190,b,token);
                }
                Log($"Rehearsal in Chrome OK {sequence.Length} steps, {sight.Points} hovers, {sight.Clicks} click rings");
            }
            using(var sight=RehearsalSight.Begin(450)){
                foreach(var tag in new[]{"@БЫСТРЫЙ_ДОСТУП","@ПЕСНИ","@ГЛАВНАЯ"}){
                    await RunStationAsync(tag,"",b,token);
                    await QuietDelay(350,b,token);
                }
                await Inspect(()=>MustStay(b,HomePath),token);
                if(sight.Points!=1||sight.Clicks!=2)throw new IOException("Incorrect quick rehearsal");
                Log("Rehearsal quick test OK - one hover, two clicks, back home");
            }
            await CheckAdditionalRoutes(b,Log,sequence,token);
            return "Chrome + MiniSkydive pointer, focus, map, scroll, click and navigation OK "+sequence.Length;
        }catch{
            if(b!=null)try{
                await Inspect(()=>{
                    if(!Chrome(b.H,b.Monitor,process.Id))return false;
                    var page=Current(b);
                    if(page==null){Log("No test document");return false;}
                    Log("DEBUG "+Route(page.Url)+" focus="+FocusOk(b.H));
                    var elements=page.Document.FindAll(TreeScope.Descendants,Condition.TrueCondition);
                    foreach(AutomationElement el in elements.Cast<AutomationElement>().Take(100)){
                        var c=el.Current;
                        if(c.ControlType==ControlType.Document)Log("Document value "+Value(el));
                        Log($"UIA {c.ControlType.ProgrammaticName} #{c.AutomationId} .{c.ClassName} [{c.Name}] {c.BoundingRectangle} off={c.IsOffscreen} scroll={el.TryGetCurrentPattern(ScrollItemPattern.Pattern,out _)}");
                    }
                    return true;
                },token);
            }catch{}
            throw;
        }finally{
            if(!process.HasExited){
                process.CloseMainWindow();
                if(!process.WaitForExit(2500)&&!process.HasExited)process.Kill(true);
            }
            try{profile.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    static async Task CheckDeepWalk(Binding b,List<Discovery> reports,List<Seen> rows,CancellationToken token){
        var homeScan=await ScanBoundAsync(b,token);
        var observed=HomeObservations(homeScan);
        if(!observed.Any(r=>r.Trail==""&&r.Shown&&r.Kind=="Ссылка"&&r.Label=="Песни")||
            homeScan.Any(r=>r.Trail!=null)||observed.Any(r=>r.Trail!=null&&(!r.Shown||!r.Enabled)))
            throw new IOException("Automatic home observation misclassified live controls.");
        File.AppendAllText("smoke.txt","Chrome manual home observations and untouched UIA identities OK\n");
        const string path="/webapp/create", label="Проверить пример";
        // /create and /create?mode=instrumental share a path and DOM. Use
        // the route leading from the song tile, never an identically named control.
        bool MainRoute(Seen e)=>TrailTitle(e).Contains(Steps["@СОЗДАТЬ_ПЕСНЮ"].Label,StringComparison.OrdinalIgnoreCase);
        var states=reports.Where(d=>d.Controls?.Any(e=>e.Path==path&&MainRoute(e))==true).Select(d=>d.Controls).ToList();
        bool HasButton(List<Seen> state,string id,string name)=>state.Any(e=>e.Id==id&&e.Label==name&&e.Enabled);
        if(states.Count<4||!HasButton(states[0],"sectionsButton","Разделы")||
            !HasButton(states[0],"payButton","Оплатить")||!HasButton(states[0],"deleteButton","Удалить")||
            states[0].Any(e=>e.Id is "hintsTab" or "detailsButton" or "checkExample" or "manualLink"))
            throw new IOException("Create page did not start with collapsed sections and both click traps.");
        int tabs=states.FindIndex(s=>HasButton(s,"overviewTab","Обзор")&&HasButton(s,"hintsTab","Подсказки"));
        int hints=states.FindIndex(s=>HasButton(s,"detailsButton","Подробнее"));
        int details=states.FindIndex(s=>HasButton(s,"checkExample",label));
        if(tabs<1||hints<=tabs||details<=hints||!states[details].Any(e=>e.Id=="manualLink"&&e.Label=="Справка"&&e.Kind=="Ссылка"))
            throw new IOException("Missing nested tab or disclosure state on create page.");
        if(states.Skip(1).Any(snapshot=>snapshot.Any(e=>e.Id=="sectionsButton"))||
            states.Skip(tabs+1).Any(snapshot=>snapshot.Any(e=>e.Id=="hintsTab")))
            throw new IOException("A nested menu incorrectly adopted its parent's controls.");
        var item=states[details].Single(e=>e.Id=="checkExample"&&MainRoute(e));
        var title=TrailTitle(item);
        var tag=TrailTag(item);
        if(string.IsNullOrEmpty(item.Trail)||!Regex.IsMatch(tag,@"\A@МАРШРУТ [0-9A-F]{16}\z")||
            title.Contains(label)||!ExpectedNestedPath.All(s=>title.Contains(s,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Nested target lacks its replay tag or readable route.");
        const string helpPath="/webapp/help";
        var help=reports.Where(d=>d.Controls?.Any(e=>e.Path==helpPath)==true).ToList();
        if(help.Count!=1||!help[0].Controls.Any(e=>e.Kind=="Ссылка"&&e.Label=="Справка")||
            !help[0].Controls.Any(e=>e.Kind=="Ссылка"&&e.Label=="Главная"))
            throw new IOException("Help must be read just once despite the self-link.");
        var contents=help[0].Controls.Single(e=>e.Path==helpPath&&e.Label=="Оглавление"&&e.Kind=="Кнопка");
        var helpTitle=TrailTitle(contents);
        if(!MainRoute(contents)||string.IsNullOrEmpty(contents.Trail)||helpTitle.Contains(contents.Label)||
            !ExpectedHelpPath.All(s=>helpTitle.Contains(s,StringComparison.OrdinalIgnoreCase))||
            helpTitle.IndexOf("Справка",StringComparison.OrdinalIgnoreCase)<helpTitle.IndexOf("Подробнее",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Help target lost the route through the nested link.");
        var dir=Directory.CreateTempSubdirectory("SuflerReplay-");
        Seen saved;
        try{
            new LearnedMap(dir.FullName).Save(rows,token);
            saved=new LearnedMap(dir.FullName).Load().FirstOrDefault(e=>e.Path==path&&e.Id==item.Id&&e.Label==label&&e.Trail==item.Trail);
            if(saved==null||saved.Shown||TrailTag(saved)!=tag||TrailTitle(saved)!=title)
                throw new IOException("Saved map lost a nested control, its route or stable tag.");
        }finally{dir.Delete(true);}
        var menu=rows.First(r=>r.Label=="Создать инструментал"&&r.Trail!=null);
        if(TrailTitle(menu)!="Главная → Песни → Создать"||!PublicTrail(menu)||
            menu.Id!=""||menu.State!="Создать"||menu.Trail!="@ПЕСНИ>D|createFab|Создать")
            throw new IOException("Unexpected path to the song menu.");
        var shared=menu with{Trail=null,State=""};
        var inside=shared with{State=TrackCaption};
        var dialog=MapExposure([shared,inside],"@ПЕСНИ>@ТРЕК",TrackCaption,null,token,out _);
        var duplicate=MapExposure([shared,shared],menu.Trail,menu.State,null,token,out _);
        if(dialog.Count!=1||dialog[0].State!=TrackCaption||duplicate.Count!=2||duplicate.Any(e=>e.Trail!=null))
            throw new IOException("Occluded or ambiguous controls must not receive routes.");
        await ReplayBoundAsync(b,menu,"",token);
        if(!await Inspect(()=>{
            var p=MustStay(b,"/webapp/songs");
            var option=Find(p,NewInstrument,"",b.Monitor,false,token);
            return option!=null&&AtPoint(option,true);
        },token))throw new IOException("The instrumental menu target did not receive the pointer.");
        File.AppendAllText("smoke.txt","Chrome menu route Главная → Песни → Создать → Создать инструментал OK\n");
        await RunAsync("@ГЛАВНАЯ","",b,token);
        await ReplayBoundAsync(b,saved,"",token);
        await Task.Delay(240,token);
        var hovering=await Inspect(()=>{
            var page=MustStay(b,path);
            var target=Find(page,new Rule([label],Id:"checkExample"),"",b.Monitor,false,token);
            return target!=null&&AtPoint(target,true);
        },token);
        if(!hovering)throw new IOException("Replay did not leave the real pointer over the nested button.");
        await RunAsync("@ГЛАВНАЯ","",b,token);
        await Task.Delay(220,token);
        await Inspect(()=>MustStay(b,"/webapp/"),token);
    }
}
#endif
