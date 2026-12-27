using System.Text.RegularExpressions;
namespace Studio;
public static class MatchRu {
    static readonly Regex Rx=new(@"\[unk\]|[а-яёa-z0-9]+", RegexOptions.IgnoreCase|RegexOptions.Compiled);
    static readonly Dictionary<string,string> Names=new(){
        ["сонграйтер"]="сонг рай тёр",["сонграйтера"]="сонг рай тера",["сонграйтере"]="сонг рай те ре",
        ["сонграйтеру"]="сонг рай те ру",["сонграйтером"]="сонг рай тер ом",["songwriter"]="сонг рай тёр",
        ["флудилка"]="флуд ил ка",["флудилке"]="флуд ил ке",["флудилку"]="флуд ил ку",
        ["gpt"]="джи пи ти",["chatgpt"]="чат джи пи ти",["чатгпт"]="чат джи пи ти",
        ["telegram"]="телеграм",["youtube"]="ютуб",["max"]="макс",["vk"]="вэ ка",["qr"]="кью ар",
        ["mp3"]="эм пэ три",["mp4"]="эм пэ четыре",["ai"]="эй ай",["ии"]="и и",["obs"]="о би эс",["нейросети"]="нейро сети"
    };
    static readonly Dictionary<string,string> Personal=new();
    public static void Configure(string raw){
        var d=new Dictionary<string,string>();
        foreach(var line in raw.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
            var m=Regex.Match(line.ToLowerInvariant(),@"^([a-zа-яё0-9]+)\s*=\s*([а-яё ]+)$");
            if(!m.Success||m.Groups[2].Value.Trim()=="")throw new ArgumentException("Напиши по одному слову в строке. Пример — GPT = джи пи ти");
            d[m.Groups[1].Value]=Regex.Replace(m.Groups[2].Value.Trim()," +"," ");
        }
        Personal.Clear();foreach(var p in d)Personal[p.Key]=p.Value;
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
    public static string[] Words(string display){
        var a=new List<string>();string prefix="";
        foreach(string s in Regex.Replace(display,@"(?<=\d)[ \u00a0](?=\d{3}(?:\D|$))","\u202f").Split(new[]{' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
            if(Rx.IsMatch(s)){a.Add(prefix+s);prefix="";}
            else if(a.Count>0)a[^1]+=" "+s;else prefix+=s+" ";
        }
        return a.ToArray();
    }
    static string[] Parts(string raw)=>Rx.Matches(raw.ToLowerInvariant().Replace("\u202f","").Replace("\u0301","")).Select(m=>m.Value).ToArray();
    public static string Say(string display)=>string.Join(" ",Parts(Regex.Replace(display,@"(?<=\d)[ \u00a0](?=\d{3}(?:\D|$))","")).Select(s=>Personal.TryGetValue(s,out var v)||Names.TryGetValue(s,out v)?v:Regex.IsMatch(s,@"^[0-9]+$")?Number(s):s));
    public static IEnumerable<string> Forms(string token){
        string s=Say(token);
        yield return s;
        if(s.StartsWith("сонг рай ")){
            yield return s.Replace("сонг ","сон ");
            if(s.EndsWith("тера")){yield return "сон рай терра";yield return "сонг рай терра";}
            if(s.EndsWith("тёр")){yield return "сон рай тор";yield return "сонг рай тор";}
        }
        if(s=="телеграм")yield return "телеграмм";
        if(s=="эм пэ три")yield return "эм пи три";
        if(s=="два")yield return "две";
        if(s=="один")yield return "одна";
        if(s.Contains("одна тысяча"))yield return s.Replace("одна тысяча","тысяча");
    }
    static int Exact(string token,string[] h,int p){
        int best=0;
        foreach(var s in Forms(token).Append(string.Join(" ",Parts(token)))){
            if(s.Length==0||s=="[unk]")continue;
            var parts=s.Replace('ё','е').Split(' ');
            if(p+parts.Length>h.Length||parts.Length<=best)continue;
            if(h.AsSpan(p,parts.Length).SequenceEqual(parts))best=parts.Length;
        }
        return best;
    }
    static int Replay(string[] t,int at,string[] h,int p){
        for(int i=Math.Max(0,at-32);i<at;i++){
            int q=p,j=i;
            while(j<at&&q<h.Length){
                int n=Exact(t[j],h,q);if(n==0)break;q+=n;j++;
            }
            if(j==at)return q-p;
        }
        return 0;
    }
    public static int Align(string[] tokens,int committed,string raw){
        int at=Math.Clamp(committed,0,tokens.Length),p=0;
        var h=Parts(raw.ToLowerInvariant().Replace('ё','е'));
        while(p<h.Length&&at<tokens.Length){
            int n=Exact(tokens[at],h,p);
            if(n>0){at++;p+=n;continue;}
            // A false start inside a compound word must not consume a script word.
            var parts=Say(tokens[at]).Replace('ё','е').Split(' ');
            int prefix=0;
            while(prefix<parts.Length&&p+prefix<h.Length&&parts[prefix]==h[p+prefix])prefix++;
            if(prefix>0&&prefix<parts.Length&&Exact(tokens[at],h,p+prefix)>0){p+=prefix;continue;}
            if(h[p] is "[unk]" or "э" or "ээ" or "эм" or "мм" or "хм" or "ну" or "ой" or "вернее" or "точнее" or "повторю" or "простите"){p++;continue;}
            n=Replay(tokens,at,h,p);if(n>0){p+=n;continue;}
            int resume=-1;
            for(int q=p+1;q<h.Length&&q<=p+14;q++){
                if(h[q] is "ой" or "точнее" or "вернее" or "повторю"){resume=q+1;break;}
                n=Replay(tokens,at,h,q);
                if(n>0){resume=q+n;break;}
                if(at+1<tokens.Length){
                    n=Exact(tokens[at],h,q);
                    if(n>0&&Exact(tokens[at+1],h,q+n)>0){resume=q;break;}
                }
            }
            if(resume<0)break;
            p=resume;
        }
        return at;
    }
}