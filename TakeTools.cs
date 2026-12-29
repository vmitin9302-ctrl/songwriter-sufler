using System.Text.RegularExpressions;
namespace Studio;

static class TakeTools {
    internal static bool Vocal(string tag)=>tag is "@ТРЕК" or "@СТУДИЯ_ВОКАЛ" or "@УЛУЧШИТЬ_ЗВУЧАНИЕ";
    internal static bool Instrument(string tag)=>tag is "@ИНСТРУМЕНТАЛ" or "@СТУДИЯ_МУЗЫКА";
    internal static bool CancelScript(string[] tokens,int offset,string heard){
        if(!Veto(heard))return false;
        // Explicit abort words always win. A scripted negation may be the
        // first or the last word of a partial, but only in its exact place.
        return !MatchRu.LiteralFragment(tokens,offset,heard)||
            Lex(heard).Any(word=>word is not ("не" or "нет")&&Veto(word));
    }
    internal static bool Retake(string raw)=>Clean(raw) is "давай еще раз" or "повторим дубль";
    public static string Clean(string raw)=>Regex.Replace(raw.ToLowerInvariant().Replace('ё','е').Trim().TrimEnd('.','!'),@"\s+"," ");
    public static bool Veto(string raw)=>Regex.IsMatch(Clean(raw),@"\b(нет|не|стоп|отбой|погоди|подожди|отмена|отмени|отменяю|подождите|стой|отменить|пауза|остановись|ошибся)\b");
    internal static string Requires(IEnumerable<Cue> remaining,string vocal,string instrument){
        var tags=remaining.Select(c=>c.Action).ToArray();
        bool v=tags.Any(Vocal),i=tags.Any(Instrument);
        static bool Valid(string name)=>name is {Length:>0 and <=160}&&name.Any(char.IsLetterOrDigit)&&!Regex.IsMatch(name,@"[\p{Cc}\p{Cf}]");
        var need=new List<string>();
        if(v&&!Valid(vocal))need.Add("песни с вокалом");
        if(i&&!Valid(instrument))need.Add("инструментала");
        if(need.Count>0)return "Для оставшихся сцен укажи точные названия "+string.Join(" и ",need)+" в «Треках для показа».";
        if(i&&v&&string.Equals(vocal,instrument,StringComparison.OrdinalIgnoreCase))return "Для двух примеров выбери разные треки с уникальными названиями.";
        return "";
    }
    internal static int InvalidTags(string source,IEnumerable<Cue> cues){
        var result=new TextTools.Diagnostics();
        TextTools.Parse(source,result);
        return result.Invalid;
    }
    internal static bool CanAlign(string heard,string expected,double score){
        if(string.IsNullOrWhiteSpace(heard)||!double.IsFinite(score)||score<.79||score>1.01||Veto(heard)||Retake(heard))return false;
        var a=Lex(heard);var b=Lex(expected);
        if(a.Length<3||b.Length<4||a.Length<b.Length*.57||a.Length>b.Length*1.65)return false;
        if(Veto(expected)||expected.IndexOfAny(['%','₽','$','€'])>=0||
           b.Any(MatchRu.Required)||a.Any(MatchRu.Required))return false;
        int anchors=b.Where(w=>w.Length>=4&&a.Contains(w)).Distinct().Count();
        return anchors>=2||score>=.90&&anchors>=1;
    }
    internal static string[] Lex(string s)=>Regex.Matches(Clean(s),@"[а-яa-z0-9]+").Select(m=>m.Value).ToArray();

    // A single, bounded substitution surrounded by two matching words. Propose
    // it only on repetition, never edit the dictionary without confirmation.
    internal static string Suggest(string expected,string actual){
        if(string.IsNullOrWhiteSpace(actual)||Veto(actual)||Retake(actual))return "";
        var a=Lex(expected);var b=Lex(actual);
        if(a.Length<3||a.Length!=b.Length||a.Length>26)return "";
        int at=-1;
        for(int i=0;i<a.Length;i++)if(a[i]!=b[i]){
            if(at>=0||i==0||i==a.Length-1)return "";
            at=i;
        }
        if(at<0||a[at].Length<5||b[at].Length<4||!Regex.IsMatch(a[at]+b[at],"^[а-я]+$")||
           a[at][..2]!=b[at][..2]||Math.Abs(a[at].Length-b[at].Length)>3)return "";
        return a[at]+" = "+b[at];
    }
    internal static void Check(Action<bool,string> ok){
        var cues=TextTools.Parse("Раз\n@ТРЕК\nДва\n@СТУДИЯ_МУЗЫКА\nТри\n@ОШИБКА");
        ok(Requires(cues,"","")!=""&&Requires(cues,"Зима","")!=""&&Requires(cues,"Зима","Зима")!=""&&
           Requires(cues,"Зима","Осень")==""&&Requires(cues.Skip(1),"","Осень")=="","preflight track names for remaining cues only");
        ok(InvalidTags("Раз\n@ТРЕК\nДва\n@СТУДИЯ_МУЗЫКА\nТри\n@ОШИБКА",cues)==1,"unsupported action reported before recording");
        var neg=MatchRu.Words("Здесь он просто не нужен");
        ok(!CancelScript(neg,0,"здесь он просто не")&&!CancelScript(neg,3,"не нужен")&&
           CancelScript(neg,0,"не нужен")&&CancelScript(neg,3,"не нужен стоп")&&
           CancelScript(MatchRu.Words("Стоп"),0,"стоп"),"scripted negation at the confirmed cursor only");
        ok(!CanAlign("Давайте опубликуем наши песни сегодня","Давайте опубликуем наши песни десятого января",.97)&&
           !CanAlign("Я отправлю рублей сегодня","Я отправлю десять тысяч рублей сегодня",.99),"no inferred dates or payments");
        ok(Retake("Давай ещё раз!")&&!Retake("не давай ещё раз")&&!Retake("давай еще раз споем"),"explicit whole phrase retake");
        ok(Suggest("Выбираю готовую композицию","выбираю готовые композицию")=="готовую = готовые"&&Suggest("Мы тут будем","мы не будем")=="","bounded pronunciation suggestion");
        ok(CanAlign("Посмотрим где хранятся наши композиции","Давайте посмотрим, где хранятся наши песни.",.82)&&
           !CanAlign("пока не открываем песни","пока открываем наши песни",.95)&&
           !CanAlign("посмотрим наши песни","мы продаем билеты сегодня",.98),"semantic reading requires corroboration");
    }
}
