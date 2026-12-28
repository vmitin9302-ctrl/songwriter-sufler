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
            if(path.StartsWith("/webapp/share-editor?")||path.StartsWith("/webapp/story-editor?"))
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
            }else if(key.StartsWith('+')||key.StartsWith("V|")){
                var edge=ExtraJumps(path).FirstOrDefault(x=>x.Edge==key);
                if(edge==null)throw new IOException("Путь к разделу изменился.");
                await VisitControl(b,path,edge.Control,edge.Destination,token);
                path=edge.Destination;
                if(CompactScreens.Contains(path.Split('/').Last())){
                    compactSource=await Inspect(()=>MustStay(b,path),token);
                    compactViaHub=key.StartsWith("V|",StringComparison.Ordinal);
                }
            }else{
                var rows=await StableControls(b,path,token);
                var p=Capability(FindPanel(rows,key));
                if(p==null)throw new IOException("Не вижу «"+EdgeTitle(key)+"» в этом меню. Обнови карту.");
                if(p.Open)continue;
                if(!await ClickPanel(b,path,key,p.Group,false,token))
                    throw new IOException("Не удалось открыть «"+EdgeTitle(key)+"». Проверь вкладку.");
                if(p.Destination!="")path=p.Destination;
                else{
                    var next=await StableControls(b,path,token);
                    if(p.Group.StartsWith("tab:")&&Capability(FindPanel(next,key))?.Open!=true||
                        p.Group=="toggle"&&Signature(rows)==Signature(next))
                        throw new IOException("Вкладка или меню не открылись. Проверь страницу.");
                }
            }
        }
        return path;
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
        var rows=await StableControls(b,path,token);
        var candidates=rows.Where(x=>x.Kind==item.Kind&&x.Path.TrimEnd('/')==item.Path.TrimEnd('/')&&
            x.Id==item.Id&&x.Label==item.Label&&(x.State==""||x.State==item.State)).ToArray();
        if(candidates.Length!=1||!candidates[0].Enabled)throw new IOException("Нет единственного доступного совпадения с «"+item.Label+"». Обнови карту.");
        await Inspect(()=>MustStay(b,path),token);
        await PointAsync(b.Monitor,candidates[0],token);
        return "Указатель на «"+item.Label+"». Кнопка не нажата.";
    }
    static void GuardDialogs(List<Seen> rows,bool track=false,bool choice=false){
        if(rows.Any(e=>e.State=="Пополнение"))throw new IOException("Сайт предложил пополнить баланс. Закрой окно вручную. Оплата не запускалась.");
        if(rows.Any(e=>e.State is "Диалог" or "Фотоконкурс"||!track&&e.State==TrackCaption||
            !choice&&e.State=="Как поделиться песней"))
            throw new IOException("Появилось неожиданное окно. Закрой его и проверь вкладку.");
    }
    static bool HasModal(List<Seen> rows)=>rows.Any(e=>e.State is "Диалог" or "Пополнение" or TrackCaption or "Как поделиться песней" or "Фотоконкурс");
    static Seen ResolveTrail(string tag){
        if(!TextTools.RouteTag(tag))throw new IOException("Неверная метка маршрута.");
        var matches=new LearnedMap(Library.Folder).Load().Where(e=>TrailTag(e)==tag).Take(2).ToArray();
        if(matches.Length!=1)throw new IOException("Нет такого маршрута в локальной карте. Изучи сайт и скопируй метку заново.");
        return matches[0];
    }
    static string DescribeTrail(string tag){
        try{
            var e=ResolveTrail(tag);
            return (e.Trail.Contains("@СТУДИЯ_ВОКАЛ")?"Студия с подготовкой фрагмента":"Пройти путь")+" · "+e.Label;
        }catch(IOException){return "Маршрут не найден в карте";}
    }
}
