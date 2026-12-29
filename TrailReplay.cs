using System.IO;
using System.Windows.Automation;
using System.Text.RegularExpressions;

namespace Studio;

static partial class ChromeDemo {
    const string HomePath="/webapp/";
    static readonly Rule HelpOpen=new(["Подсказка по описанию"],Id:"promptHelpBtn",Css:"label-help");
    static readonly Rule HelpClose=new(["Закрыть"],Id:"promptHelpClose",Css:"modal-close");
    static readonly Rule ExitWizard=new(["На главную"],Css:"home");
    static readonly Rule NewInstrument=new(["Создать инструментал"],"menuChoice",Css:"create-menu-row");
    static readonly Rule MediaPhoto=new(["Создать или изменить фото Генерация и редактирование","Создать или изменить фотоГенерация и редактирование","Создать или изменить фото"],Css:"act");
    sealed record Jump(string Edge,Rule Control,string Destination);
    static IEnumerable<Jump> ExtraJumps(string path){
        switch(path.TrimEnd('/')){
            case "/webapp":
                yield return new("+intro",Steps["@ЗАГРУЗИТЬ_НАВЕСТИ"].Match,"/webapp/publish");
                yield return new("+releases",Steps["@МОИ_РЕЛИЗЫ_НАВЕСТИ"].Match,"/webapp/releases");
                break;
            case "/webapp/songs":
                yield return new("+instrument",NewInstrument,"/webapp/create?mode=instrumental");break;
            case "/webapp/media":
                yield return new("+hub",VideoHub,"/webapp/video-hub");
                yield return new("+photo",MediaPhoto,"/webapp/photo");break;
            case "/webapp/photo":
                yield return new("+gallery",PhotoGallery,"/webapp/photo-styles");break;
            case "/webapp/video-hub":
                var tiles=new (string Tag,string Title,string Subtitle)[]{
                    ("ГЕНЕРАЦИЯ_ВИДЕО","Генерация видео","Создание видео через ИИ"),
                    ("ВИДЕОШАБЛОНЫ","Видео- шаблоны","Вирусные танцы и мемы примерно 1 алмаз за секунду"),
                    ("ОЖИВИТЬ_ФОТО","Оживить фото","Видео из фото от 5 алмазов"),
                    ("НЕЙРОАВАТАР","Нейро аватар","Ваше видео скажет любой текст"),
                    ("ПОЮЩЕЕ_ФОТО","Поющее фото","Фото споёт песню от 10 алмазов"),
                    ("ОЖИВИТЬ_РИСУНОК","Оживить рисунок","Детский рисунок 10 алмазов"),
                    ("СУБТИТРЫ","Субтитры на видео","Распознаём речь до 3 мин бесплатно")
                };
                foreach(var (tag,title,sub) in tiles){
                    var names=new[]{title,title.Replace("- ",""),Steps["@"+tag].Label}
                        .SelectMany(t=>new[]{t,t+" "+sub,t+sub}).Distinct().ToArray();
                    yield return new("V||"+tag,new(names,Css:"act"),Steps["@"+tag].Result[5..]);
                }
                break;
        }
    }

