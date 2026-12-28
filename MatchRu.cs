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
        ["telegram"]="телеграм",["youtube"]="ютуб",["max"]="макс",["vk"]="вэ ка",["qr"]="кью ар",
        ["mp3"]="эм пэ три",["mp4"]="эм пэ четыре",["ai"]="эй ай",["ии"]="и и",["obs"]="о би эс",["нейросети"]="нейро сети",
        ["скачанного"]="скачан ного",["куар"]="ку ар",["флудилки"]="флуд ил ки",["нейросетей"]="нейро сетей",["релизам"]="релиз ам",
        ["визуализатор"]="визу али за тор",["фотошаблоны"]="фото шаблоны",
        ["вк"]="вэ ка",["wav"]="вейв",["pdf"]="пи ди эф",["api"]="эй пи ай",
        ["live"]="лайв",["vst"]="ви эс ти",["fps"]="эф пи эс",["чатgpt"]="чат джи пи ти"
    };
    // A recognizer may be building grammar on a worker thread when the dictionary changes.
    // Replace both the dictionary and its cache together. Releasing a script releases its keys.
    sealed class Vocabulary(Dictionary<string,string> personal){
        readonly ConditionalWeakTable<string,Word> cache=new();
        Word Compile(string token)=>Prepare(token,personal);
        public Word Get(string token)=>cache.TryGetValue(token,out var w)?w:cache.GetValue(token,Compile);
    }
    static volatile Vocabulary vocabulary=new(new());
    sealed record Word(string[] Speech,string[][] Matches);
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
        long n=long.Parse(s);List<string> a=new();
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
    static readonly Regex Quantity=new(@"^\D*?([0-9]{1,12})\s*([%₽$€])[^а-яёa-z0-9]*$",RegexOptions.Compiled);
    static readonly Regex Time=new(@"^\D*?([0-9]{1,2}):([0-9]{2})[^а-яёa-z0-9]*$",RegexOptions.Compiled);

    public static string[] Words(string display){
        var words=new List<string>();
        string prefix="";
        // Store thin spaces *only* inside grouped numbers, including on a second parse.
        string joined=Thousands.Replace(display.Replace('\u202f',' ').Replace('\u00a0',' '),"\u202f");
        foreach(string part in joined.Split(new[]{' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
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
            if(s.EndsWith("тера")){yield return "сон рай терра";yield return "сонг рай терра";}
            if(s.EndsWith("тёр")){yield return "сон рай тор";yield return "сонг рай тор";}
            if(s.EndsWith("те ре")){yield return "сон рай тери";yield return "сонг рай тери";}
        }
        if(s=="телеграм")yield return "телеграмм";
        if(s=="эм пэ три")yield return "эм пи три";
        if(s=="ютуб")yield return "ютюб";
        if(s=="кью ар"||s.StartsWith("кью ар "))yield return s.Replace("кью ар","ку ар");
        if(s.Contains("одна тысяча"))yield return s.Replace("одна тысяча","тысяча");
    }
    static Word Prepare(string display,Dictionary<string,string> personal){
        string s=Thousands.Replace(Normalize(display),"");
        var parts=Parts(s);
        // A hyphenated form is one display token too. Keep custom entries first.
        if(parts.Length==2&&parts[0]=="сонг"&&s.IndexOfAny(['-','\u2010','\u2011'])>=0&&Names.ContainsKey("сонг"+parts[1])
            &&!parts.Any(personal.ContainsKey))parts=["сонг"+parts[1]];
        if(parts.Length==0||parts.Contains("[unk]"))return new Word(new[]{"[unk]"},Array.Empty<string[]>());
        bool custom=parts.Any(personal.ContainsKey);
        string primary=string.Join(" ",parts.Select(p=>Pronounce(p,personal)));
        var forms=new List<string>{primary};
        bool literal=!custom;
        if(parts.Length==1&&Quantity.Match(s) is {Success:true} q){
            long n=long.Parse(q.Groups[1].Value);
            string unit=q.Groups[2].Value switch{
                "%"=>Unit(n,"процент","процента","процентов"),
                "₽"=>Unit(n,"рубль","рубля","рублей"),
                "$"=>Unit(n,"доллар","доллара","долларов"),
                _=>"евро"
            };
            forms[0]+=" "+unit;
            literal=false; // "пять" must not finish "5%".
        }
        else if(!custom&&parts.Length==2&&Time.Match(s) is {Success:true} clock&&
                int.Parse(clock.Groups[1].Value)<24&&int.Parse(clock.Groups[2].Value)<60){
            int hour=int.Parse(clock.Groups[1].Value);
            var hours=Number(hour.ToString());
            forms[0]=hours+" "+Number(clock.Groups[2].Value);
            if(clock.Groups[2].Value=="00")forms.Add(hours+" "+Unit(hour,"час","часа","часов"));
        }
        else if(!custom&&parts.Length==1&&parts[0].All(char.IsAsciiDigit)){
            if(primary=="два")forms.Add("две");
            if(primary=="один")forms.AddRange(new[]{"одна","одно","одну"});
        }
        if(!custom)forms.AddRange(Alternatives(forms[0]));
        var speech=forms.Distinct().ToArray();
        if(literal)forms.Add(string.Join(" ",parts));
        var matches=forms.Select(f=>f.Replace('ё','е')).Distinct().Select(f=>f.Split(' '))
            .OrderByDescending(f=>f.Length).ToArray();
        return new Word(speech,matches);
    }
    public static string Say(string display)=>vocabulary.Get(display).Speech[0];
    public static IEnumerable<string> Forms(string token)=>vocabulary.Get(token).Speech;

    static int Exact(Word word,string[] heard,int p){
        foreach(var form in word.Matches){
            if(p+form.Length<=heard.Length&&heard.AsSpan(p,form.Length).SequenceEqual(form))return form.Length;
        }
        return 0;
    }
    static bool Repair(string s)=>s is "ой" or "точнее" or "вернее" or "повторю" or "ошибся" or "простите" or "извините";
    static bool Filler(string s)=>s is "[unk]" or "э" or "ээ" or "эээ" or "эм" or "мм" or "ммм" or "хм" or "ну";
    // Consume a repeated end of the previous phrase without advancing the script.
    static int Replay(Vocabulary dict,string[] t,int at,string[] heard,int p){
        for(int i=Math.Max(0,at-52);i<at;i++){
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
    // The general reader tolerates digressions. A command may not be confirmed
    // by a negated phrase or an abandoned take with other words after it.
    static bool Canceled(string s)=>s is "не" or "нет" or "стоп" or "подождите" or "подожди" or
        "отмена" or "отменяю" or "отменить" or "сначала" or "ошибся" or "повторю";
    public static int Align(string[] tokens,int committed,string raw)=>Align(tokens,committed,raw,false);
    public static int Align(string[] tokens,int committed,string raw,bool strictEnd)=>
        AlignCore(vocabulary,tokens,committed,Parts(Normalize(raw).Replace('ё','е')),strictEnd,out _);

    // Vosk can emit two final results inside one display token ("сонг рай" /
    // "тера"). Only a verified incomplete pronunciation may cross a boundary.
    // Partial hypotheses are replaceable, never append them to earlier guesses.
    public sealed class Stream {
        Vocabulary source;
        string[] window;
        int index;
        string[] carry=[];
        public void Reset(){source=null;window=null;index=0;carry=[];}
        public int Align(string[] tokens,int committed,string raw,bool final,bool strictEnd){
            var dict=vocabulary;
            var heard=Parts(Normalize(raw).Replace('ё','е'));
            if(window!=tokens||source!=dict||committed!=index)Reset();
            if(heard.Length==0)return committed;
            if(carry.Length!=0){
                var word=dict.Get(tokens[committed]);
                string[] joined=[..carry,..heard];
                if(Exact(word,joined,0)>0||Prefix(word,joined,0))heard=joined;
            }
            int at=AlignCore(dict,tokens,committed,heard,strictEnd,out int split);
            if(final){
                Reset();
                if(split>=0){
                    window=tokens;source=dict;index=at;carry=heard[split..];
                }
            }
            return at;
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
