using System.Text;
namespace Studio;

// Only the rehearsal owns this cursor. Reading positions and marks on the
// original project are independent of retries, skips and the chosen start.
internal sealed class RehearsalPlan {
    enum Outcome { Pending, Stopped, Passed, Skipped }
    readonly Cue[] steps;
    readonly Outcome[] results;
    readonly string[] reasons;
    readonly int start;
    int position;

    public RehearsalPlan(IReadOnlyList<Cue> cues,int fromIndex=0){
        ArgumentNullException.ThrowIfNull(cues);
        if(fromIndex<0||fromIndex>cues.Count)throw new ArgumentOutOfRangeException(nameof(fromIndex));
        start=fromIndex;
        var indices=new List<int>();
        for(int i=start;i<cues.Count;i++)
            if(cues[i].Screen||!string.IsNullOrWhiteSpace(cues[i].Action))indices.Add(i);
        Indices=indices.AsReadOnly();
        steps=indices.Select(i=>cues[i]).ToArray();
        ManualTotal=steps.Count(c=>c.Screen);
        Total=steps.Length-ManualTotal;
        results=new Outcome[steps.Length];
        reasons=new string[steps.Length];
    }
    public IReadOnlyList<int> Indices {get;}
    public int Total {get;}
    public int ManualTotal {get;}
    public int Verified {get;private set;}
    public int Skipped {get;private set;}
    public int ManualDone {get;private set;}
    public int ManualSkipped=>position-Verified-Skipped-ManualDone;
    public int Number=>Verified+Skipped+(Current is {Screen:false}?1:0);
    public bool Finished=>position==steps.Length;
    public bool AllButtons=>Finished&&Total>0&&Verified==Total&&Skipped==0;
    public int Index=>Finished?-1:Indices[position];
    public Cue Current=>Finished?null:steps[position];

    public void Advance(bool passed,string note){
        if(Finished)throw new InvalidOperationException("Прогон завершён.");
        if(Current.Screen){if(passed)ManualDone++;}
        else if(passed)Verified++;
        else Skipped++;
        results[position]=passed?Outcome.Passed:Outcome.Skipped;
        reasons[position]=passed?null:Category(note)??reasons[position];
        position++;
    }
    public void Problem(string reason){
        if(Finished)return;
        results[position]=Outcome.Stopped;
        reasons[position]=Category(reason);
    }
    // UIA captions, errors and learned paths can include a title, account
    // name or private URL. Only output fixed categories to the report.
    static string Category(string reason){
        if(string.IsNullOrWhiteSpace(reason))return null;
        bool Contains(string part)=>reason.Contains(part,StringComparison.OrdinalIgnoreCase);
        if(Contains("F8")||Contains("остановлено"))return "Остановлено вручную";
        if(Contains("время ожидания")||Contains("тайм-аут"))return "Истекло время ожидания";
        if(Contains("Нажатие выполнено"))return "Нажатие без подтверждения результата";
        if(Contains("несколько совпадений")||Contains("неоднознач"))return "Несколько совпадений";
        if(Contains("не вижу")||Contains("не найден")||Contains("отсутствует"))return "Цель не найдена";
        if(Contains("мышь")||Contains("указатель"))return "Проверь указатель";
        if(Contains("окно")||Contains("экран")||Contains("вкладк"))return "Проверь окно Chrome";
        if(Contains("уже открыт"))return "Раздел уже открыт";
        return null;
    }
    static string Label(Cue cue){
        if(cue.Screen)return "Ручное действие";
        if(TextTools.RouteTag(cue.Action))return "@МАРШРУТ";
        if(TextTools.HoverTag(cue.Action))return "@ПОКАЗАТЬ";
        return ChromeDemo.Tags.Contains(cue.Action)?ChromeDemo.Describe(cue.Action)+"   "+cue.Action:"Неизвестная команда";
    }
    public string Report(){
        var text=new StringBuilder("Суфлёр   /   Автопрогон в Chrome\r\n");
        text.AppendLine(DateTime.Now.ToString("dd.MM.yyyy  HH:mm"));
        if(start>0)text.AppendLine($"Проверка с реплики {start+1}. Ранее расположенные действия не входят в итог.");
        text.AppendLine($"Проверено {Verified} из {Total}   ·   Пропущено {Skipped}   ·   Осталось {Total-Verified-Skipped}");
        text.AppendLine($"Вручную выполнено {ManualDone} из {ManualTotal}   ·   Пропущено {ManualSkipped}").AppendLine();
        int auto=0,manual=0;
        for(int i=0;i<steps.Length;i++){
            var cue=steps[i];
            string number=cue.Screen?$"Р{++manual}":(++auto).ToString("000");
            string status=results[i] switch{
                Outcome.Passed=>cue.Screen?"Вручную":"Проверено",
                Outcome.Skipped=>"Пропуск",
                Outcome.Stopped=>"Остановка",
                _=>"Не проверено"
            };
            text.Append($"{number}   {status}   /   Реплика {Indices[i]+1}   /   {Label(cue)}");
            if(reasons[i]!=null)text.Append("   ·   ").Append(reasons[i]);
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
    }
}