    static async Task BackHome(Binding b,string path,CancellationToken token){
        if(path is "/webapp/publish" or "/webapp/releases")
            await VisitControl(b,path,ExitWizard,HomePath,token);
        else{
            if(path.StartsWith("/webapp/share-editor?",StringComparison.Ordinal)||path.StartsWith("/webapp/story-editor?",StringComparison.Ordinal))
                await RunOne("@ПЕСНИ","",b,token);
            await RunOne("@ГЛАВНАЯ","",b,token);
        }
        await Task.Delay(380,token);
        await Inspect(()=>MustStay(b,HomePath),token);
    }
    static async Task<string> Follow(Binding b,string trail,string song,CancellationToken token){
        if(!ValidTrail(trail))throw new IOException("Маршрут повреждён. Изучи раздел заново.");
        var parts=Parts(trail);
        if((parts.Contains("@ТРЕК")||parts.Contains("@СТУДИЯ_ВОКАЛ"))&&!SafeTitle(song))
            throw new IOException("Перед переходом укажи точное название песни.");
        string path=HomePath;
        foreach(string key in parts){
            token.ThrowIfCancellationRequested();
            await Inspect(()=>{
                var page=MustStay(b,path);
                if(Search(page.Document,By(AutomationElement.IsPasswordProperty,true),token).Any(Visible))
                    throw new IOException("На странице входа показ остановлен.");
                GuardDialogs(Scan(page,token),key=="@ПОДЕЛИТЬСЯ",key is "@ПОДАРОК" or "@СТОРИС" or "@СТРАНИЦА_ПЕСНИ");
                return true;
            },token);
            if(StudyTag(key)){
                await RunOne(key,song,b,token);
                path=await Inspect(()=>MustStay(b,"").Url.PathAndQuery,token);
                await Task.Delay(250,token);
            }else if(key=="+help"&&path=="/webapp/video"){
                await VisitControl(b,path,HelpOpen,"",token);
            }else if(key.StartsWith('+')||key.StartsWith("V|",StringComparison.Ordinal)){
                var edge=ExtraJumps(path).FirstOrDefault(x=>x.Edge==key);
                if(edge==null)throw new IOException("Путь к разделу изменился.");
                await VisitControl(b,path,edge.Control,edge.Destination,token);
                path=edge.Destination;
                if(CompactScreens.Contains(path.Split('/').Last())){
                    compactSource=await Inspect(()=>MustStay(b,path),token);
                    compactViaHub=key.StartsWith("V|",StringComparison.Ordinal);
                }
            }else{
                var rows=await StableControls(b,path,token,r=>FindPanel(r,key)!=null);
                var p=Capability(FindPanel(rows,key));
                if(p==null)throw new IOException("Не вижу «"+EdgeTitle(key)+"» в этом меню. Обнови карту.");
                bool tab=p.Group.StartsWith("tab:",StringComparison.Ordinal);
                if(p.Open){
                    if(tab&&!ActiveTab(rows,p.Group,key))throw new IOException("Неясно, какая вкладка активна.");
                    continue;
                }
                string previousTab=null;
                if(tab){
                    var active=rows.Select(Capability).Where(q=>q is {Open:true}&&q.Group==p.Group).Take(2).ToArray();
                    if(active.Length!=1)throw new IOException("Не удалось определить активную вкладку. Открытие отменено.");
                    previousTab=active[0].Key;
                }
                if(!await ClickPanel(b,path,key,p.Group,false,token,previousTab))
                    throw new IOException("Не удалось открыть «"+EdgeTitle(key)+"». Проверь вкладку.");
                if(p.Destination!="")path=p.Destination;
                else{
                    string before=Signature(rows);
                    await StableControls(b,path,token,next=>Signature(next)!=before&&OpenPanel(next,key));
                }
            }
        }
        return path;
    }
    static bool OpenPanel(List<Seen> rows,string edge){
        var panel=Capability(FindPanel(rows,edge,true));
        if(panel==null)return false;
        if(panel.Group.StartsWith("tab:",StringComparison.Ordinal))return ActiveTab(rows,panel.Group,edge);
        return panel.Group=="toggle"&&(!panel.CanReadState||panel.Open);
    }
    // State may also hold a human-readable breadcrumb. A blank live state is
    // valid for such a breadcrumb only with proof of the actual parent menu.
    // It can never stand in for the inside of a named dialog or editor frame.
    static Seen ReplayTarget(List<Seen> rows,Seen item){
        string[] parts=Parts(item.Trail);
        string last=parts.LastOrDefault()??"";
        GuardDialogs(rows,last=="@ТРЕК",last=="@ПОДЕЛИТЬСЯ",last=="@СТУДИЯ_ВОКАЛ");
        if(!item.Enabled||item.Label.EndsWith('…'))return null;
        if(last=="+help"&&!rows.Any(r=>OnScreen(r,HelpClose)))return null;
        foreach(var edge in parts.Reverse()){
            if(!(edge.StartsWith("T|",StringComparison.Ordinal)||edge.StartsWith("D|",StringComparison.Ordinal)))break;
            if(!OpenPanel(rows,edge))return null;
        }
        bool modal=HasModal(rows);
        if((last is "@ТРЕК" or "@ПОДЕЛИТЬСЯ" or "@СТУДИЯ_ВОКАЛ")&&!modal)return null;
        bool named=modal||item.State is TrackCaption or "Как поделиться песней" or "Студия звука" or "Диалог" or "Фотоконкурс" or "Пополнение"||
            item.Path.TrimEnd('/') is "/webapp/story-editor" or "/webapp/share-editor";
        var candidates=rows.Where(x=>x.Kind==item.Kind&&x.Path.TrimEnd('/')==item.Path.TrimEnd('/')&&
            x.Id==item.Id&&x.Label==item.Label&&(!modal||x.State!="")&&
            (x.State==item.State||!named&&x.State==""&&parts.Length>0)).Take(2).ToArray();
        return candidates.Length==1&&candidates[0].Enabled?candidates[0]:null;
    }
    public static async Task<string> ReplayAsync(long monitor,Seen item,string track,CancellationToken token){
        var binding=await ConnectAsync(monitor,true,token);
        return await ReplayBoundAsync(binding,item,track,token);
    }
    static async Task<string> ReplayBoundAsync(Binding b,Seen item,string track,CancellationToken token){
        if(TrailTag(item)=="")throw new IOException("Нет подтверждённого маршрута.");
        var current=await Inspect(()=>MustStay(b,""),token);
        if(HasModal(await ScanBoundAsync(b,token)))
            throw new IOException("Закрой открытое окно в Сонграйтере и вернись на главную.");
        if(Route(current.Url)!="home"){
            if(EditorUrl(current.Url)||Route(current.Url) is "publish" or "releases")
                throw new IOException("Закрой редактор или диалог и открой главную для следующего маршрута.");
            await BackHome(b,current.Url.PathAndQuery,token);
        }
        string path=await Follow(b,item.Trail,track,token);
        var rows=await StableControls(b,path,token,r=>ReplayTarget(r,item)!=null);
        var target=ReplayTarget(rows,item);
        if(target==null)throw new IOException("Нет единственного доступного совпадения с «"+item.Label+"». Обнови карту.");
        await Inspect(()=>MustStay(b,path),token);
        await PointAsync(b.Monitor,target,token);
        await Inspect(()=>{
            var page=MustStay(b,path);
            var current=ReplayTarget(Scan(page,token),item);
            if(current==null||!ScanKeys.TryGetValue(target,out var before)||!ScanKeys.TryGetValue(current,out var after)||
                !Automation.Compare(before.Document,after.Document)||!Automation.Compare(before.Runtime,after.Runtime))
                throw new IOException("После наведения изменилась цель или открытое меню. Путь не подтверждён.");
            return true;
        },token);
        return "Указатель на «"+item.Label+"». Кнопка не нажата.";
    }
    static void GuardDialogs(List<Seen> rows,bool track=false,bool choice=false,bool studio=false){
        if(rows.Any(e=>e.State=="Пополнение"))throw new IOException("Сайт предложил пополнить баланс. Закрой окно вручную. Оплата не запускалась.");
        if(rows.Any(e=>e.State is "Диалог" or "Фотоконкурс"||!track&&e.State==TrackCaption||
            !choice&&e.State=="Как поделиться песней"||!studio&&e.State=="Студия звука"))
            throw new IOException("Появилось неожиданное окно. Закрой его и проверь вкладку.");
    }
    static bool HasModal(List<Seen> rows)=>rows.Any(e=>e.State is "Диалог" or "Пополнение" or TrackCaption or "Как поделиться песней" or "Фотоконкурс" or "Студия звука");
    static Seen ResolveTrail(string tag,bool verify=true){
        if(!TextTools.RouteTag(tag))throw new IOException("Неверная метка маршрута.");
        return LearnedMap.Current.Lookup(tag,verify)??throw new IOException("В карте нет подтверждённого маршрута. Выбери цель и нажми «Пройти путь».");
    }
    static string DescribeTrail(string tag){
        try{
            var e=ResolveTrail(tag,false);
            return (e.Trail.Contains("@СТУДИЯ_ВОКАЛ")?"Студия с подготовкой фрагмента":"Пройти путь")+" · "+e.Label;
        }catch(IOException){return "Маршрут не найден в карте";}
    }
}
