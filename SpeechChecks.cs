namespace Studio;

static class SpeechChecks {
    public static void Run(Action<bool,string> check){
        void Test(string label,string script,string spoken,int expected,int committed=0){
            int end=MatchRu.Align(MatchRu.Words(script),committed,spoken);
            check(end==expected,$"{label} (expected {expected}, got {end})");
        }
        check(SpeechApi.Utf8Z("пёс").AsSpan().SequenceEqual("пёс\0"u8),"Vosk strings are null-terminated UTF-8");
        bool embeddedZeroRejected=false;
        try{SpeechApi.Utf8Z("песни\0стоп");}catch(ArgumentException){embeddedZeroRejected=true;}
        check(embeddedZeroRejected,"native strings cannot conceal a suffix");
        const string greeting="Друзья, всем привет! С вами Владимир, модератор Сонграйтера.";
        Test("greeting and full name",greeting,"друзья всем привет с вами владимир модератор сонг рай тера",8);
        Test("explicit correction",greeting,"друзья всем привет с вами борис вернее владимир модератор сон рай терра",8);
        Test("restart at the previous two words",greeting,"с вами борис с вами владимир модератор сонграйтера",8,3);
        Test("wrong name",greeting,"друзья всем привет с вами борис модератор сонграйтера",5);
        Test("missing last word of the first line",greeting,"друзья всем с вами владимир модератор сонграйтера",2);
        Test("missing first word of next line",greeting,"друзья всем привет вами владимир модератор сонграйтера",3);
        Test("unknown sounds cannot finish a line",greeting,"друзья всем [unk] эм ну [unk]",2);
        Test("partial brand after pause",greeting,"сонг рай",7,7);
        Test("restart with variant","В Сонграйтере","в сон рай эм сонг рай те ре",2);
        Test("fillers and repetitions","Давайте по очереди посмотрим","ну давайте по очереди давайте по очереди эм посмотрим",4);
        Test("mandatory opening word","Ну, загружаете фотографию.","загружаете фотографию",0);
        Test("only a similar word","Музыка готова","музыкант готова",0);
        Test("wrong final word","Выбираем песню","выбираем трек песню",1);
        Test("correction before final word","Выбираем песню","выбираем трек ой песню",2);
        Test("repeated required words","Очень очень хорошо","очень хорошо",1);
        Test("uncertain input cannot fill a missing word","Я не согласен","я [unk] согласен",1);
        Test("accents and uppercase yo","Ещё раз, друзья!","ЕЩЁ ра́з друзья",3);
        Test("abbreviation","Нажмите QR-код","нажмите ку ар код",2);
        Test("release formats","MP3 WAV AI QR","эм пэ три вэйв эй ай ку ар",4);
        Test("alternate wave","WAV","вейв",1);
        Test("partial abbreviation","Нажмите QR-код","нажмите кью ар",1);
        Test("currency","Оплата 1 000 ₽","оплата тысяча рублей",2);
        Test("missing unit","Оплата 1 000 ₽","оплата тысяча",1);
        Test("percent","Бонус 22%","бонус двадцать два процента",2);
        Test("missing percent","Бонус 22%","бонус двадцать два",1);
        Test("time","В 06:00","в шесть часов",2);
        Test("incomplete time","В 06:00","в шесть",1);
        Test("grouped number","В чате 10 000 анекдотов","в чате десять тысяч анекдотов",4);
        Test("unknown placeholder","[unk]","[unk]",0);
        Test("silence after pause",greeting,"",5,5);
        Test("hyphenated name","Сонг-райтера","сонг рай тера",1);
        Test("nonbreaking hyphen","Сонг‑райтере","сон рай те ре",1);
        var command=MatchRu.Words("Открою раздел с песнями");
        const string request="открою раздел с песнями";
        check(MatchRu.Align(command,0,request,true)==4,"complete command");
        check(MatchRu.Align(command,0,"нет не "+request,true)==0&&
              MatchRu.Align(command,0,"ой нет "+request,true)==0,"unscripted negation prevents command");
        check(MatchRu.Align(command,0,request+" ой нет",true)==0&&
              MatchRu.Align(command,2,"с песнями стоп",true)==2&&
              MatchRu.Align(command,0,request+" [unk]",true)==0,"uncertain command endings");
        check(MatchRu.Align(command,0,request+" ой нет")==4,"ordinary reading permits trailing digression");
        check(MatchRu.Align(MatchRu.Words("Я не спешу"),0,"я не спешу",true)==3,"scripted negation");
        var split=new MatchRu.SpeechAligner();
        var demo=MatchRu.Words("Открываю раздел Сонграйтера");
        check(split.Align(demo,0,"открываю раздел сонг",true,true)==2&&
              split.Align(demo,2,"рай",true,true)==2&&
              split.Align(demo,2,"",true,true)==2&&
              split.Align(demo,2,"тера",false,true)==3&&
              split.Align(demo,2,"тера",true,true)==3,"one name across three final hypotheses");
        check(split.Align(demo,2,"сонг рай",false,false)==2&&
              split.Align(demo,2,"тера",true,false)==2,"partial guess never seeds a new utterance");
        split.Align(demo,2,"сонг рай",true,true);
        split.Align(demo,2,"[unk]",true,true);
        check(split.Align(demo,2,"тера",true,true)==2,"uncertain sound discards incomplete name");
        split.Align(demo,2,"сонг рай",true,true);
        split.Reset();
        check(split.Align(demo,2,"тера",true,true)==2,"explicit restart discards incomplete name");
        split.Align(demo,2,"сонг рай",true,true);
        check(split.Align(demo.ToArray(),2,"тера",true,true)==2,"no carry between script windows");
        var amount=MatchRu.Words("Бонус 22%");
        check(split.Align(amount,0,"бонус двадцать два",true,false)==1&&
              split.Align(amount,1,"процента",true,false)==2,"pause before unit");
        CheckLive(check);
        CheckProtectedCues(check);
        string[] tokens=MatchRu.Words(greeting);
        bool strict=true;
        for(int i=0;i<tokens.Length;i++){
            var spoken=tokens.Select(MatchRu.Say).ToArray();
            string left=string.Join(" ",spoken.Take(i)),right=string.Join(" ",spoken.Skip(i));
            strict &= MatchRu.Align(tokens,0,left)==i;
            strict &= MatchRu.Align(tokens,i,right)==tokens.Length;
            strict &= MatchRu.Align(tokens,0,left+" "+left+" "+right)==tokens.Length;
            spoken[i]="ошибка";
            strict &= MatchRu.Align(tokens,0,string.Join(" ",spoken))==i;
        }
        check(strict,"all greeting prefixes, omissions, pauses and restarts");
        string[] longText=Enumerable.Repeat(tokens,256).SelectMany(t=>t).ToArray();
        check(MatchRu.Align(longText,0,string.Join(" ",longText.Select(MatchRu.Say)))==longText.Length,
            "continuous long script");
        try{
            var word="GPT";
            string original=MatchRu.Say(word);
            MatchRu.Configure("GPT = мой голос");
            check(MatchRu.Say(word)=="мой голос"&&MatchRu.Align(new[]{word},0,"мой голос")==1&&
                  MatchRu.Align(new[]{word},0,original)==0,"refresh personal pronunciation");
        }finally{MatchRu.Configure("");}
        check(MatchRu.Say("GPT")=="джи пи ти","reset personal pronunciation");
    }
    static void CheckProtectedCues(Action<bool,string> check){
        static bool Complete(string text,string voice){
            var tokens=MatchRu.Words(text);
            return !TakeTools.CancelScript(tokens,0,voice)&&
                new MatchRu.SpeechAligner().Align(tokens,0,voice,true,true)==tokens.Length;
        }
        foreach(var (written,spoken,incomplete) in new[]{
            ("−3%","минус три процента","три процента"),("-5","минус пять","пять"),
            ("$50","пятьдесят долларов","пятьдесят"),("€ 250","двести пятьдесят евро","двести пятьдесят"),
            ("5,5%","пять целых пять десятых процента","пять пять"),
            ("0,01%","ноль целых одна сотая процента","ноль целых одна сотая"),
            ("20","двадцать","два двадцать"),("500","пятьсот","пять пятьсот")}){
            check(Complete("Итого "+written+".","итого "+spoken)&&!Complete("Итого "+written+".","итого "+incomplete),
                "preserve amounts, units and signs in speech "+written);
        }
        check(Complete("Открываю артист-страницу","открываю артист эм страницу")&&
            Complete("Открываю артист-страницу","открываю артист ст страницу")&&
            !Complete("Открываю артист-страницу","открываю артист не страницу")&&
            !Complete("Открываю артист-страницу","открываю артист страницу отмена"),"compound label hesitation and cancellation");
        check(Complete("Открою раздел песен","открою раздел песен песен")&&
            !Complete("Открою раздел песен","открою раздел песен другое")&&
            !Complete("Открою раздел песен","открою раздел песен нет"),"bounded final word repetition");
        var mixed=MatchRu.Words("Вчера здесь мы проверяли микрофон открою раздел песен");
        foreach(string stop in new[]{"не","нет","стоп","отмени","отмена","[unk]","пауза","отбой"}){
            var engine=new MatchRu.SpeechAligner();
            int at=engine.Align(mixed,0,"вчера здесь "+stop+" мы проверяли микрофон открою раздел песен",true,true,5);
            check(at<=5&&engine.Align(mixed,at,"раздел песен",true,true,5)<mixed.Length,"veto before command boundary "+stop);
        }
        check(Complete("Сначала проверю студию","сначала сначала проверю студию")&&
            Complete("Давайте сначала послушаем оригинал","давайте сначала сначала послушаем оригинал")&&
            !Complete("Сначала проверю студию","сначала проверю сначала студию"),"scripted first word versus an aborted take");
        check(Complete("Встречаем Новый год","встречаем новый год год")&&
            Complete("За первое место сто алмазов","за первое место сто алмазов эм алмазов")&&
            Complete("Формат один к одному","формат один к одному одному")&&
            !Complete("Формат один к одному","формат один к одному другому")&&
            !Complete("Итого 50 рублей","итого пятьдесят рублей долларов")&&
            !Complete("Итого 50 рублей","итого пятьдесят рублей не рублей")&&
            !Complete("Итого 50 рублей","итого пятьдесят рублей эм")&&
            !Complete("Итого 50","итого пятьдесят пятьдесят")&&
            !Complete("Цена пять","цена пять шесть")&&
            !Complete("Нажми Неон","нажми не неон"),"exact terminal echoes preserve quantities and vetoes");
        check(Complete("Тут он не нужен","тут он он не нужен")&&
            Complete("Тут он не нужен","тут он эм он не нужен")&&
            Complete("Моя артист-страница","моя артист страница эм артист страница")&&
            !Complete("Моя артист-страница","моя артист страница эм артист не страница")&&
            !Complete("Тут он не нужен","тут он не эм не нужен")&&
            !Complete("Тут он не нужен","тут он не не нужен"),"repetitions cannot insert another negative");
        var tagged=MatchRu.Words("Для этой песни он не нужен");
        check(!TakeTools.CancelScript(tagged,0,"для этой эм песни он не нужен")&&
            !TakeTools.CancelScript(tagged,3,"для этой песни он не нужен")&&
            TakeTools.CancelScript(tagged,3,"для этой песни он не не нужен")&&
            TakeTools.CancelScript(tagged,3,"для этой песни он не нужен стоп"),"negative still has to match on a restart");
        foreach(string word in new[]{"восьми","пятнадцатого","двухсот","второй","первой","восьмидесяти","половины","никому","ничем"}){
            var tokens=MatchRu.Words("Здесь было "+word+" гостей на встрече");
            check(new MatchRu.SpeechAligner().Align(tokens,0,"здесь было гостей на встрече",true,false)==2,"protected fact "+word);
        }
    }
    static void CheckLive(Action<bool,string> check){
        void Read(string label,string script,int expected,params string[] utterances){
            var t=MatchRu.Words(script);
            var engine=new MatchRu.SpeechAligner();
            int at=0;
            foreach(string raw in utterances){
                int preview=engine.Align(t,at,raw,false,false);
                if(preview<at||preview>t.Length)throw new InvalidOperationException("invalid preview");
                at=engine.Align(t,at,raw,true,false);
            }
            check(at==(expected<0?t.Length:expected),label+" at "+at);
        }
        const string example="Давайте вместе посмотрим как работает новая студия";
        Read("short paraphrase",example,-1,"давайте мы с вами посмотрим как работает новая студия");
        Read("return over a pause",example,-1,"давайте","посмотрим","как работает новая студия");
        Read("restart on a syllable",example,-1,"давайте вместе пос пос посмотрим как работает новая студия");
        Read("long aside and replay",example,-1,"давайте вместе у меня здесь ещё есть отступление на минутку","давайте вместе посмотрим как работает новая студия");
        Read("missing first word","Открою раздел с песнями",-1,"раздел с песнями");
        Read("after three skipped words",example,-1,"давайте работает новая студия");
        Read("skip a modifier before the final word","Давайте проверим наш микрофон",-1,"давайте проверим микрофон");
        Read("keep a missing negative","Я сегодня не согласен",2,"я сегодня согласен");
        Read("protect negation in a long line","Мы не отправляем заявки автоматически",1,"мы отправляем заявки автоматически");
        Read("protect negation across pause","Алмазы здесь не используются для оплаты релиза",2,"алмазы здесь","используются для оплаты релиза");
        Read("protect an amount","Отправим десять тысяч рублей завтра",1,"отправим рублей завтра");
        Read("protect a date","Встреча первого января в Москве",1,"встреча января в москве");
        Read("protect final unit","Прошло десять минут записи",2,"прошло десять записи");
        foreach(string script in new[]{"Для примера эта кнопка просто не нужна","Иногда ролик записан а потом не можешь найти нужный файл"}){
            var t=MatchRu.Words(script);
            for(int i=1;i<t.Length;i++){
                var engine=new MatchRu.SpeechAligner();
                string left=string.Join(' ',t[..i].Select(MatchRu.Say)),right=string.Join(' ',t[i..].Select(MatchRu.Say));
                int at=engine.Align(t,0,left,true,true);
                check(at==i&&!TakeTools.CancelScript(t,0,left)&&!TakeTools.CancelScript(t,at,right)&&
                      engine.Align(t,at,right,true,true)==t.Length,"split negative phrase "+i);
            }
        }
        Read("play in Russian","Нажимаю Play",-1,"нажимаю плэй");
        Read("telegram inflection and skipped adjective","В Телеграме у нас есть свой чат для общения",-1,"телеграмме у нас есть чат для общения");
        Read("inflected verb across pause","Вписываете новый текст",-1,"вписывает","е новый текст");
        Read("do not complete a partial verb","Всё проработано",1,"все проработан");
        Read("complete inflected verb","Всё проработано",-1,"все проработан о");
        Read("a single future word cannot pull text",example,0,"работает");
        Read("no unique return","Начнём сегодня мы открываем студию потом мы открываем студию звука",1,"начнём мы открываем студию");
        Read("late unrelated pair",example,0,"новая студия");
        Read("weak words alone","Сейчас у нас будет новый выпуск",0,"у нас");
        Read("no advance in silence",example,1,"давайте","[unk]","","эм");
        Read("no jump to repeated words","Очень очень хорошо",1,"очень хорошо");
        var stream=new MatchRu.SpeechAligner();
        var text=MatchRu.Words(example);
        check(stream.Align(text,0,"давайте посмотрим как работает",false,false)==5&&
            stream.Align(text,0,"давайте вместе",true,false)==2,"discard a revised speculative recovery");
        stream.Reset();
        stream.Align(text,0,"вместе",true,false);
        stream.Reset();
        check(stream.Align(text,0,"посмотрим",true,false)==0,"reset cannot bridge two takes");
        const string cmd="открою раздел с песнями";
        var command=MatchRu.Words(cmd);
        foreach(var stop in new[]{"не","нет","отмена","стоп","стой","остановись","погоди","пауза","отбой","минутку","[unk]"}){
            stream.Reset();
            int first=stream.Align(command,0,"открою раздел",true,true);
            int cancel=stream.Align(command,first,stop,true,true);
            int tail=stream.Align(command,cancel,"с песнями",true,true);
            check(first==2&&cancel==0&&tail==0&&stream.Align(command,tail,cmd,true,true)==4,
                "cancel across final hypotheses: "+stop);
        }
        var mixed=MatchRu.Words("Сегодня быстро проверим микрофон "+cmd);
        int Run(string phrase)=>new MatchRu.SpeechAligner().Align(mixed,0,phrase,true,true,4);
        check(Run("сегодня проверим микрофон "+cmd)==mixed.Length,"free prologue then a complete action");
        check(Run("сегодня быстро проверим "+cmd)==mixed.Length,"return on a verified command start");
        check(Run("сегодня быстро проверим не проверим "+cmd)<mixed.Length,"replay cannot hide negation at a boundary");
        check(Run("сегодня быстро проверим микрофон раздел с песнями")<mixed.Length,"command start cannot be inferred");
        check(Run("сегодня быстро проверим микрофон открою с песнями")<mixed.Length,"command interior cannot be inferred");
        check(Run("сегодня быстро проверим микрофон открою открою раздел с песнями")==mixed.Length,"stammer without dropping a command word");
    }
}
