using System.IO;
using System.Windows.Automation;
namespace Studio;
static partial class ChromeDemo {
    public static Task<Binding> ConnectRehearsalAsync(long monitor,bool home,string tag,CancellationToken token)=>Inspect(()=>{
        var page=Discover(monitor,TextTools.HoverTag(tag));
        if(home&&Route(page.Url)!="home")throw new IOException("Открой главную страницу Сонграйтера для начала обзора.");
        return new Binding(monitor,page.H,page.Pid);
    },token);
    public static void ResetForRehearsal(){
        rememberedStudio=null;
        activeTrack=null;compactSource=null;compactViaHub=false;lastPassage=null;
        Interlocked.Increment(ref prediction);Volatile.Write(ref predicted,null);
    }
    public static async Task<string> RunStationAsync(string tag,string track,Binding b,CancellationToken token){
        if(!Steps.ContainsKey(tag)&&!TextTools.RouteTag(tag)&&!TextTools.HoverTag(tag))throw new IOException("Нужен ручной шаг.");
        var anchor=MouseAnchor();
        var screen=await Inspect(()=>{
            bool hover=TextTools.HoverTag(tag);
            var p=Current(b,hover);
            if(p==null||!FocusOk(b.H))throw new IOException("Проверь вкладку Сонграйтера на выбранном мониторе.");
            if(Search(p.Document,By(AutomationElement.IsPasswordProperty,true),token).Any(Visible))
                throw new IOException("Заверши вход в Chrome вручную.");
            var controls=Scan(p,token);
            if(controls.Count==0)throw new IOException("Дождись загрузки страницы в Chrome.");
            GuardInput(p);
            if(controls.Any(c=>c.State is "Пополнение" or "Диалог"))throw new IOException("Закрой постороннее окно в Chrome и проверь страницу.");
            if(Steps.TryGetValue(tag,out var s)&&s.Click&&
               (s.Result is "contest" or "track" or "studio" or "formats")&&AlreadyDone(p,s,track,token))return p;
            if(hover&&p.Url.AbsolutePath.TrimEnd('/')==tag["@ПОКАЗАТЬ ".Length..tag.IndexOf(" | ",StringComparison.Ordinal)].TrimEnd('/'))
                return p; // An in-place hover cannot navigate or click.
            if(controls.Any(c=>c.State=="Студия звука")&&
                (!Steps.TryGetValue(tag,out var studioAction)||StepScope(studioAction)!="studio"))
                throw new IOException("Сначала закрой студию звука.");
            if(controls.Any(c=>c.State=="Фотоконкурс")&&tag is not ("@ПРАВИЛА" or "@ДАТЫ" or "@КОНКУРС_НАЗАД" or "@СОЗДАТЬ_КАРТИНКУ" or "@МОИ_РАБОТЫ" or "@ПОДТВЕРЖДЕНИЕ" or "@ЧЕСТНОСТЬ" or "@ПРОГРЕСС" or "@РЕЙТИНГ" or "@ЗАКРЫТЬ_КОНКУРС"))
                throw new IOException("Закрой окно конкурса перед этим шагом.");
            if(controls.Any(c=>c.State==TrackCaption)&&tag is not ("@СКАЧАТЬ_НАВЕСТИ" or "@ЗАКРЫТЬ_МЕНЮ" or "@ПОДЕЛИТЬСЯ" or "@НАВЕСТИ" or "@НАВЕСТИ_ПОДАРОК" or "@НАВЕСТИ_СТОРИС" or "@НАВЕСТИ_СТРАНИЦА" or "@ПОДАРОК" or "@СТОРИС" or "@СТРАНИЦА_ПЕСНИ"))
                throw new IOException("Закрой меню трека перед этим шагом.");
            if(controls.Any(c=>c.State=="Как поделиться песней")&&tag is not ("@НАВЕСТИ" or "@НАВЕСТИ_ПОДАРОК" or "@НАВЕСТИ_СТОРИС" or "@НАВЕСТИ_СТРАНИЦА" or "@ПОДАРОК" or "@СТОРИС" or "@СТРАНИЦА_ПЕСНИ"))
                throw new IOException("Закрой окно выбора формата перед этим шагом.");
            return p;
        },token).ConfigureAwait(false);
        if(tag=="@МОИ_РЕЛИЗЫ_НАВЕСТИ"&&await OptionalReleasesMissing(b,token).ConfigureAwait(false))
            return null;
        KeepMouse(anchor);
        using var pointer=MiniSkydive.Prepare();
        return await RunBound(tag,track,b,screen,token).ConfigureAwait(false);
    }
    public static async Task QuietDelay(int ms,Binding b,CancellationToken token){
        var anchor=MouseAnchor();
        for(int t=0;t<ms;t+=60){
            await Task.Delay(Math.Min(ms-t,60),token).ConfigureAwait(false);
            KeepMouse(anchor);
            if(!FocusOk(b.H))throw new IOException("Окно переключилось. Проверь Chrome.");
        }
    }
}
