using System.Text.RegularExpressions;
namespace Studio;

// Small offline grammar for navigation. Each target has one reviewed tag, a
// canonical button name and a few declensions or full examples. A question,
// a quotation in running speech, a second goal or an unknown word cannot be
// discarded to make a match. No substring search, similarity or best guess.
public static class IntentRu {
    internal sealed record Endpoint(string Tag,string Name,string Forms,string Examples);
    internal const string Marker="⧉";
    internal static readonly Endpoint[] Endpoints=[
        new("@ПЕСНИ","песни",
            "мои песни|наши песни|мои композиции|наши композиции|мои треки|наши треки|свои песни|к песням|к моим песням|к нашим песням|к моим трекам|к нашим трекам|к нашим композициям|к моим композициям|с песнями|с моими песнями|с нашими песнями|список песен|к списку песен|библиотеку песен|нашу библиотеку песен|к библиотеке песен",
            "давайте зайдём в наши песни|теперь переходим к песням|посмотрим где хранятся наши композиции|откроем раздел песни|зайдём в мои песни|перейдём к нашим песням|открываю раздел песни|посмотрим где хранятся наши песни|посмотрим где хранятся мои песни|посмотрим где хранятся наши треки|посмотрим где хранятся мои треки|посмотрим где хранятся мои композиции|посмотрим где лежат наши песни|посмотрим где находятся наши песни|вернёмся к моим трекам"),
        new("@ГЛАВНАЯ","главная","главную|главную страницу|главная страница|главное меню|к главной странице",
            "вернёмся на главную|возвращаемся на главную страницу|перейдём на главную"),
        new("@МЕДИА","медиа","мои медиа|медиа раздел|с фото и видео|галерею медиа",
            "давайте зайдём в медиа|переходим в раздел медиа"),
        new("@ФОТОКОНКУРС","фотоконкурс","фото конкурс|новогодний фотоконкурс|к фото конкурсу|к фотоконкурс у|к конкурсу фотографий",
            "снова открываю фотоконкурс|теперь переходим к фото конкурсу"),
        new("@ПРАВИЛА","правила конкурса","правила фотоконкурса|к правилам конкурса|к правилам фотоконкурса",
            "посмотрим правила конкурса"),
        new("@АРТИСТ","моя артист страница","мою артист страницу|страницу артиста|страница артиста|артист страницу|к странице артиста|мою страницу артиста",
            "давайте откроем страницу артиста|перейдём на мою артист страницу"),
        new("@ВСЕ_ФУНКЦИИ","все функции","ко всем функциям|все инструменты|дополнительные функции|список всех функций",
            "теперь откроем все функции|посмотрим все инструменты"),
        new("@МОИ_ТЕКСТЫ","мои тексты","наши тексты|к моим текстам|к нашим текстам|библиотеку текстов|с моими текстами",
            "зайдём в мои тексты|посмотрим где хранятся мои тексты"),
        new("@ЧАРТЫ","чарты","музыкальные чарты|к чарт ам","посмотрим чарты"),
        new("@ТАРИФЫ","тарифы","тарифные планы|к тарифам|список тарифов","давайте посмотрим тарифы"),
        new("@КАРАОКЕ","караоке","караоке видео|видео караоке|к караоке","откроем раздел караоке"),
        new("@ВИДЕООБЛОЖКА","видео обложка","видео обложку|к видео обложке","перейдём к видео обложке"),
        new("@ВИДЕОШАБЛОНЫ","видео шаблоны","к видео шаблонам|шаблоны для видео","посмотрим видео шаблоны"),
        new("@СУБТИТРЫ","субтитры на видео","субтитры|субтитры для видео","откроем раздел субтитры"),
        new("@ОЗВУЧИТЬ_ТЕКСТ","озвучка текста","озвучку текста|к озвучке текста|озвучку|к озвучке","перейдём к озвучке текста"),
        new("@НОВОГОДНЯЯ_ОТКРЫТКА","новогодняя открытка","новогоднюю открытку|к новогодней открытке|открытку на новый год",
            "перейдём к новогодней открытке"),
        new("@ТОНАЛЬНОСТЬ","изменить тональность","изменение тональности|к изменению тональности","откроем изменение тональности"),
        new("@ОБРЕЗАТЬ_ПЕСНЮ","обрезать песню","обрезку песни|к обрезке песни|обрезку трека","перейдём к обрезке песни"),
        new("@УБРАТЬ_ВОКАЛ","убрать вокал","отделение вокала|к отделению вокала","откроем раздел убрать вокал"),
        new("@СТЕМЫ","разделить на сте мы","разделение на сте мы|к разделению на дорожки","откроем разделение на сте мы")
    ];

