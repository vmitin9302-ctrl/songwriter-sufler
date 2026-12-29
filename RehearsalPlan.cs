using System.Diagnostics;
using System.Text;

namespace Studio;

static partial class ChromeDemo {
    // Use the action catalogue for names and context. Never include free-form
    // captions, track names, learned route identifiers or URL parameters.
    internal static (string Type,string Name,string Expected) RehearsalSpec(string tag){
        if(TextTools.RouteTag(tag))return ("Маршрут","Цель сохранённого пути","Переходы проверены, указатель на конечной цели");
        if(TextTools.HoverTag(tag))return ("Наведение","Элемент локальной карты","Указатель над указанным элементом");
        if(!Steps.TryGetValue(tag,out var step))return ("Неизвестно","—","Проверка метки");
        if(!step.Click)return ("Наведение",step.Label,"Указатель над элементом «"+step.Label+"»");
        return ("Клик",step.Label,step.Result switch {
            "studio"=>tag=="@СТУДИЯ_МУЗЫКА"?"Студия инструментала без вокальной обработки":"Студия песни с вокальной обработкой",
            "studioClosed"=>"Студия закрыта, библиотека доступна",
            "closed"=>"Окно конкурса закрыто",
            "contest"=>"Открыта основная панель конкурса",
            "rules"=>"Открыты правила конкурса",
            "track"=>"Показано меню нужного трека",
            "dismiss"=>"Меню трека закрыто",
            "tools"=>"Дополнительные инструменты раскрыты",
            "formats"=>"Открыт выбор формата",
            "tab"=>"Активна вкладка «"+step.Label+"»",
            "editor" when tag=="@К_ОФОРМЛЕНИЮ"=>"Открыты настройки оформления",
            "editor" when tag=="@ПОДОБРАТЬ_ПО_ФОТО"=>"Подбор цветов по изображению подтверждён",
            "editor"=>"Выбран вариант «"+step.Label+"»",
            "gift" or "simple" or "story"=>"Открыт редактор «"+step.Label+"»",
            _=>"Открыт соответствующий раздел «"+step.Label+"»"
        });
    }

    // A failed opener blocks only the controls that require its context.
    // A missing hover or one failed option never blocks its siblings.
    internal static string RehearsalParent(string tag){
        if(TextTools.RouteTag(tag))return "home";
        if(!Steps.TryGetValue(tag,out var s))return "";
        if(tag is "@ГЛАВНАЯ" or "@ПЕСНИ")return "";
        if(tag=="@К_ОФОРМЛЕНИЮ")return "preview";
        string tab=EditorTab(tag);
        if(tab!="")return tab;
        if(s.Result=="tab"||s.Routes=="gift")return "editor";
        if(s.Match.Scope=="nyDialog")
            return tag is "@ДАТЫ" or "@ПОДТВЕРЖДЕНИЕ" or "@ЧЕСТНОСТЬ" or "@ПРОГРЕСС" or "@РЕЙТИНГ" or "@КОНКУРС_НАЗАД"?"rules":"contest";
        if(s.Match.Id is "scPage" or "scStory" or "scSimple")return "formats";
        if(s.Match.Kind=="share"||s.Match.Scope is "trackMenuModal" or "trackMenuList")return "track";
        if(s.Match.Css=="opt"||s.Result=="studioClosed")return "studio";
        if(UnderTools(tag))return "tools";
        return s.Routes switch{
            "artist" or "photo" or "songs" or "home"=>s.Routes,
            _=>""
        };
    }
    internal static string RehearsalContext(string tag){
        if(!Steps.TryGetValue(tag,out var s))return "";
        return s.Result switch {
            "tab"=>tag,
            "gift" or "story" or "simple"=>"editor",
            "goto:/webapp/photo" or "goto:/webapp/photo?sticker=1"=>"photo",
            "editor" when EditorTab(tag)=="@ОТКРЫТИЕ"=>"preview",
            "home" or "artist" or "photo" or "songs" or "studio" or "track" or "formats" or "rules" or "contest" or "tools"=>s.Result,
            _=>""
        };
    }
}

