namespace Studio;

static class SpeechChecks {
    public static void Run(Action<bool,string> check){
        void Test(string label,string script,string spoken,int expected,int committed=0){
            int end=MatchRu.Align(MatchRu.Words(script),committed,spoken);
            check(end==expected,$"{label} (expected {expected}, got {end})");
        }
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
}
