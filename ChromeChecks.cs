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
            string[] sequence=("ФОТО_AI ФОТОКОНКУРС ПРАВИЛА ДАТЫ ПОДТВЕРЖДЕНИЕ ЧЕСТНОСТЬ РЕЙТИНГ КОНКУРС_НАЗАД СОЗДАТЬ_КАРТИНКУ "+
                "КВАДРАТ МОДЕЛЬ ШАБЛОНЫ ОПИСАНИЕ ГЛАВНАЯ ФОТОКОНКУРС ЗАКРЫТЬ_КОНКУРС БЫСТРЫЙ_ДОСТУП АРТИСТ ПРОФИЛЬ "+
                "ПЕСНИ ТРЕК СКАЧАТЬ_НАВЕСТИ ЗАКРЫТЬ_МЕНЮ ТРЕК ПОДЕЛИТЬСЯ НАВЕСТИ_ПОДАРОК НАВЕСТИ_СТОРИС НАВЕСТИ_СТРАНИЦА ПОДАРОК "+
                "ФОТО ТЕКСТ ЦВЕТ ПАЛИТРА_1 ФОРМА СЕРДЦЕ ШРИФТ РУКОПИСНЫЙ ЭФФЕКТЫ СНЕГ ВИЗУАЛИЗАТОР ВОЛНА ОТКРЫТИЕ КОНВЕРТ ЗАНАВЕС К_ОФОРМЛЕНИЮ ССЫЛКА_НАВЕСТИ "+
                "ПЕСНИ ТРЕК ПОДЕЛИТЬСЯ СТОРИС ДИЗАЙН КЛИП ПЕСНИ ТРЕК ПОДЕЛИТЬСЯ СТРАНИЦА_ПЕСНИ ДИЗАЙН БИЛЕТ НЕОН ПЕСНИ УЛУЧШИТЬ_ЗВУЧАНИЕ ИНСТРУМЕНТАЛ "+
                "ГЛАВНАЯ ПУБЛИКАЦИЯ ЗАГРУЗИТЬ_НАВЕСТИ МОИ_РЕЛИЗЫ_НАВЕСТИ ВСЕ_ФУНКЦИИ").Split(' ');
            foreach(var tag in sequence){
                Log("STEP "+tag);
                await RunAsync("@"+tag,tag=="ИНСТРУМЕНТАЛ"?"Без вокала":"Проверка звука",b,token);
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