// The rehearsal never moves the reading cursor or modifies recorded takes.
// Context failures have provenance. A skipped dependent step points to the
// first failed opener rather than becoming a separate "not found" error.
internal sealed class RehearsalPlan {
    enum Outcome { Pending, Stopped, Passed, Skipped, Blocked }
    sealed class Trace {
        public Outcome Result;
        public string Number,Reason="",Before="",After="",Found="",Evidence="",Image="",BlockedBy="";
        public int Attempts,Interventions,Recoveries;
        public bool Already,ManuallyCompleted,Clicked,Capture;
        public long Time;
        public Stopwatch Clock;
        public void Begin()=>Clock??=Stopwatch.StartNew();
        public void End(){
            if(Clock==null)return;
            Time+=Clock.ElapsedMilliseconds;Clock=null;
        }
    }
    readonly Cue[] steps;
    readonly Trace[] traces;
    readonly Dictionary<string,string> blocked=new(StringComparer.Ordinal);
    readonly int start;
    bool standalonePhoto;
    int position;
    public RehearsalPlan(IReadOnlyList<Cue> cues,int fromIndex=0){
        ArgumentNullException.ThrowIfNull(cues);
        if(fromIndex<0||fromIndex>cues.Count)throw new ArgumentOutOfRangeException(nameof(fromIndex));
        start=fromIndex;
        var indices=new List<int>();
        var rows=new List<Trace>();
        int manual=0,auto=0;
        for(int i=0;i<cues.Count;i++){
            if(!cues[i].Screen&&string.IsNullOrWhiteSpace(cues[i].Action))continue;
            var number=cues[i].Screen?$"Р{++manual}":(++auto).ToString("000",System.Globalization.CultureInfo.InvariantCulture);
            if(i<start)continue;
            indices.Add(i);rows.Add(new(){Number=number});
        }
        Indices=indices.AsReadOnly();
        steps=indices.Select(i=>cues[i]).ToArray();
        ManualTotal=steps.Count(c=>c.Screen);
        Total=steps.Length-ManualTotal;
        traces=rows.ToArray();
    }
    public IReadOnlyList<int> Indices {get;}
    public int Total {get;}
    public int ManualTotal {get;}
    public int Verified {get;private set;}
    public int Skipped {get;private set;}
    public int Blocked {get;private set;}
    public int ManualDone {get;private set;}
    public int RequiredSkipped {get;private set;}
    public int ManualSkipped=>position-Verified-Skipped-ManualDone;
    public int Number=>Verified+Skipped+(Current is {Screen:false}?1:0);
    public bool Finished=>position==steps.Length;
    public bool AllButtons=>Finished&&Total>0&&Verified==Total&&Skipped==0;
    public int Index=>Finished?-1:Indices[position];
    public Cue Current=>Finished?null:steps[position];
    Trace Row=>traces[position];
    public string Id=>Finished?"":Row.Number;
    public string LastStatus=>position==0?"":Status(steps[position-1],traces[position-1]);
    public string LastReason=>position==0?"":traces[position-1].Reason;
    public bool Clicked=>!Finished&&Row.Clicked;
    public string Manual=>Current?.Screen==true?ManualInfo(Current).Label:"";
    public bool ManualRequired=>Current?.Screen==true&&ManualInfo(Current).Required;