    // Hints are acoustic evidence only. Give the recognizer paths to reject
    // plausible competing phrases rather than forcing speech onto an action.
    static readonly string[] Reject=[
        "иногда мы","иногда мы заходим","обычно мы","когда мы","всегда мы","кто","никогда не",
        "я сказал откроем","если мы откроем","совсем не","не открываем","теперь не переходим",
        "не зайдём","пока нет","не переходим к песням","переходим не к песням",
        "не надо","вопрос","допустим","например","после","можно","только","сейчас не","вы уже",
        "сюда мы пока заходить не будем","не будем заходить в","давайте не будем","мы не будем",
        "не надо открывать","не нужно переходить","отмена перехода","не открывайте","не будем нажимать",
        "как открыть","если откроем","если мы","мы пока","здесь находятся","в этом разделе",
        "где хранятся","я сказал","я просто сказал","сказали","скажем","как попасть","как мы",
        "потом","позже","пока","не будем","пока не надо","или","а не","нет","стоп","не надо","отмена","отбой",
        "ваши песни","и оплатим","и отправь сообщение","и удалим","и отправим","и заплатим","наши письма","наши фотографии","песни и","песни или медиа","в песни и","не к песням","к песням стоп"
    ];
    static readonly string[] Open=["открой","открываю","открываем","откроем","нажми","нажимаю","нажмём","посмотрим"];
    static readonly string[] Go=["перейди","перейдём","переходим","перехожу","зайдём","заходим","вернёмся","возвращаемся","вернусь","идём"];
    static readonly string[] Intro=["а теперь давайте","теперь давайте","а теперь","и теперь","а давайте","давайте","давай","теперь","сейчас","далее"];
    static readonly string[] Parts=["в раздел","в меню","вкладку","на вкладку","раздел","на кнопку","кнопку","к разделу","в","на"];
    static readonly Regex Unsafe=new(@"[^а-яё\s,—«»!.-]|\b(?:не|нет|никогда|ни|нельзя|отмен[а-яё]*|стоп|стой|отбой|подожди|пауза|остановись|погоди|позже|потом|пока|вместо|или|если|зачем|почему|как|будем)\b",RegexOptions.Compiled);
    static readonly Regex Spacing=new(@"[\s,—«»-]+",RegexOptions.Compiled);
    static string Fold(string value)=>value.Replace('ё','е')
        .Replace("фотоконкурсу","фото конкурсу").Replace("чартам","чарт ам")
        .Replace("видеообложк","видео обложк").Replace("видеошаблон","видео шаблон").Replace("стемы","сте мы");
    static string Clean(string raw){
        if(string.IsNullOrWhiteSpace(raw)||raw.Length>160)return "";
        var value=raw.ToLowerInvariant().Trim().TrimEnd('.','!');
        if(value.Contains('.')||value.Contains('!')||Unsafe.IsMatch(value))return "";
        return Fold(Spacing.Replace(value," ").Trim());
    }
    static string After(string value,string prefix)=>
        value.StartsWith(prefix+" ",StringComparison.Ordinal)?value[(prefix.Length+1)..]:"";

    static readonly Dictionary<string,string> FormIndex=new(StringComparer.Ordinal);
    static readonly Dictionary<string,string> ExampleIndex=new(StringComparer.Ordinal);
    static readonly Dictionary<string,string[]> Phrases=new(StringComparer.Ordinal);
    static IntentRu(){
        static void Add(Dictionary<string,string> map,string text,string tag){
            var key=Fold(text);
            if(map.TryGetValue(key,out var prior)&&prior!=tag)map[key]="";
            else map[key]=tag;
        }
        foreach(var item in Endpoints){
            var forms=item.Forms.Split('|').Prepend(item.Name).ToArray();
            var examples=item.Examples.Split('|');
            foreach(var form in forms)Add(FormIndex,form,item.Tag);
            foreach(var sample in examples)Add(ExampleIndex,sample,item.Tag);
            Phrases[item.Tag]=forms.Concat(examples).Concat(["открой "+item.Name,"открываю "+item.Name,
                "откроем "+item.Name,"нажми "+item.Name,"не открой "+item.Name,"не открывай "+item.Name]).ToArray();
        }
    }
    static string Resolve(string phrase){
        string line=Clean(phrase);
        if(line.Length==0)return "";
        string tag=null;
        void Vote(string found){
            if(found!=null)tag=tag==null||tag==found?found:"";
        }
        void Parse(string s){
            Vote(ExampleIndex.GetValueOrDefault(s));
            foreach(var verb in Open.Concat(Go)){
                string rest=After(s,Fold(verb));
                if(rest=="")continue;
                bool travel=Go.Contains(verb);
                // Vosk can absorb a brief /в/ between «зайдём» and «мои».
                // Only the complete destination can follow that verb.
                if(!travel||verb=="зайдём"||rest.StartsWith("к ",StringComparison.Ordinal)||rest.StartsWith("ко ",StringComparison.Ordinal))
                    Vote(FormIndex.GetValueOrDefault(rest));
                foreach(var prefix in Parts){
                    string target=After(rest,prefix);
                    if(target.Length>0)Vote(FormIndex.GetValueOrDefault(target));
                }
            }
        }
        Parse(line);
        foreach(var start in Intro){
            string rest=After(line,start);
            if(rest!="")Parse(rest);
        }
        return tag??"";
    }
    public static bool Matches(string phrase,string tag)=>
        !string.IsNullOrEmpty(tag)&&Phrases.ContainsKey(tag)&&Resolve(phrase)==tag;

