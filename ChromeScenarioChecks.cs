#if BROWSER_CHECK
using System.IO;
using System.Diagnostics;

namespace Studio;

static partial class ChromeDemo {
    // Runs only inside the temporary Windows fixture profile. Public actions
    // and cue offsets only. No profile, recording or presenter text is needed.
    static async Task CheckPlayback(Binding b,Action<string> log,CancellationToken token){
        string Song(string tag)=>TakeTools.Instrument(tag)?"Без вокала":"Проверка звука";
        async Task<RehearsalObservation> Act(string tag, string title=null){
            log("FOCUS "+tag);
            var info=new RehearsalObservation();
            var result=await RunStationAsync(tag,title??Song(tag),b,info,token);
            if(result==null||info.Evidence==""||info.Before==""||info.After=="")
                throw new IOException("No confirmed outcome for "+tag);
            return info;
        }
        async Task Done(string tag,string track=""){
            var state=await ResumeCheckAsync(tag,track,b,true,token);
            if(state!="done")throw new IOException("Cannot reconcile "+tag+" : "+state);
        }
        ResetForRehearsal();
        using(var sight=RehearsalSight.Begin(200)){
            if(!(await Act("@ГЛАВНАЯ")).Already||sight.Clicks!=0)
                throw new IOException("Already-open home must not receive any click.");
            var probe=new Seen("/webapp/songs","","Кнопка","Песни","",true,true){Trail="@ПЕСНИ"};
            string Probe()=>RouteStart(MustStay(b,""),[],probe,"",token);
            if(await Inspect(Probe,token)!="ready")throw new IOException("Saved route must be available on home.");
            await Act("@ФОТОКОНКУРС");
            await Act("@МОИ_РАБОТЫ");
            await Act("@ЗАКРЫТЬ_КОНКУРС");
            await Act("@ПЕСНИ");
            await Done("@ПЕСНИ");
            var untouched=MouseAnchor();
            if(await ResumeCheckAsync("@БИЛЕТ","",b,false,token) is "ready" or "done"||
               !Near(MouseAnchor(),untouched,0))throw new IOException("Resume should not leave songs.");
            if(await Inspect(Probe,token)=="ready")throw new IOException("Do not rewind a partial route.");
            await Act("@ТРЕК");
            var held=activeTrack;
            bool OwnsMenu(string title)=>MatchesTrack(MustStay(b,""),title,token);
            if(!await Inspect(()=>OwnsMenu("Проверка звука")&&!OwnsMenu("Без вокала"),token))
                throw new IOException("Wrong song owner.");
            ForgetMenu();
            if(await Inspect(()=>OwnsMenu("Проверка звука"),token))
                throw new IOException("Live menu ownership survived manual takeover.");
            var beforeRetry=sight.Clicks;
            var manual=await ResumeCheckAsync("@ПОДЕЛИТЬСЯ","Проверка звука",b,false,token);
            if(manual is "ready" or "done"||sight.Clicks!=beforeRetry)
                throw new IOException("An anonymous menu cannot be reused after manual takeover.");
            activeTrack=held; // read-only fixture probe above, same dialog and input generation
            await Act("@ПОДЕЛИТЬСЯ");
            await Act("@СТРАНИЦА_ПЕСНИ");
            await Act("@ДИЗАЙН");
            await Act("@ВИНИЛ");
            await Act("@БИЛЕТ");
            await Done("@БИЛЕТ");
            var clicks=sight.Clicks;
            if(!(await Act("@БИЛЕТ")).Already||sight.Clicks!=clicks)
                throw new IOException("Repeating a selected layout changed it.");
            await Act("@СТРОКИ");
            await Act("@НЕОН");
            await Done("@НЕОН");
            await Act("@ПЕСНИ");
            clicks=sight.Clicks;
            bool guarded=false;
            try{await Act("@СТУДИЯ_МУЗЫКА","Проверка звука");}
            catch(IOException ex)when(ex.Message.Contains("тип трека")||ex.Message.Contains("Инструментал")){guarded=true;}
            if(!guarded||clicks!=sight.Clicks)throw new IOException("Wrong song type was not rejected.");
            await Act("@СТУДИЯ_ВОКАЛ");
            await Act("@ВЫДЕЛИТЬ_ВОКАЛ");
            await Act("@ЗАКРЫТЬ_СТУДИЮ");
            await Done("@ЗАКРЫТЬ_СТУДИЮ");
            await Act("@СТУДИЯ_МУЗЫКА");
            await Done("@СТУДИЯ_МУЗЫКА","Без вокала");
            foreach(string tag in new[]{"@ВЫДЕЛИТЬ_МАСТЕРИНГ","@ВЫДЕЛИТЬ_БАЛАНС","@ВЫДЕЛИТЬ_БАС","@ВЫДЕЛИТЬ_ОБЪЁМ","@ВЫДЕЛИТЬ_ОРИГИНАЛ"})await Act(tag);
            await Act("@ЗАКРЫТЬ_СТУДИЮ");
            await Act("@ГЛАВНАЯ");
            log("FOCUS OK conditional album, re-rendered ticket and neon, voice and instrumental, no duplicate clicks, section mismatch, wrong mode, studio close");
        }
        // Feed the real planner the same public command order as the long
        // review. Cue text is artificial; screen steps stay unverified.
        var cues=new List<Cue>();
        foreach(string row in File.ReadAllLines(Path.Combine(testRoot,"rehearsal.tsv"))){
            var parts=row.Split(' ');
            int index=int.Parse(parts[0],System.Globalization.CultureInfo.InvariantCulture)-1;
            while(cues.Count<index)cues.Add(new Cue{Text="Соединительная реплика"});
            bool manual=parts[1]=="screen";
            cues.Add(new Cue{Text="Проверка",Section=manual?"ЭКРАН | [необязательно] Пример":"ГОЛОС",Screen=manual,Action=manual?"":parts[1]});
        }
        var plan=new RehearsalPlan(cues);
        if(plan.Total!=112||plan.ManualTotal!=9)throw new IOException("Incorrect test sequence");
        ResetForRehearsal();
        using(var sight=RehearsalSight.Begin(180)){
            int already=0;
            while(!plan.Finished){
                var cue=plan.Current;
                plan.BeginStep();
                if(cue.Screen){plan.Advance(false,"Ручная сцена");continue;}
                string tag=cue.Action;
                var obs=new RehearsalObservation();
                log($"TEST START {plan.Number:000} {tag}");
                if(plan.Blocker()!="")throw new IOException("Unexpected dependency "+tag);
                var timer=Stopwatch.StartNew();
                int before=sight.Points+sight.Clicks;
                var result=await RunStationAsync(tag,Song(tag),b,obs,token);
                if(result==null||obs.Before==""||obs.After==""||obs.Evidence==""||
                   !obs.Already&&before==sight.Points+sight.Clicks||!obs.Already&&Steps[tag].Click&&!obs.Clicked)
                    throw new IOException("Unverified result "+tag);
                if(obs.Already)already++;
                var kind=obs.Already?"already":Steps[tag].Click?"click":"hover";
                log($"RUN53|{plan.Number:000}|{tag}|{kind}|{obs.Before}|{obs.After}|{obs.Found}|{obs.Evidence}|{timer.ElapsedMilliseconds}|{obs.Attempts}");
                plan.Observe(obs);
                plan.Advance(true,result);
            }
            var report=plan.Report();
            if(!plan.AllButtons||plan.Verified!=112||plan.ManualSkipped!=9||report.Contains("Проверка звука")||report.Contains("song_id="))
                throw new IOException("Incorrect rehearsal report");
            log($"REVIEW OK {plan.Verified} steps · {already} already · {sight.Points} hovers · {sight.Clicks} clicks · {plan.ManualSkipped} manual skipped");
        }
        await RunStationAsync("@ГЛАВНАЯ","",b,token);
    }
}
#endif