    // All manual actions remain manual, even when the script describes a
    // purchase. Flags only decide whether a dry run can pass the scene.
    static (string Label,bool Required) ManualInfo(Cue c){
        string title=c.Section.Split('|').Last().Trim();
        bool Has(string flag)=>c.Section.Contains("["+flag+"]",StringComparison.OrdinalIgnoreCase);
        if(Has("подтверждение"))return ("Требуется участие ведущего. Платное или необратимое действие. В автопрогоне не выполняется",true);
        if(Has("обязательно"))return ("Обязательно для продолжения",true);
        if(Has("необязательно"))return ("Необязательно для проверки",false);
        if(Has("подготовка"))return ("Требуется предварительная подготовка. Для проверки кнопок можно пропустить",false);
        if(Has("ведущий"))return ("Выполняет ведущий. Для проверки кнопок можно пропустить",false);
        return title switch{
            "07 · Своя фотография"=>("Подготовка. Личное фото выбирает ведущий. Для палитры можно использовать доступную обложку",false),
            "07 · Имя и пожелание"=>("Выполняет ведущий. Проверка вкладок доступна без ввода личного текста",false),
            "08 · Визуализатор"=>("Необязательно для проверки. Прослушивание и движение в такт проверяет ведущий",false),
            "09 · Глазами получателя"=>("Подготовка. Внешний пример открывает ведущий, затем возвращается в исходную вкладку",false),
            "10 · Фрагмент припева"=>("Выполняет ведущий. Для сравнения макетов можно оставить исходный интервал",false),
            "12 · Оригинал"=>("Выполняет ведущий. Прослушивание исходника не проверяется автоматически",false),
            "12 · Студийный вокал"=>("Выполняет ведущий. Только прослушивание, полную обработку не заказывать",false),
            "12 · Полные версии"=>("Подготовка. Для сравнения нужна сохранённая копия. Можно пропустить для инструментала. Закрой сравнение и вернись в «Песни»",false),
            "14 · Имя файла"=>("Подготовка. Папку и имя файла показывает ведущий, затем возвращается в Chrome",false),
            _=>("Требуется участие ведущего. Зависимость не указана",true)
        };
    }
    public void BeginStep(){if(!Finished)Row.Begin();}
    public void Page(string name){
        if(Finished||string.IsNullOrWhiteSpace(name))return;
        if(Row.Before.Length==0)Row.Before=name;
        Row.After=name;
    }
    public void Observe(RehearsalObservation o){
        if(Finished||o==null)return;
        var r=Row;
        Page(o.Before);Page(o.After);
        r.Found=o.Found??"";r.Evidence=o.Evidence??"";
        r.Attempts+=Math.Max(0,o.Attempts);
        r.Clicked|=o.Clicked;r.Already=o.Already;r.Capture|=o.Capture;
        if(o.Recovered)r.Recoveries++;
    }
    public void Image(string filename){
        if(!Finished)Row.Image=filename;
    }
    public void ConfirmClick(){
        if(!Finished&&Row.Clicked){
            Row.Already=false;
            Row.Evidence="Результат отправленного нажатия подтверждён при повторной проверке";
        }
    }
    public void Intervention(){if(!Finished)Row.Interventions++;}
    public void Recovered(bool completed){
        if(Finished)return;
        Row.Recoveries++;
        if(completed){
            Row.ManuallyCompleted=true;Row.Already=true;
            Row.Evidence="При повторной проверке цель уже достигнута. Команда не повторялась";
        }
    }
    public string Blocker(){
        if(Finished||Current.Screen||Current.Action is "@ПЕСНИ" or "@ГЛАВНАЯ")return "";
        var parent=ChromeDemo.RehearsalParent(Current.Action);
        if(blocked.TryGetValue("manual",out var manual))return manual;
        // A script may omit several intermediate steps. Follow every failed
        // ancestor back to its original cause, including implicit editor tabs.
        while(parent.Length!=0){
            if(blocked.TryGetValue(parent,out var cause))return cause;
            parent=parent switch{
                "rules"=>"contest",
                "photo" when !standalonePhoto=>"contest",
                "contest" or "tools"=>"home",
                "preview"=>"@ОТКРЫТИЕ",
                _ when parent.StartsWith('@')=>"editor",
                "editor"=>"formats",
                "formats"=>"track",
                "track" or "studio"=>"songs",
                _=>""
            };
        }
        return "";
    }
    public void Block(string source){
        if(Finished||Current.Screen||source==""||source!=Blocker())throw new InvalidOperationException("Неверная зависимость.");
        Row.BlockedBy=source;
        Advance(false,"");
    }
    void Transition(bool passed){
        if(Current.Screen){
            if(!passed&&ManualRequired)blocked.TryAdd("manual",Id);
            return;
        }
        var context=ChromeDemo.RehearsalContext(Current.Action);
        if(context.Length==0)return;
        // An unsuccessful reset cannot release skipped manual requirements.
        // If rules never opened, the blocked Back step did not exit the contest.
        if(Current.Action=="@КОНКУРС_НАЗАД"&&Row.BlockedBy!="")return;
        if(passed){
            if(context is "home" or "songs"){
                blocked.Clear();
                standalonePhoto=false;
            }
            if(context=="photo")standalonePhoto=Current.Action!="@СОЗДАТЬ_КАРТИНКУ";
            if(context=="editor")
                foreach(var tab in blocked.Keys.Where(k=>k.StartsWith('@')||k=="preview").ToArray())blocked.Remove(tab);
            if(Current.Action=="@ФОТОКОНКУРС"){
                standalonePhoto=false;
                blocked.Remove("rules");
            }
        }
        if(passed)blocked.Remove(context);
        else blocked[context]=Row.BlockedBy.Length>0?Row.BlockedBy:Id;
    }
    public void Advance(bool passed,string note){
        if(Finished)throw new InvalidOperationException("Прогон завершён.");
        Row.End();
        if(Current.Screen){
            if(passed)ManualDone++;
            else if(ManualRequired)RequiredSkipped++;
        }
        else if(passed)Verified++;
        else Skipped++;
        Transition(passed);
        if(Row.BlockedBy!=""){
            Row.Result=Outcome.Blocked;Blocked++;
            Row.Reason="Недоступна подготовка на шаге "+Row.BlockedBy;
        }else{
            Row.Result=passed?Outcome.Passed:Outcome.Skipped;
            if(passed)Row.Reason="";
            else if(Row.Reason=="")Row.Reason=Category(note)??"Пропуск по выбору ведущего";
        }
        position++;
    }
    public void Problem(string reason){
        if(Finished)return;
        Row.End();Row.Result=Outcome.Stopped;
        Row.Reason=Category(reason)??(Row.Clicked?"Результат не подтверждён":"Требуется участие ведущего");
    }
    // Arbitrary UIA errors can contain a title, account name or private URL.
    // Never copy exception text into a diagnostic file.
    static string Category(string reason){
        if(string.IsNullOrWhiteSpace(reason))return null;
        bool Has(string part)=>reason.Contains(part,StringComparison.OrdinalIgnoreCase);
        if(Has("F8")||Has("остановлено вручную"))return "Остановлено вручную";
        if(Has("время ожидания")||Has("тайм-аут")||Has("превышено время"))return "Превышено время ожидания";
        if(Has("Нажатие выполнено")||Has("результат не подтвержд")||Has("без подтверждения"))return "Результат не подтверждён";
        if(Has("несколько")||Has("неоднознач")||Has("одинаков")||Has("совпадений"))return "Неоднозначная цель";
        if(Has("недоступ")||Has("неактив")||Has("заблокирован")||Has("нет элемента в этом аккаунте"))return "Элемент недоступен";
        if(Has("не вижу")||Has("не найден")||Has("отсутствует"))return "Цель не найдена";
        if(Has("мышь")||Has("указатель")||Has("управление"))return "Требуется участие ведущего. Проверь указатель";
        if(Has("окно")||Has("экран")||Has("вкладк")||Has("раздел")||Has("страниц"))return "Требуется участие ведущего. Проверь окно Chrome";
        if(Has("ручная сцена"))return "Ручные остановки выключены, сцена необязательна для проверки кнопок";
        if(Has("вручную"))return "Пропуск по выбору ведущего";
        return null;
    }
    static string Status(Cue cue,Trace row){
        if(row.Result==Outcome.Pending)return "Не проверено";
        if(row.Result==Outcome.Stopped)return "Остановка";
        if(row.Result==Outcome.Blocked)return "Заблокировано предыдущей ошибкой";
        if(cue.Screen)return row.Result==Outcome.Passed?"Ручное действие выполнено":"Ручное действие пропущено";
        if(row.Result==Outcome.Skipped)return row.Reason.StartsWith("Пропуск",StringComparison.Ordinal)?"Пропуск":row.Reason;
        if(row.Already)return "Уже выполнено";
        var type=ChromeDemo.RehearsalSpec(cue.Action).Type;
        return type switch{"Клик"=>"Клик подтверждён","Наведение"=>"Наведение выполнено",_=>"Успешно выполнено"};
    }
    static string Tag(Cue cue)=>cue.Screen?"ЭКРАН":TextTools.RouteTag(cue.Action)?"@МАРШРУТ":
        TextTools.HoverTag(cue.Action)?"@ПОКАЗАТЬ":ChromeDemo.Tags.Contains(cue.Action)?cue.Action:"Неизвестная команда";

