#if BROWSER_CHECK
using System.Windows.Automation;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Studio;
// This file is excluded from the installed binary. Only inspect our fixture
// process, its temporary Chrome profile, and files in the CI test directory.
static partial class ChromeDemo {
    static string testRoot;
    public static async Task<string> TestBrowserAsync(CancellationToken token){
        testRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"fixtures"));
        var path=Path.Combine(testRoot,"home.html");
        if(!File.Exists(path))throw new FileNotFoundException("Missing browser fixtures");
        var exe=new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}
            .Select(dir=>Path.Combine(Environment.GetFolderPath(dir),"Google","Chrome","Application","chrome.exe")).First(File.Exists);
        var profile=Directory.CreateTempSubdirectory("SuflerTest-");
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        foreach(var a in new[]{"--user-data-dir="+profile.FullName,"--no-first-run","--no-default-browser-check","--disable-background-networking",
            "--disable-sync","--disable-component-update","--force-renderer-accessibility","--disable-webgl","--start-maximized","--app="+new Uri(path).AbsoluteUri})
            start.ArgumentList.Add(a);
        using var process=Process.Start(start)??throw new IOException("Cannot launch Chrome");
        void Log(string line)=>File.AppendAllText("smoke.txt",line+Environment.NewLine);
        Binding b=null;
        try{
            var watch=Stopwatch.StartNew();
            while(b==null&&watch.ElapsedMilliseconds<12000&&!process.HasExited){
                await Task.Delay(260,token).ConfigureAwait(false);
                try{
                    b=await Inspect(()=>{
                        var h=Windows(0,process.Id).FirstOrDefault(w=>Read(w)!=null);
                        return h==0?null:new Binding(MonitorFromWindow(h,0).ToInt64(),h,process.Id);
                    },token).ConfigureAwait(false);
                }catch(ElementNotAvailableException){}
            }
            if(b==null)throw new IOException("Chrome test window not found");
            await Task.Delay(600,token);
            var scan=await ScanBoundAsync(b,token);
            Log("Chrome control map: "+scan.Count);
            if(!scan.Any(i=>i.Id=="contest"))throw new IOException("Contest missing from scan.");
            if(!GetPhysicalCursorPos(out _)||GetForegroundWindow()==IntPtr.Zero)throw new IOException("No interactive desktop.");
            await PointAsync(b.Monitor,scan.First(i=>i.Id=="toolsToggleBtn"),token);
            Log("Chrome map hover OK");
            await RunAsync("@ПОКАЗАТЬ /webapp/ | Песни","",b,token);
            Log("Chrome voice map marker OK");
            foreach(var (tag,dest) in new[]{("@УБРАТЬ_ВОКАЛ","/webapp/split?tool=vocal"),
                ("@СОЗДАТЬ_ПЕСНЮ","/webapp/create"),("@ГЛАВНАЯ","/webapp/")}){
                Log("AUTO "+tag);
                await RunAsync(tag,"",b,token);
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
            var result=await Explore(b,"",stops,d=>{
                reports.Add(d);
                Log($"WALK {d.Index}/{d.Total} {d.Title} {d.Status}");
            },token);
            if(result.Opened!=4||result.Total!=5||!result.Missed.SequenceEqual([Steps["@СТЕМЫ"].Label]))
                throw new IOException("Walk must read home and three destinations, skipping missing stems.");
            if(!reports.Select(d=>d.Index).Distinct().SequenceEqual(Enumerable.Range(1,5))||
                !reports.Select(d=>d.Index).SequenceEqual(reports.Select(d=>d.Index).Order())||reports.Any(d=>d.Total!=5))
                throw new IOException("Walk progress incomplete or out of order.");
            var rows=reports.Where(d=>d.Controls!=null).SelectMany(d=>d.Controls).ToList();
            if(!new[]{"/webapp/","/webapp/songs","/webapp/create","/webapp/split"}.All(p=>rows.Any(e=>e.Path==p))
                ||!rows.Any(e=>e.Path=="/webapp/split"&&e.State==Steps["@УБРАТЬ_ВОКАЛ"].Label)
                ||!rows.Any(e=>e.Path=="/webapp/songs"&&e.Label=="Создать инструментал"))
                throw new IOException("Walk missed a screen, preset or song creation menu.");
            await Inspect(()=>MustStay(b,"/webapp/"),token);
            Log("Chrome automatic navigation, walk progress, menus, missing stop and cancellation OK");
            string[] sequence=("ФОТО_AI ФОТОКОНКУРС МОИ_РАБОТЫ ПРАВИЛА ДАТЫ ПРОГРЕСС ПОДТВЕРЖДЕНИЕ ЧЕСТНОСТЬ РЕЙТИНГ КОНКУРС_НАЗАД СОЗДАТЬ_КАРТИНКУ "+
                "КВАДРАТ МОДЕЛЬ ШАБЛОНЫ ОПИСАНИЕ ГЛАВНАЯ ФОТОКОНКУРС ЗАКРЫТЬ_КОНКУРС БЫСТРЫЙ_ДОСТУП АРТИСТ ПРОФИЛЬ ТРЕКИ_АРТИСТА ОТКРЫТЬ_СТРАНИЦУ "+
                "ПЕСНИ ТРЕК СКАЧАТЬ_НАВЕСТИ ЗАКРЫТЬ_МЕНЮ ТРЕК ПОДЕЛИТЬСЯ НАВЕСТИ_ПОДАРОК НАВЕСТИ_СТОРИС НАВЕСТИ_СТРАНИЦА ПОДАРОК "+
                "ФОТО ТЕКСТ ЦВЕТ ПАЛИТРА_1 ПОДОБРАТЬ_ПО_ФОТО ПАЛИТРА_3 ФОРМА КРУГ КВАДРАТ_ФОТО СЕРДЦЕ ОВАЛ ВИНИЛ_ФОТО POLAROID ШРИФТ РУКОПИСНЫЙ ДЕКОРАТИВНЫЙ ЭФФЕКТЫ БЕЗ_ЭФФЕКТА СНЕГ ДОЖДЬ ИСКРЫ ПЫЛЬ ЛЕПЕСТКИ СЕРДЕЧКИ ВИЗУАЛИЗАТОР ВОЛНА СТОЛБИКИ КОЛЬЦО ЭКВАЛАЙЗЕР ИЗБРАННОЕ_НАВЕСТИ ОТКРЫТИЕ КОНВЕРТ КОРОБКА ЗАНАВЕС ШАРЫ К_ОФОРМЛЕНИЮ ССЫЛКА_НАВЕСТИ "+
                "ПЕСНИ ТРЕК ПОДЕЛИТЬСЯ СТОРИС ДИЗАЙН КЛИП СТРОКИ ВИНИЛ ПЕСНИ ТРЕК ПОДЕЛИТЬСЯ СТРАНИЦА_ПЕСНИ ДИЗАЙН ВИНИЛ БИЛЕТ СТРОКИ НЕОН ПЕСНИ УЛУЧШИТЬ_ЗВУЧАНИЕ ИНСТРУМЕНТАЛ "+
                "СТУДИЯ_ВОКАЛ ВЫДЕЛИТЬ_ВОКАЛ ВЫДЕЛИТЬ_БАС ВЫДЕЛИТЬ_БАЛАНС ВЫДЕЛИТЬ_ОБЪЁМ ВЫДЕЛИТЬ_ОРИГИНАЛ ЗАКРЫТЬ_СТУДИЮ "+
                "СТУДИЯ_МУЗЫКА ВЫДЕЛИТЬ_МАСТЕРИНГ ЗАКРЫТЬ_СТУДИЮ ГЛАВНАЯ СОЗДАТЬ_ПЕСНЮ ГЛАВНАЯ ВСЕ_ФУНКЦИИ УБРАТЬ_ВОКАЛ ГЛАВНАЯ ПУБЛИКАЦИЯ ЗАГРУЗИТЬ_НАВЕСТИ МОИ_РЕЛИЗЫ_НАВЕСТИ ВСЕ_ФУНКЦИИ КЛОНИРОВАТЬ_ГОЛОС ПЕСНИ ГЛАВНАЯ").Split(' ');
            foreach(var tag in sequence){
                Log("STEP "+tag);
                await RunAsync("@"+tag,tag is "ИНСТРУМЕНТАЛ" or "СТУДИЯ_МУЗЫКА"?"Без вокала":"Проверка звука",b,token);
                await Task.Delay(180,token);
            }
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
}
#endif
