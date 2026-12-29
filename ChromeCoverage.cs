#if BROWSER_CHECK
using System.IO;
namespace Studio;
static partial class ChromeDemo {
    static async Task CheckAdditionalRoutes(Binding b,Action<string> log,string[] previous,CancellationToken token){
        // Enable the second fixture after the negative test for missing stems.
        await VisitControl(b,HomePath,new(["Тест навигации"],Id:"fixtureExpand",Css:"act"),"",token);
        await StableControls(b,HomePath,token,rows=>rows.Any(x=>x.Label=="Медиа"&&x.Kind=="Ссылка"));
        var covered=previous.Select(x=>"@"+x).ToHashSet();
        foreach(var row in File.ReadLines(Path.Combine(testRoot,"rehearsal.tsv"))){
            var p=row.Split(' ');
            if(p.Length==2&&p[1]!="screen")covered.Add(p[1]);
        }
        var additions="МЕДИА ТАРИФЫ ЗАРАБОТАТЬ СОЗДАТЬ_КАВЕР СТИХИ ОБРЕЗАТЬ_ПЕСНЮ ТОНАЛЬНОСТЬ КАРАОКЕ ВИДЕООБЛОЖКА СТЕМЫ ИЗОБРАЖЕНИЯ НОВОГОДНЯЯ_ОТКРЫТКА СТИКЕР ОТКРЫТКА_GIF ОТКРЫТКА_УЧИТЕЛЮ ОТКРЫТКА_ПАПЕ ОТКРЫТКА_БАБУШКЕ_И_ДЕДУШКЕ ОТКРЫТКА_ХЭЛЛОУИН ГЕНЕРАЦИЯ_ВИДЕО ВИДЕО_ДЕДА_МОРОЗА МУЛЬТИК ВИДЕОШАБЛОНЫ ОЖИВИТЬ_ФОТО НЕЙРОАВАТАР ПОЮЩЕЕ_ФОТО ОЖИВИТЬ_РИСУНОК СУБТИТРЫ ОЗВУЧИТЬ_ТЕКСТ МОИ_ТЕКСТЫ".Split(' ');
        using var sight=RehearsalSight.Begin(220);
        foreach(var name in additions){
            string tag="@"+name;
            log("EXTENDED "+tag);
            foreach(string action in new[]{tag,"@ГЛАВНАЯ"}){
                var observed=new RehearsalObservation();
                string expected=action==tag?Steps[tag].Result[5..]:HomePath;
                var result=await RunStationAsync(action,"",b,observed,token);
                await Inspect(()=>MustStay(b,expected),token);
                if(result==null||observed.Already||!observed.Clicked||observed.Evidence is "" or "Элемент найден"||observed.After=="")
                    throw new IOException("Missing proof for "+action+" at "+tag);
                await QuietDelay(165,b,token);
            }
            covered.Add(tag);
            log("EXTENDED OK "+tag);
        }
        if(!covered.SetEquals(Steps.Keys))throw new IOException("Incomplete trigger coverage");
        log("COVERAGE OK "+covered.Count+" distinct actions incl. "+additions.Length+" extended routes and returns");
    }
}
#endif