    public string Report(bool includeText=false){
        var text=new StringBuilder("Суфлёр   /   Автопрогон в Chrome\r\n");
        text.AppendLine(DateTime.Now.ToString("dd.MM.yyyy  HH:mm",System.Globalization.CultureInfo.InvariantCulture));
        if(start>0)text.AppendLine(System.Globalization.CultureInfo.InvariantCulture,$"Проверка с реплики {start+1}. Номера шагов относятся ко всему проекту.");
        text.AppendLine(System.Globalization.CultureInfo.InvariantCulture,$"Проверено {Verified} из {Total}   ·   Пропущено {Skipped}   ·   Из них заблокировано {Blocked}   ·   Осталось {Total-Verified-Skipped}");
        text.AppendLine(System.Globalization.CultureInfo.InvariantCulture,$"Вручную выполнено {ManualDone} из {ManualTotal}   ·   Пропущено {ManualSkipped}   ·   Из них обязательных {RequiredSkipped}");
        text.AppendLine(System.Globalization.CultureInfo.InvariantCulture,$"Ручных вмешательств {traces.Sum(r=>r.Interventions)}   ·   Восстановлений {traces.Sum(r=>r.Recoveries)}   ·   Цель достигнута при ручном управлении {traces.Count(r=>r.ManuallyCompleted)}");
        text.AppendLine(includeText?"В отчёте есть текст сценария. Проверь его перед отправкой.":"Тексты реплик скрыты. Сверяй их по номерам с исходным проектом.");
        if(traces.Any(r=>r.Capture))text.AppendLine("Снимки хранятся отдельно в личной папке Суфлёра. Поля ввода, личные окна и неизвестные цели не снимаются.");
        text.AppendLine();
        static string Known(string s)=>string.IsNullOrWhiteSpace(s)?"—":s;
        var affectedBy=traces.Where(a=>a.Result==Outcome.Blocked)
            .ToLookup(a=>a.BlockedBy,a=>a.Number,StringComparer.Ordinal);
        for(int i=0;i<steps.Length;i++){
            var c=steps[i];var r=traces[i];
            var status=Status(c,r);
            var (kind,name,expected)=c.Screen?("Вручную","Шаг ведущего",ManualInfo(c).Label):ChromeDemo.RehearsalSpec(c.Action);
            text.AppendLine(System.Globalization.CultureInfo.InvariantCulture,$"{r.Number}   {status}   /   Реплика {Indices[i]+1}   /   {kind} · {name}   {Tag(c)}");
            if(includeText)text.AppendLine("    Текст — "+c.Text.Replace('\r',' ').Replace('\n',' '));
            text.AppendLine(System.Globalization.CultureInfo.InvariantCulture,$"    Страницы — {Known(r.Before)} → {Known(r.After)}   ·   Попыток {r.Attempts}   ·   {r.Time+(r.Clock?.ElapsedMilliseconds??0)} мс");
            text.AppendLine("    Ожидалось — "+expected);
            text.AppendLine(r.Found.Length>0?"    Элемент найден — "+r.Found:"    Найденный элемент — нет сведений");
            text.AppendLine("    Итог — "+(r.Result is Outcome.Blocked or Outcome.Pending?status:r.Evidence.Length>0?r.Evidence:status));
            if(r.Reason.Length>0)text.AppendLine("    Причина — "+r.Reason);
            if(r.Result is Outcome.Stopped or Outcome.Skipped){
                if(c.Action=="@СТУДИЯ_МУЗЫКА")
                    text.AppendLine("    Требуется участие ведущего. Закрой сравнение. Проверь «Песни», фильтр «Минуса», уникальное имя инструментала и наличие «Улучшить звучание» на исходной записи.");
                if(c.Action=="@МОИ_РАБОТЫ")
                    text.AppendLine("    Проверь, открыт ли приём работ и доступен ли выбор собственных изображений.");
                if(c.Action is "@БИЛЕТ" or "@НЕОН")
                    text.AppendLine("    Проверь вкладку «Дизайн» на странице песни и отметку выбранного макета.");
                if(c.Screen&&ManualInfo(c).Required){
                    text.AppendLine("    Требуется участие ведущего. Обязательный ручной шаг не подтверждён.");
                    if(affectedBy.Contains(r.Number))text.AppendLine("    Заблокированы шаги "+string.Join(", ",affectedBy[r.Number])+".");
                }
            }
            if(r.Interventions+r.Recoveries>0)
                text.AppendLine($"    Ручных вмешательств {r.Interventions}   ·   Восстановлений {r.Recoveries}"+(r.ManuallyCompleted?"   ·   Действие выполнено вручную, повтор исключён":""));
            if(r.Image!="")text.AppendLine("    Локальный снимок — "+r.Image);
            else if(r.Capture&&r.Result is Outcome.Stopped or Outcome.Skipped)text.AppendLine("    Снимок не сохранён. Безопасный фрагмент недоступен.");
            text.AppendLine();
        }
        return text.ToString();
    }

