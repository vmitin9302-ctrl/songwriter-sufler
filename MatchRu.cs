using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
namespace Studio;
public static class MatchRu {
    static readonly Regex Rx=new(@"\[unk\]|[а-яёa-z0-9]+", RegexOptions.IgnoreCase|RegexOptions.Compiled);
    static readonly Dictionary<string,string> Names=new(){
        ["сонграйтер"]="сонг рай тёр",["сонграйтера"]="сонг рай тера",["сонграйтере"]="сонг рай те ре",
        ["сонграйтеру"]="сонг рай те ру",["сонграйтером"]="сонг рай тёр ом",["songwriter"]="сонг рай тёр",
        ["флудилка"]="флуд ил ка",["флудилке"]="флуд ил ке",["флудилку"]="флуд ил ку",
        ["gpt"]="джи пи ти",["chatgpt"]="чат джи пи ти",["чатгпт"]="чат джи пи ти",
        // These spellings are absent from the bundled Russian vocabulary.
        // Match the complete pronunciation while keeping the display word intact.
        ["телеграме"]="телеграмме",["телеграма"]="телеграмма",["телеграму"]="телеграмму",["телеграмом"]="телеграм ом",
        ["вписываете"]="вписывает е",["проработано"]="проработан о",
        ["telegram"]="телеграм",["youtube"]="ютуб",["max"]="макс",["vk"]="вэ ка",["qr"]="кью ар",
        ["mp3"]="эм пэ три",["mp4"]="эм пэ четыре",["ai"]="эй ай",["ии"]="и и",["obs"]="о би эс",["нейросети"]="нейро сети",
        ["скачанного"]="скачан ного",["куар"]="ку ар",["флудилки"]="флуд ил ки",["нейросетей"]="нейро сетей",["релизам"]="релиз ам",
        ["визуализатор"]="визу али затор",["фотошаблоны"]="фото шаблоны",
        ["вк"]="вэ ка",["wav"]="вэйв",["pdf"]="пи ди эф",["api"]="эй пи ай",
        ["суфлёра"]="суфлёр а",["дословные"]="до слов ные",["сверяй"]="с веря й",
        ["звукорежиссуры"]="звуко режиссуры",["записанном"]="записан ном",["таймкоды"]="тайм коды",
        ["запрошен"]="зап рошен",["генеративные"]="гене рати вные",["реферальные"]="ре фер альные",
        ["видеоинструкции"]="видео инструкции",["припевы"]="припев ы",["исключаемые"]="исключаем ые",
        ["генеративной"]="гене рати вной",["генерацией"]="гене рацией",["экспериментальности"]="экспериментально сти",
        ["промте"]="пром те",["аудиофайла"]="аудио файла",["общедоступную"]="обще доступную",
        ["скачанных"]="скачан ных",["инструментала"]="инструмент ала",["применёнными"]="применён ными",
        ["стереобаланс"]="стерео баланс",["басовая"]="басова я",["лимитер"]="лимит ер",
        ["реверберация"]="ревер бера ция",["шумоподавление"]="шум о подавление",["стереоширина"]="стерео ширина",
        ["воспринимаемую"]="воспринимаем ую",["стереокартины"]="стерео картины",["проверочная"]="провер очная",
        ["пересоздать"]="пере создать",["проверочную"]="провер очную",["фотошаблонов"]="фото шаблонов",
        ["стикера"]="стикер а",["взаимоисключающими"]="взаимо исключающим и",["статичного"]="статично го",
        ["прослушиваем"]="про слу шива ем",["клонированный"]="кло ниро ванный",["выразительном"]="выразитель ном",
        ["реагирующая"]="реагирую щая",["обрезаются"]="обрезают ся",["аудиоэквалайзер"]="аудио эквалайзер",
        ["правообладателе"]="право об лада теле",["прослушиваниях"]="прослушивания х",["ежеквартальные"]="еже квартальные",
        ["ботах"]="бот ах",["инструменталом"]="инструментал ом",["дословное"]="дословно е",
        ["стемы"]="сте мы",["видеошаблоны"]="видео шаблоны",["видеообложка"]="видео обложка",
        ["нейроаватар"]="нейро аватар",["видеообложку"]="видео обложку",["нейроаватара"]="нейро аватара",
        ["сбп"]="эс бэ пэ",["wild"]="вайлд",["de"]="де",
        ["esser"]="эс сер",["pro"]="про",["4k"]="четыре ка",
        ["grok"]="гро к",["seedance"]="сид данс",["veo"]="ве о",
        ["polaroid"]="полароид",["verse"]="верс",["chorus"]="хорус",
        ["end"]="энд",["dorian"]="до ри ан",["lydian"]="ли ди ан",
        ["mode"]="мод",["gif"]="гиф",["minimax"]="мини макс",
        ["h3"]="эйч три",["2k"]="два ка",["fast"]="фаст",
        ["video"]="видео",
        ["play"]="плей",["live"]="лайв",["vst"]="ви эс ти",["fps"]="эф пи эс",["чатgpt"]="чат джи пи ти"
    };
    // A recognizer may be building grammar on a worker thread when the dictionary changes.
    // Replace both the dictionary and its cache together. Releasing a script releases its keys.
    sealed class Vocabulary(Dictionary<string,string> personal){
        readonly ConditionalWeakTable<string,Word> cache=new();
        Word Compile(string token)=>Prepare(token,personal);
        public Word Get(string token)=>cache.TryGetValue(token,out var w)?w:cache.GetValue(token,Compile);
    }
    static volatile Vocabulary vocabulary=new(new());
    sealed record Word(string[] Speech,string[][] Matches,bool Required=false);
    // Never recover across a missing fact. Match on complete lexical tokens
    // (including written-out numbers), not arbitrary substrings of a word.
    static readonly Regex RequiredPart=new(
        @"^(?:не|нет|ни|без|никогда|нельзя|никак|никто|ничего|никого|никому|ничему|ничем|никем|никак(?:ой|их|ая|ое|ими|ую|им|ому|ого)|" +
        @"н[оу]л[ьяюе]|один|одна|одно|одну|одн(?:ого|ой|ом|ому)|дв[ае]|двух|двум|тр[иёе]х?|четыр(?:е|ех)|" +
        @"(?:пят|шест|сем|восем|девят|десят)[ьи]|одиннадцат[ьи]|двенадцат[ьи]|тринадцат[ьи]|четырнадцат[ьи]|" +
        @"(?:пят|шест|сем|восем|девят)надцат[ьи]|двадцат[ьи]|тридцат[ьи]|сорок[а]?|(?:пят|шест|сем|восем)ьдесят|девяност[оа]|" +
        @"восьм(?:и|ью)|(?:пят|шест|сем|девят|десят)ью|(?:пяти|шести|семи|восьми)десяти|" +
        @"(?:двух|трех|четырех|пяти|шести|семи|восьми|девяти)сот|полтор[аы]|полутора|половин[аыеу]|четверт[ьи]|сотн[яиею]|" +
        @"сто|дв[еау]сти|триста|четыреста|(?:пят|шест|сем|восем|девят)ьсот|тысяч[а-я]*|миллион[а-я]*|миллиард[а-я]*|" +
        @"(?:перв|втор|трет|четверт|пят|шест|седьм|восьм|девят|десят|(?:один|две|три|четыр|пят|шест|сем|восем|девят)надцат|двадцат|тридцат|сороков)(?:ый|ий|ой|ое|ее|ого|его|ом|ем|ую|ая|ых|ым|ому)|" +
        @"(?:январ|феврал|март|апрел|ма[йяею]|июн|июл|август|сентябр|октябр|ноябр|декабр)[ьяаею]?|" +
        @"год[ауе]?|лет|месяц(?:а|ев)?|день|дней|дня|сутки|час(?:а|ов)?|минут[аыу]?|секунд[аыу]?|мс|кг|мб|гб|гц|кгц|дб|" +
        @"плюс|минус|руб|рубл(?:ь|я|ей)|евро|доллар(?:а|ов)?|копе(?:ек|йка|йки)|процент(?:а|ов)?|алмаз(?:а|ов)?)$",
        RegexOptions.Compiled|RegexOptions.CultureInvariant);
    internal static bool Required(string display)=>display.Any(c=>char.IsDigit(c)||c is '%' or '$' or '₽' or '€')||
        Parts(Normalize(display).Replace('ё','е')).Any(token=>RequiredPart.IsMatch(token));
    public static void Configure(string raw){
        var d=new Dictionary<string,string>();
        foreach(var line in raw.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
            var m=Regex.Match(line.ToLowerInvariant(),@"^([a-zа-яё0-9]+)\s*=\s*([а-яё ]+)$");
            if(!m.Success||m.Groups[2].Value.Trim()=="")throw new ArgumentException("Напиши по одному слову в строке. Пример — GPT = джи пи ти");
            d[m.Groups[1].Value]=Regex.Replace(m.Groups[2].Value.Trim()," +"," ");
        }
        vocabulary=new Vocabulary(d);
    }
    static readonly string[] Small="ноль один два три четыре пять шесть семь восемь девять десять одиннадцать двенадцать тринадцать четырнадцать пятнадцать шестнадцать семнадцать восемнадцать девятнадцать".Split(' ');
    static readonly string[] Tens="  двадцать тридцать сорок пятьдесят шестьдесят семьдесят восемьдесят девяносто".Split(' ');
    static readonly string[] Hundreds=" сто двести триста четыреста пятьсот шестьсот семьсот восемьсот девятьсот".Split(' ');
    static readonly string[] Groups={"","тысяча тысячи тысяч","миллион миллиона миллионов","миллиард миллиарда миллиардов"};
    static string Number(string s){
        if(s.Length>12||s[0]=='0')return string.Join(" ",s.Select(c=>Small[c-'0']));
        long n=long.Parse(s,System.Globalization.CultureInfo.InvariantCulture);List<string> a=new();
        for(int g=0;n>0;g++,n/=1000){
            int v=(int)(n%1000),r=v%100,u=v%10;
            if(v==0)continue;
            List<string> b=new();
            if(v>=100)b.Add(Hundreds[v/100]);
            if(r>=20)b.Add(Tens[r/10]);
            int k=r<20?r:u;
            if(k>0)b.Add(g==1&&k==1?"одна":g==1&&k==2?"две":Small[k]);
            if(g>0)b.Add(Groups[g].Split(' ')[r>=11&&r<=14?2:u==1?0:u>=2&&u<=4?1:2]);
            a.InsertRange(0,b);
        }
        return string.Join(" ",a);
    }
    static readonly Regex Thousands=new(@"(?<=[0-9])[ \u00a0\u202f]+(?=[0-9]{3}(?:\D|$))",RegexOptions.Compiled);
    static readonly Regex Quantity=new(
        @"^[«""(\[]*(?<sign>[+−-]?)\s*(?<before>[$€₽]?)\s*(?<whole>[0-9]{1,12})(?:[,.](?<fraction>[0-9]{1,3}))?\s*(?<after>[%₽$€]?)[.,!?»""\])…:;]*$",
        RegexOptions.Compiled|RegexOptions.NonBacktracking);
    static readonly Regex PricePrefix=new(@"(?<!\S)(?<![0-9]\s+)([$€₽−+])[ \u00a0\u202f]+(?=[0-9])",RegexOptions.Compiled);
    static string Feminine(long n){
        var text=Number(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if(n%100 is 11 or 12)return text;
        return (n%10) switch {1=>text[..^4]+"одна",2=>text[..^3]+"две",_=>text};
    }
    static string Amount(Match m){
        long n=long.Parse(m.Groups["whole"].Value,System.Globalization.CultureInfo.InvariantCulture);
        string decimals=m.Groups["fraction"].Value;
        string sign=m.Groups["sign"].Value switch{""=>"", "+"=>"плюс ",_=>"минус "};
        string price=m.Groups["before"].Value+m.Groups["after"].Value;
        string value=Number(m.Groups["whole"].Value);
        if(decimals.Length>0){
            int fractional=int.Parse(decimals,System.Globalization.CultureInfo.InvariantCulture);
            string scale=decimals.Length switch{1=>"десят",2=>"сот",_=>"тысячн"};
            value=Feminine(n)+Unit(n," целая "," целых "," целых ")+Feminine(fractional)+
                " "+scale+Unit(fractional,"ая","ых","ых");
            n=2; // A fractional quantity takes the genitive singular.
        }
        return sign+value+(price switch{
            "%"=>" "+Unit(n,"процент","процента","процентов"),
            "₽"=>" "+Unit(n,"рубль","рубля","рублей"),
            "$"=>" "+Unit(n,"доллар","доллара","долларов"),
            "€"=>" евро",
            _=>""
        });
    }
    static readonly Regex Time=new(@"^\D*?([0-9]{1,2}):([0-9]{2})[^а-яёa-z0-9]*$",RegexOptions.Compiled);

    static readonly char[] Separators=[' ','\t','\r','\n'];
    static readonly Word UnknownWord=new(["[unk]"],[]);
    static readonly string[] OneForms=["одна","одно","одну"];
    public static string[] Words(string display){
        var words=new List<string>();
        string prefix="";
        // Retain grouped numbers and prefixed amounts as one display token on reparse.
        string joined=Thousands.Replace(display.Replace('\u202f',' ').Replace('\u00a0',' '),"\u202f");
        joined=PricePrefix.Replace(joined,"$1\u202f");
        foreach(string part in joined.Split(Separators,StringSplitOptions.RemoveEmptyEntries)){
            if(Rx.IsMatch(part)){words.Add(prefix+part);prefix="";}
            else if(words.Count>0)words[^1]+=" "+part;
            else prefix+=part+" ";
        }
        return words.ToArray();
    }
    static string Normalize(string s)=>s.ToLowerInvariant().Replace("\u0301","").Replace("\u0300","");
    static string[] Parts(string raw)=>Rx.Matches(raw).Select(m=>m.Value).ToArray();
    static string Unit(long n,string one,string few,string many)=>
        n%100 is >=11 and <=14?many:n%10==1?one:n%10 is >=2 and <=4?few:many;
    static string Pronounce(string s,Dictionary<string,string> personal)=>
        personal.TryGetValue(s,out var v)||Names.TryGetValue(s,out v)?v:
        s.All(char.IsAsciiDigit)?Number(s):s;

    // Only list whole, explicitly accepted pronunciations. No prefix or edit-distance matching.
    static IEnumerable<string> Alternatives(string s){
        if(s.StartsWith("сонг рай ",StringComparison.Ordinal)){
            yield return s.Replace("сонг ","сон ");
            if(s.EndsWith("тера",StringComparison.Ordinal)){yield return "сон рай терра";yield return "сонг рай терра";}
            if(s.EndsWith("тёр",StringComparison.Ordinal)){yield return "сон рай тор";yield return "сонг рай тор";}
            if(s.EndsWith("те ре",StringComparison.Ordinal)){yield return "сон рай тери";yield return "сонг рай тери";}
        }
        if(s=="телеграм")yield return "телеграмм";
        if(s=="вэйв")yield return "вейв";
        if(s=="визу али затор")yield return "визу али за тор";
        if(s=="плей")yield return "плэй";
        if(s=="эм пэ три")yield return "эм пи три";
        if(s=="ютуб")yield return "ютюб";
        if(s=="кью ар"||s.StartsWith("кью ар ",StringComparison.Ordinal))yield return s.Replace("кью ар","ку ар");
        if(s.Contains("одна тысяча"))yield return s.Replace("одна тысяча","тысяча");
    }
    static Word Prepare(string display,Dictionary<string,string> personal){
        string s=Thousands.Replace(Normalize(display),"");
        var parts=Parts(s);
        // A hyphenated form is one display token too. Keep custom entries first.
        if(parts.Length==2&&parts[0]=="сонг"&&s.IndexOfAny(['-','\u2010','\u2011'])>=0&&Names.ContainsKey("сонг"+parts[1])
            &&!parts.Any(personal.ContainsKey))parts=["сонг"+parts[1]];
        if(parts.Length==0||parts.Contains("[unk]"))return UnknownWord;
        bool custom=parts.Any(personal.ContainsKey);
        string primary=string.Join(" ",parts.Select(p=>Pronounce(p,personal)));
        var forms=new List<string>{primary};
        bool literal=!custom;
        if(s.Any(char.IsAsciiDigit)&&Quantity.Match(s) is {Success:true} q&&
           (q.Groups["before"].Length+q.Groups["after"].Length==1||q.Groups["sign"].Length!=0||
            q.Groups["fraction"].Length!=0&&s.Contains(','))){
            forms[0]=Amount(q);
            literal=false;
        }
        else if(!custom&&parts.Length==2&&Time.Match(s) is {Success:true} clock&&
                int.Parse(clock.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)<24&&int.Parse(clock.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture)<60){
            int hour=int.Parse(clock.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
            var hours=Number(hour.ToString(System.Globalization.CultureInfo.InvariantCulture));
            forms[0]=hours+" "+Number(clock.Groups[2].Value);
            if(clock.Groups[2].Value=="00")forms.Add(hours+" "+Unit(hour,"час","часа","часов"));
        }
        else if(!custom&&parts.Length==1&&parts[0].All(char.IsAsciiDigit)){
            if(primary=="два")forms.Add("две");
            if(primary=="один")forms.AddRange(OneForms);
        }
        if(!custom)forms.AddRange(Alternatives(forms[0]));
        var speech=forms.Distinct().ToArray();
        if(literal)forms.Add(string.Join(" ",parts));
        var matches=forms.Select(f=>f.Replace('ё','е')).Distinct().Select(f=>f.Split(' '))
            .OrderByDescending(f=>f.Length).ToArray();
        return new Word(speech,matches,Required(display));
    }
    public static string Say(string display)=>vocabulary.Get(display).Speech[0];
    public static IEnumerable<string> Forms(string token)=>vocabulary.Get(token).Speech;

    static int Exact(Word word,string[] heard,int p){
        foreach(var form in word.Matches){
            if(p+form.Length<=heard.Length&&heard.AsSpan(p,form.Length).SequenceEqual(form))return form.Length;
        }
        return 0;
    }
    // A recognizer endpoint can land anywhere in a negative sentence.
    // Permit "не" only at the verified cursor with nothing else omitted.
    internal static bool LiteralFragment(string[] tokens,int at,string raw){
        string[] heard=Parts(Normalize(raw).Replace('ё','е'));
        if(at<0||heard.Length==0||heard.Contains("[unk]"))return false;
        int p=0;
        var dict=vocabulary;
        // A restart may include an earlier, exactly matched scripted negative.
        // An isolated "не" or "нет" must never serve as a restart prefix.
        if(at>0&&at<tokens.Length&&!Canceled(heard[0])&&Exact(dict.Get(tokens[at]),heard,0)==0){
            int replay=Replay(dict,tokens,at,heard,0);
            if(replay>0&&replay<heard.Length&&Exact(dict.Get(tokens[at]),heard,replay)>0)p=replay;
        }
        while(p<heard.Length&&at<tokens.Length){
            var word=dict.Get(tokens[at]);
            int n=Exact(word,heard,p);
            if(n==0){
                if((heard[p] is "э" or "эм" or "ээ" or "мм")||Stutter(word,heard[p])&&!Canceled(heard[p])){p++;continue;}
                return false;
            }
            at++;
            p+=n;
            // A repeated non-factual word may surround the scripted
            // negation. The negation itself must occur exactly once.
            if(n==1&&p<heard.Length&&!word.Required&&!Canceled(heard[p-1])){
                int echo=Hesitation(heard[p])?p+1:p;
                if(echo<heard.Length&&heard[echo]==heard[p-1]&&
                   (at==tokens.Length||Exact(dict.Get(tokens[at]),heard,echo)==0))p=echo+1;
            }
        }
        return p==heard.Length;
    }
    static bool Repair(string s)=>s is "ой" or "точнее" or "вернее" or "повторю" or "ошибся" or "простите" or "извините";
    static bool Filler(string s)=>s is "[unk]" or "э" or "ээ" or "эээ" or "эм" or "мм" or "ммм" or "хм" or "ну";
    // Consume a repeated end of the previous phrase without advancing the script.
    static int Replay(Vocabulary dict,string[] t,int at,string[] heard,int p,int floor=0){
        for(int i=Math.Max(floor,at-52);i<at;i++){
            int q=p,j=i;
            while(j<at&&q<heard.Length){
                int n=Exact(dict.Get(t[j]),heard,q);
                if(n==0)break;
                q+=n;j++;
            }
            if(j==at)return q-p;
        }
        return 0;
    }
    static int Interrupted(Word word,string[] heard,int p){
        foreach(var form in word.Matches){
            int j=0;
            while(j<form.Length&&p+j<heard.Length&&form[j]==heard[p+j])j++;
            if(j==0||j==form.Length)continue;
            int q=p+j;
            while(q<heard.Length&&(Filler(heard[q])||Repair(heard[q])))q++;
            if(Exact(word,heard,q)>0)return q-p;
        }
        return 0;
    }
    // A command may not be confirmed
    // by a negated phrase or an abandoned take with other words after it.
    static bool Canceled(string s)=>s is "не" or "нет" or "стоп" or "подождите" or "подожди" or
        "отмена" or "отмени" or "отменяю" or "отменить" or "стой" or "погоди" or "остановись" or "пауза" or "отбой" or "минутку" or "сначала" or "ошибся" or "повторю";
    // An exact echo of the unit leaves an already spoken quantity intact.
    // A repeated numeral, sign or negation can change its meaning.
    static bool UnitEcho(string word)=>word is "год" or "года" or "лет" or "месяц" or "месяца" or "месяцев"
        or "день" or "дня" or "дней" or "час" or "часа" or "часов" or "минута" or "минуты" or "минут"
        or "секунда" or "секунды" or "секунд" or "рубль" or "рубля" or "рублей" or "доллар" or "доллара"
        or "долларов" or "евро" or "процент" or "процента" or "процентов" or "алмаз" or "алмаза" or "алмазов";
    // Exact single-utterance matching is still used by microphone calibration.
    // Live reading uses SpeechAligner below, with explicit boundaries for Chrome.
    public static int Align(string[] tokens,int committed,string raw)=>Align(tokens,committed,raw,false);
    public static int Align(string[] tokens,int committed,string raw,bool strictEnd)=>
        AlignCore(vocabulary,tokens,committed,Parts(Normalize(raw).Replace('ё','е')),strictEnd,out _);

    // For live reading, align locally. Every jump ends on words the speaker
    // actually said. A missing word by itself (or silence) is never evidence.
    static bool Content(Word w){
        var form=w.Speech[0];
        return form.Length>=4&&form is not ("здесь" or "тоже" or "только" or "этот" or "этого" or "также" or "этом" or
            "сейчас" or "давайте" or "просто" or "теперь" or "тогда" or "будет" or "очень" or "можно" or "потом" or "чтобы" or "когда" or "надо");
    }
    static bool Stutter(Word word,string piece){
        if(piece.Length<2||piece.Length>7||piece=="[unk]"||
           word.Required&&(piece.Length>2||RequiredPart.IsMatch(piece)||piece.Any(char.IsAsciiDigit)))return false;
        foreach(var form in word.Matches)
            if(piece.Length<form[0].Length&&form[0].StartsWith(piece,StringComparison.Ordinal))return true;
        return false;
    }
    static bool Hesitation(string piece)=>piece is "эм" or "мм" or "ммм" or "ээ" or "эээ" or "э" or "ну";
    static bool Ambiguous(Vocabulary dict,string[] t,int cursor,int target,int count,int ceiling){
        for(int k=Math.Max(0,cursor-10);k<=Math.Min(ceiling-count,cursor+10);k++){
            if(k==target)continue;
            int i=0;
            while(i<count&&dict.Get(t[k+i]).Speech[0]==dict.Get(t[target+i]).Speech[0])i++;
            if(i==count)return true;
        }
        return false;
    }
    // Return the start of the closest reliable sequence, not the furthest
    // matching word. Repeated phrases require additional distinguishing words.
    static int Anchor(Vocabulary dict,string[] t,int cursor,string[] h,int p,int boundary,bool final,bool guarded,bool cold=false){
        for(int j=cursor+1;j<=Math.Min(cursor+9,boundary);j++){
            if(dict.Get(t[j-1]).Required)break;
            bool command=j==boundary;
            if(j>=t.Length)break;
            if(command&&(!guarded||t.Length-j<2))break;
            int gap=j-cursor, q=p, count=0, strong=0;
            int need=gap<=2?2:gap<=5?3:4;
            if(!final)need=Math.Max(need,3);
            if(cold&&!command){
                // Require more context when starting from unrelated speech.
                if(gap>=3)need=Math.Max(need,4);
                else if(p>0||gap>1)need=Math.Max(need,3);
            }
            if(command)need=Math.Max(2,Math.Min(need,t.Length-j));
            int cap=command?t.Length:boundary;
            for(int k=j;k<cap&&q<h.Length&&count<6;k++){
                var w=dict.Get(t[k]);
                int length=Exact(w,h,q);
                if(length==0)break;
                if(Content(w))strong++;
                q+=length;count++;
            }
            if(count<need||strong==0&&count<5||gap>3&&strong<2)continue;
            if(!command&&cold&&count<5){
                // Reject a short familiar fragment in the middle of an
                // otherwise unrelated sentence, especially across a long gap.
                if(gap>3||gap>=2&&q<h.Length&&strong<3||
                   p>0&&(strong<2||count<4&&!Filler(h[p-1])&&!Repair(h[p-1]))||
                   q<h.Length&&count<=3&&p==0)continue;
            }
            if(count==2&&(dict.Get(t[j]).Speech[0]==dict.Get(t[j+1]).Speech[0]||strong<2&&gap>1))continue;
            if(Ambiguous(dict,t,cursor,j,count,cap))return -1;
            return j;
        }
        return -1;
    }

    // Vosk revises partial hypotheses. Only final results can seed the next
    // utterance. Retain a short unresolved suffix to recognize a return to
    // the script even if Vosk split the matching words across a pause.
    public sealed class SpeechAligner {
        Vocabulary source;
        string[] window;
        int index,guard;
        string[] carry=[];
        bool compound;
        public void Reset(){source=null;window=null;index=guard=0;carry=[];compound=false;}
        public int Align(string[] tokens,int committed,string raw,bool final,bool strictEnd,int commandStart=0){
            var dict=vocabulary;
            int limit=tokens.Length;
            int boundary=strictEnd?Math.Clamp(commandStart,0,limit):limit;
            int at=Math.Clamp(committed,0,limit);
            if(window!=tokens||source!=dict||at!=index||guard!=boundary)Reset();
            var heard=Parts(Normalize(raw).Replace('ё','е'));
            if(heard.Length==0||at==limit)return at;
            int p=0;
            if(carry.Length!=0){
                string[] joined=[..carry,..heard];
                var next=dict.Get(tokens[at]);
                if(compound?(Exact(next,joined,0)>0||Prefix(next,joined,0)):
                    (Exact(next,heard,0)==0&&Anchor(dict,tokens,at,joined,0,boundary,final,false)>0))
                    heard=joined;
            }
            int unresolved=0,split=-1;
            while(p<heard.Length&&at<boundary){
                var w=dict.Get(tokens[at]);
                int n=Exact(w,heard,p);
                if(n>0){
                    // Repeating the last few words can begin with the same
                    // word as the new sentence. Prefer a full replay when
                    // the second word distinguishes it from the new sentence.
                    if(p==0&&at>1&&p+n<heard.Length&&at+1<boundary&&Exact(dict.Get(tokens[at+1]),heard,p+n)==0){
                        int replay=Replay(dict,tokens,at,heard,p);
                        if(replay>n){p+=replay;continue;}
                    }
                    // A single expected word buried in an aside is weak
                    // evidence. Wait for a neighbour or a clear restart.
                    if(p>unresolved&&!Hesitation(heard[p-1])&&!Repair(heard[p-1])&&!Stutter(w,heard[p-1])){
                        bool pair=p+n<heard.Length&&at+1<limit&&Exact(dict.Get(tokens[at+1]),heard,p+n)>0;
                        if(!pair){p+=n;continue;}
                    }
                    at++;p+=n;unresolved=p;continue;
                }
                if(Prefix(w,heard,p)){split=p;break;}
                n=Replay(dict,tokens,at,heard,p);
                if(n>0){
                    if(!Abort(heard,unresolved,p+n))unresolved=p+n;
                    p+=n;continue;
                }
                // At the very end there may be no second anchor left.
                // A clear run of two or more earlier matches is required.
                if(!strictEnd&&final&&at==limit-2&&at>=committed+2&&p==unresolved&&
                    !Canceled(w.Speech[0])&&!w.Required){
                    var last=dict.Get(tokens[^1]);
                    if(Content(last)&&Exact(last,heard,p)==heard.Length-p&&
                        !Ambiguous(dict,tokens,at,limit-1,1,limit)){
                        at=limit;break;
                    }
                }
                int target=Anchor(dict,tokens,at,heard,p,boundary,final,strictEnd,at==committed);
                if(target>=0){
                    // An inferred jump may reach the beginning of an action
                    // cue, never its middle. The command parser owns every word.
                    if(target==boundary){
                        if(Abort(heard,unresolved,p))break;
                        at=boundary;break;
                    }
                    at=target;unresolved=p;continue;
                }
                p++;
            }
            if(strictEnd&&at>=boundary&&p<heard.Length){
                // A final hypothesis may contain both the end of the narration and
                // an action. Recovery in the narration must never hide a veto.
                if(committed<boundary&&(heard.Contains("[unk]")||TakeTools.CancelScript(tokens,committed,raw))){
                    at=boundary;split=-1;
                }else at=Command(dict,tokens,at,heard,p,boundary,final,out split);
            }
            if(final){
                Reset();
                if(at<limit){
                    if(split>=0){carry=heard[split..];compound=true;}
                    else if(at<boundary&&unresolved<heard.Length){
                        // A carry may only extend a fresh match, never act as
                        // a new observation or authorize a command.
                        int a=Math.Max(unresolved,heard.Length-5);
                        for(;a<heard.Length;a++){
                            int probe=Anchor(dict,tokens,at,heard,a,boundary,true,false);
                            if(probe>0)continue;
                            if(FirstCandidate(dict,tokens,at,heard,a,boundary)){carry=heard[a..];break;}
                        }
                    }
                    if(carry.Length>0){window=tokens;source=dict;index=at;guard=boundary;}
                }
            }
            return at;
        }
        static bool FirstCandidate(Vocabulary dict,string[] t,int at,string[] h,int p,int boundary){
            for(int j=at+1;j<Math.Min(at+10,boundary);j++){
                int q=p,k=j;
                while(q<h.Length&&k<boundary){
                    int n=Exact(dict.Get(t[k++]),h,q);
                    if(n==0)break;
                    q+=n;
                }
                if(q==h.Length)return true;
            }
            return false;
        }
        // A compound display token, e.g. "артист-страница", must still be
        // spoken in full. Permit one hesitation before the second part.
        static int Compound(Word w,string[] h,int p){
            if(w.Required||p+2>=h.Length)return 0;
            foreach(var form in w.Matches){
                if(form.Length!=2||form[0]!=h[p]||form[1]!=h[p+2]||Canceled(h[p+1]))continue;
                if(Hesitation(h[p+1])||h[p+1]==form[1]||
                   h[p+1].Length is >=2 and <=7&&form[1].StartsWith(h[p+1],StringComparison.Ordinal))return 3;
            }
            return 0;
        }
        static int Command(Vocabulary dict,string[] t,int at,string[] h,int p,int boundary,bool final,out int split){
            split=-1;
            int start=at;
            while(p<h.Length&&at<t.Length){
                var w=dict.Get(t[at]);
                int n=Exact(w,h,p);
                if(n==0)n=Compound(w,h,p);
                if(n>0){at++;p+=n;continue;}
                if(Prefix(w,h,p)){split=p;return at;}
                if(h[p]=="сначала"&&at>boundary&&
                    (p>0&&h[p-1]==h[p]||p>1&&Hesitation(h[p-1])&&h[p-2]==h[p])&&
                    Exact(dict.Get(t[at-1]),h,p)>0&&p+1<h.Length&&Exact(w,h,p+1)>0){p++;continue;}
                if(h[p]=="сначала"&&at>boundary&&Exact(dict.Get(t[boundary]),h,p)>0){
                    int replay=Replay(dict,t,at,h,p,boundary);
                    if(replay>0&&p+replay<h.Length&&Exact(w,h,p+replay)>0){p+=replay;continue;}
                }
                if(Canceled(h[p]))return final?boundary:start;
                if(Hesitation(h[p])||Stutter(w,h[p])||h[p] is "извините" or "простите" or "так"||
                   at==boundary&&h[p] is "сейчас" or "я"){p++;continue;}
                if(h[p]=="ой"&&p+1<h.Length&&(h[p+1]=="извините"||Replay(dict,t,at,h,p+1,boundary)>0)){p++;continue;}
                // Limit restarts to the action cue. A repeated phrase may
                // replay the command prefix, but cannot stand in for it.
                n=Replay(dict,t,at,h,p,boundary);
                if(n>0){p+=n;continue;}
                n=Interrupted(w,h,p);
                if(n>0&&!w.Required&&!Abort(h,p,p+n)){p+=n;continue;}
                // An isolated suffix of a name after a pause is not a new
                // word. Never consume it without the verified first half.
                if(p==0&&w.Matches.Any(f=>f.Length>h.Length&&f.AsSpan(f.Length-h.Length).SequenceEqual(h)))return start;
                return final?boundary:start;
            }
            // A final echo may follow one short hesitation. Never let a
            // hesitation on its own or a different word confirm an action.
            if(at==t.Length&&p>0&&p<h.Length&&t.Length-boundary>=2){
                var last=dict.Get(t[^1]);
                string echo=h[p-1];
                bool ratio=echo=="одному"&&t.Length-boundary>=3&&
                    dict.Get(t[^2]).Speech[0]=="к"&&dict.Get(t[^3]).Speech[0]=="один";
                int repeated=Hesitation(h[p])?p+1:p;
                if(!last.Required&&repeated<h.Length-1&&Exact(last,h,repeated)==h.Length-repeated&&
                    !Abort(h,repeated,h.Length))return at;
                if((p+1==h.Length||p+2==h.Length&&Hesitation(h[p]))&&
                    h[^1]==echo&&!Canceled(echo)&&(!last.Required||UnitEcho(echo)||ratio)&&
                    last.Matches.Any(form=>form[^1]==echo))return at;
            }
            return p==h.Length?at:final?boundary:start;
        }
        static bool Abort(string[] h,int start,int end){
            for(int i=start;i<end;i++)if(Canceled(h[i])||h[i]=="[unk]"||h[i]=="ой")return true;
            return false;
        }
    }
    static bool Prefix(Word word,string[] heard,int p){
        int count=heard.Length-p;
        if(count is <=0 or >64)return false;
        foreach(var f in word.Matches)
            if(f.Length>count&&heard.AsSpan(p).SequenceEqual(f.AsSpan(0,count)))return true;
        return false;
    }
    static int AlignCore(Vocabulary dict,string[] tokens,int committed,string[] heard,bool strictEnd,out int split){
        int start=Math.Clamp(committed,0,tokens.Length),at=start,p=0;
        split=-1;
        while(p<heard.Length&&at<tokens.Length){
            var word=dict.Get(tokens[at]);
            int n=Exact(word,heard,p);
            // The only increment of the script cursor. Every required word must match.
            if(n>0){at++;p+=n;continue;}
            if(Prefix(word,heard,p)){split=p;break;}
            if(strictEnd&&Canceled(heard[p]))return start;
            if(Filler(heard[p])||Repair(heard[p])){p++;continue;}
            n=Interrupted(word,heard,p);
            if(n>0){p+=n;continue;}
            n=Replay(dict,tokens,at,heard,p);
            if(n>0){p+=n;continue;}
            // Resume after an explicit correction, a verified replay or two consecutive
            // expected words. Noise followed by a lone ending cannot complete the line.
            int resume=-1;
            for(int q=p+1;q<heard.Length&&q<=p+16;q++){
                if(strictEnd&&Canceled(heard[q]))return start;
                if(Repair(heard[q])){resume=q+1;break;}
                n=Replay(dict,tokens,at,heard,q);
                if(n>0){resume=q+n;break;}
                if(at+1<tokens.Length){
                    n=Exact(word,heard,q);
                    if(n>0&&Exact(dict.Get(tokens[at+1]),heard,q+n)>0){resume=q;break;}
                }
            }
            if(resume<0)break;
            p=resume;
        }
        if(strictEnd&&at==tokens.Length&&p<heard.Length)return start;
        return at;
    }
}