    static readonly string[] NegativePhrases=["давайте не","теперь не","не откроем","не перейдём","не открываем",
            "не переходим","не заходим","давайте не заходить","посмотрим не","если откроем"];
    static IEnumerable<string> SharedGrammar(){
        foreach(var phrase in Reject)yield return phrase;
        foreach(var prefix in Intro)yield return prefix;
        foreach(var prefix in Parts)yield return prefix;
        foreach(var phrase in NegativePhrases)
            yield return phrase;
        foreach(var verb in Open.Concat(Go)){
            yield return verb;
            yield return "не "+verb;
            yield return "как "+verb;
            yield return verb+" не";
            yield return verb+" в";
            yield return verb+" раздел";
        }
    }
    public static string[] Hints(string tag){
        if(tag==null||!Phrases.TryGetValue(tag,out var phrases))return [];
        var hints=SharedGrammar().Concat(phrases).Distinct().ToList();
        // Single-target mode lacks the many command examples on a full screen.
        // Weight explicit openings as well as their negatives in Vosk's bigrams.
        string name=Endpoints.First(e=>e.Tag==tag).Name;
        for(int i=0;i<8;i++){
            hints.AddRange(["открой "+name,"открываю раздел "+name,"не открой "+name,"не открываю раздел "+name]);
        }
        return hints.ToArray();
    }

    internal sealed class Screen {
        readonly Dictionary<string,string> targets=new(StringComparer.Ordinal);
        internal Screen(HashSet<string> input){
            foreach(var item in Endpoints)
                if(input.Contains(Marker+item.Tag)&&input.Contains(item.Name))targets.Add(item.Tag,item.Name);
        }
        internal string Match(string text)=>targets.Count==0?null:targets.GetValueOrDefault(Resolve(text));
        internal IEnumerable<string> Grammar(){
            if(targets.Count==0)yield break;
            foreach(var phrase in SharedGrammar())yield return phrase;
            foreach(var tag in targets.Keys){
                foreach(var phrase in Phrases[tag])yield return phrase;
                // The bundled lexicon lacks «фотоконкурсу». Keep the final
                // vowel audible without relaxing the end-of-speech guard.
                if(tag=="@ФОТОКОНКУРС")
                    for(int i=0;i<10;i++)yield return "к фотоконкурс у";
            }
        }
    }
    static readonly string[] RejectedExamples=["сюда мы пока заходить не будем","не откроем песни","если откроем песни","откроем песни потом",
            "песни","откроем песни и медиа","теперь переходим не к песням","откроем песни стоп","я сказал откроем песни",
            "посмотрим где хранятся наши композиции [unk]","как открыть песни?","откроем песни?"];
    internal static void Check(Action<bool,string> check){
        string[] examples=["Давайте зайдём в наши песни","Теперь переходим к песням",
            "Посмотрим, где хранятся наши композиции.","Откроем раздел «Песни»"];
        check(examples.All(s=>Matches(s,"@ПЕСНИ")&&!Matches(s,"@МЕДИА")),"paraphrased navigation uses full destination");
        check(RejectedExamples
            .All(s=>!Matches(s,"@ПЕСНИ"))&&!Matches("откроем студию","@СТУДИЯ_ВОКАЛ")&&Hints("@ТРЕК").Length==0,
            "no guesses on cancellation, discourse, competing targets or unrelated tags");
        check(new Screen(["песни"]).Match(examples[0])==null&&
            new Screen([Marker+"@ПЕСНИ","песни"]).Match(examples[0])=="песни","active click capability required for navigation");
    }
}