    public static void Check(Action<bool,string> check){
        const string secret="Личный трек";
        var cues=TextTools.Parse("Вступление.\nПереходим к песням.\n@ПЕСНИ\n## ЭКРАН | "+secret+
            "\nПроверка.\n## ГОЛОС | Пример\nПоказываю пункт.\n@ПОКАЗАТЬ /webapp/songs | "+secret+
            "\nОткрываю меню.\n@МАРШРУТ ABCD1234ABCD1234\nВозвращаюсь к песням.\n@ПЕСНИ");
        var test=new RehearsalPlan(cues);
        check(test.Indices.SequenceEqual([1,2,3,4,5])&&test.Total==4&&test.ManualTotal==1&&test.Number==1,
            "ordered rehearsal includes repeated, manual, hover and learned commands");
        test.Problem("Не вижу "+secret);
        check(test.Index==1&&test.Verified==0&&test.Skipped==0&&test.Report().Contains("Остановка"),"rehearsal interruption keeps current cue");
        test.Advance(true,secret);test.Advance(false,secret);
        check(test.Number==2&&test.ManualSkipped==1&&test.Skipped==0,"manual skips counted separately");
        test.Advance(false,secret);test.Advance(true,secret);test.Advance(true,secret);
        string report=test.Report();
        check(test.Finished&&test.Index==-1&&test.Current==null&&test.Verified==3&&test.Skipped==1&&!test.AllButtons&&
            report.Contains("Пропуск")&&!report.Contains("Остановка"),"skipped actions cannot pass rehearsal");
        check(!report.Contains(secret)&&!report.Contains("ABCD1234")&&!report.Contains("/webapp"),"private text, URLs and route IDs excluded from report");
        var tail=new RehearsalPlan(cues,2);
        while(!tail.Finished)tail.Advance(true,"");
        check(tail.Total==3&&tail.ManualDone==1&&tail.AllButtons&&tail.Indices[0]==2,"partial rehearsal preserves original cue numbers");
        var empty=new RehearsalPlan(cues,cues.Count);
        check(empty.Finished&&!empty.AllButtons,"no successful empty rehearsal");
        static RehearsalPlan Example(params string[] tags)=>new(tags.Select(t=>new Cue{Action=t,Text="Личный трек"}).ToList());
        var studio=Example("@СТУДИЯ_МУЗЫКА","@ВЫДЕЛИТЬ_МАСТЕРИНГ","@ЗАКРЫТЬ_СТУДИЮ","@ГЛАВНАЯ");
        studio.BeginStep();studio.Observe(new(){Before="/webapp/songs",After="/webapp/songs",Attempts=2});
        studio.Problem("Не вижу "+secret);
        studio.Advance(false,"Пропущено вручную");
        check(studio.Blocker()=="001","failed instrumental studio blocks preset");
        studio.Block(studio.Blocker());
        check(studio.Blocker()=="001","failed instrumental studio blocks close with original cause");
        studio.Block(studio.Blocker());
        check(studio.Blocker()==""&&studio.Blocked==2&&studio.Skipped==3,"independent navigation survives studio failure");
        studio.Observe(new(){Already=true,Before="/webapp/",After="/webapp/",Evidence="Состояние подтверждено"});
        studio.Advance(true,"");
        check(studio.Verified==1&&studio.Report().Contains("Уже выполнено")&&studio.Report().Contains("Попыток 2")&&
            studio.Report().Contains("Цель не найдена")&&!studio.Report().Contains(secret)&&studio.Report(true).Contains(secret),
            "already open is success, failure reason survives skip and script export requires consent");
        var indirect=Example("@СТРАНИЦА_ПЕСНИ","@НЕОН");
        indirect.Advance(false,"Не найден");
        check(indirect.Blocker()=="001","an implicit tab still requires a confirmed editor");
        var design=Example("@ДИЗАЙН","@БИЛЕТ","@СТРОКИ","@НЕОН");
        design.Advance(true,"");design.Advance(false,"Нажатие выполнено");
        check(design.Blocker()==""&&design.Report().Contains("Результат не подтверждён"),"failed style does not poison sibling options");
        var editor=Example("@ТРЕК","@ПОДЕЛИТЬСЯ","@СТРАНИЦА_ПЕСНИ","@ДИЗАЙН","@БИЛЕТ","@ПЕСНИ");
        editor.Advance(false,"Не найден");
        for(int j=0;j<4;j++){
            check(editor.Blocker()=="001","dependent editor opening preserves first error "+j);
            editor.Block(editor.Blocker());
        }
        check(editor.Blocker()==""&&editor.Blocked==4,"new independent songs section releases chain");
        var mandatory=new RehearsalPlan(TextTools.Parse("## ЭКРАН | [обязательно] Проверка\nСделай.\n## ГОЛОС | Тест\nДальше\n@ФОТО\nСнова\n@ПЕСНИ"));
        check(mandatory.ManualRequired,"manual preconditions stop the rehearsal by default");
        mandatory.Advance(false,"");mandatory.Block(mandatory.Blocker());
        check(mandatory.Blocker()==""&&mandatory.Blocked==1&&mandatory.Report().Contains("шаге Р1"),
            "skipped manual prerequisite labels dependent command unverified");
        check(mandatory.RequiredSkipped==1&&mandatory.Report().Contains("Заблокированы шаги 001."),
            "report names only blocked commands for the skipped manual step");
        var independent=new RehearsalPlan(TextTools.Parse("Открываю.\n@ПЕСНИ\n## ЭКРАН | [обязательно] Подготовь\nСделай.\n## ГОЛОС | Далее\nДомой.\n@ГЛАВНАЯ"));
        independent.Advance(true,"");independent.Advance(false,"");independent.Advance(true,"");
        check(independent.AllButtons&&independent.RequiredSkipped==1&&independent.Blocked==0&&
            !independent.Report().Contains("Заблокированы шаги")&&independent.Report().Contains("Обязательный ручной шаг"),
            "required manual step reported apart from independent automatic steps");
        var protectedStep=new RehearsalPlan(TextTools.Parse("## ЭКРАН | [подтверждение] Выбор | [ведущий] Пример\nПроверь.\n## ГОЛОС | Дальше\nДомой.\n@ГЛАВНАЯ\nПесни.\n@ТРЕК\nСначала.\n@ПЕСНИ\nТрек.\n@ТРЕК"));
        check(protectedStep.ManualRequired,"manual flag before an extra title separator remains mandatory");
        protectedStep.Advance(false,"");protectedStep.Advance(false,"");
        check(protectedStep.Blocker()=="Р1","failed home navigation cannot discard a skipped confirmation");
        protectedStep.Block(protectedStep.Blocker());protectedStep.Advance(true,"");
        check(protectedStep.Blocker()=="","confirmed navigation restores an independent sequence");
        var deep=Example("@ПЕСНИ","@ПОДАРОК","@СНЕГ");
        deep.Advance(false,"");
        check(deep.Blocker()=="001","missing library blocks an implicit track menu and format");
        deep.Block(deep.Blocker());
        check(deep.Blocker()=="001","editor choice preserves original library failure");
        var contest=Example("@ФОТОКОНКУРС","@ПРАВИЛА","@КОНКУРС_НАЗАД","@ЗАКРЫТЬ_КОНКУРС");
        contest.Advance(true,"");contest.Advance(false,"");contest.Block(contest.Blocker());
        check(contest.Blocker()=="","blocked back after unavailable rules does not disable closing contest");
        var photo=Example("@ФОТОКОНКУРС","@КВАДРАТ","@ИЗОБРАЖЕНИЯ","@КВАДРАТ");
        photo.Advance(false,"");
        check(photo.Blocker()=="001","missing contest blocks dependent photo choices");
        photo.Block(photo.Blocker());photo.Advance(true,"");
        check(photo.Blocker()=="","separate confirmed photo navigation restores photo choices");
        var full=new RehearsalPlan(TextTools.Parse("## ЭКРАН | 12 · Полные версии\nСравни.\n## ГОЛОС | Звук\nСтудия\n@СТУДИЯ_МУЗЫКА"));
        check(!full.ManualRequired&&full.Manual.Contains("копия"),"saved comparison is optional before original instrumental");
        full.Advance(false,"");full.Intervention();full.Recovered(true);full.Advance(true,"");
        check(full.AllButtons&&full.ManualSkipped==1&&full.Report().Contains("повтор исключён"),"manual takeover counts an existing result once");
    }
}
