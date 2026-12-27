using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Encodings.Web;
using System.Text.Unicode;
namespace Studio;
public sealed class Cue {
    public string Section {get;set;} = "Начало";
    public string Hint {get;set;} = "";
    public string Text {get;set;} = "";
    public bool Screen {get;set;}
    public int Block {get;set;}
}
public sealed class Project {
    public Guid Id {get;set;} = Guid.NewGuid();
    public string Title {get;set;} = "";
    public string Script {get;set;} = "";
    public int At {get;set;}
    public DateTime Changed {get;set;} = DateTime.Now;
    public List<int> Done {get;set;} = new();
    public override string ToString() => Title;
}
public sealed class Library {
    public List<Project> Projects {get;set;} = new();
    public double Font {get;set;} = 48;
    public int Fade {get;set;} = 1;
    public int Mark {get;set;}
    public string Device {get;set;} = "";
    public bool Tips {get;set;} = true;
    public bool Next {get;set;} = true;
    public bool Room {get;set;} = true;
    public string Pronunciation {get;set;} = "";
    public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Songwriter","Sufler");
    public static string FilePath => Path.Combine(Folder,"projects.json");
    public static readonly JsonSerializerOptions Json = new(){WriteIndented=true,Encoder=JavaScriptEncoder.Create(UnicodeRanges.All),PropertyNameCaseInsensitive=true};
    public void Save(){
        Directory.CreateDirectory(Folder);
        var tmp=Path.Combine(Folder,Guid.NewGuid()+".tmp");
        File.WriteAllText(tmp,JsonSerializer.Serialize(this,Json),Encoding.UTF8);
        if(File.Exists(FilePath)) File.Replace(tmp,FilePath,FilePath+".bak"); else File.Move(tmp,FilePath);
    }
    public static Library Load(){
        if(!File.Exists(FilePath)) return new Library();
        return JsonSerializer.Deserialize<Library>(File.ReadAllText(FilePath),Json)??throw new InvalidDataException();
    }
    public static List<Project> Import(string raw){
        using var d=JsonDocument.Parse(raw);
        var root=d.RootElement;
        if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Выбери архив проектов суфлёра.");
        var ps=new List<Project>();
        if(root.TryGetProperty("projects",out var old)&&root.TryGetProperty("format",out var fmt)&&fmt.GetString()=="SONGWRITER-SUFLER"){
            foreach(var p in old.EnumerateArray()){
                string Find(JsonElement obj,string name)=>obj.TryGetProperty(name,out var x)&&x.ValueKind==JsonValueKind.String?x.GetString():"";
                string title=Find(p,"title");
                var s=new StringBuilder();
                if(p.TryGetProperty("isDraft",out var b)&&b.ValueKind==JsonValueKind.True)s.Append(Find(p,"draftText"));
                else foreach(var row in p.GetProperty("rows").EnumerateArray()){
                    string kind=Find(row,"kind") switch{"screen"=>"ЭКРАН","camera"=>"КАМЕРА",_=>"ГОЛОС"};
                    s.AppendLine("## "+kind+" | "+Find(row,"title"));
                    var setup=Find(row,"setup");
                    int j=0;
                    foreach(var q in row.GetProperty("lines").EnumerateArray()){
                        var hint=Find(q,"hint");
                        if(hint==""&&j==0)hint=setup;
                        if(hint!="")s.AppendLine("> "+hint);
                        var edit=p.TryGetProperty("text",out var edits)&&edits.ValueKind==JsonValueKind.Object?Find(edits,Find(row,"code")+"-"+j):"";
                        s.AppendLine(edit!=""?edit:Find(q,"text"));j++;
                    }
                }
                ps.Add(new Project{Title=title,Script=s.ToString()});
            }
        }else ps=JsonSerializer.Deserialize<Library>(raw,Json)?.Projects;
        if(ps==null||ps.Count==0||ps.Count>500||ps.Any(p=>p==null||string.IsNullOrWhiteSpace(p.Title)||p.Title.Length>160||p.Script==null||p.Script.Length>150000))throw new InvalidDataException("Файл не содержит подходящих проектов.");
        foreach(var p in ps){p.Id=Guid.NewGuid();p.Done??=new();p.Changed=DateTime.Now;}
        return ps;
    }
}
public static class TextTools {
    public const string Example=@"# Проверяем звук
## КАМЕРА | Приветствие
> Посмотри в объектив и говори в своём темпе.
Друзья, всем привет!
Сегодня покажу, как я проверяю звук перед записью.
## ГОЛОС | Проверка
Сначала я выбираю нужный микрофон.
Затем произношу несколько слов и слушаю результат.
## ЭКРАН | Демонстрация
Открой настройки микрофона.
Покажи индикатор громкости.";
    public const string Prompt=@"Когда я прошу подготовить текст для суфлёра, используй мою базу знаний и подтверждённые обновления на дату выпуска. Пиши от первого лица на русском языке. Дай только готовый сценарий в одном блоке текста без вступления и таймкодов. Поставь # перед названием. Каждый раздел начинай строкой ## КАМЕРА | Название, ## ГОЛОС | Название или ## ЭКРАН | Название. Для камеры и голоса одна строка содержит одну законченную реплику из пяти — пятнадцати слов. Числа, имена и сокращения пиши так, как их надо произнести. Помести подсказку для съёмки перед репликой на отдельной строке со знаком >. В разделе ЭКРАН давай только действия без слов ведущего, по одному в строке. Не придумывай названия кнопок, акции и даты. Не включай личные данные. Покажи одну функцию на конкретном примере от входа до результата.";
    public static string Strip(string input){
        var a=Regex.Match(input,@"(?ms)^\s*\x60{3}[^\n]*\n(.*?)^\s*\x60{3}\s*$");
        return (a.Success?a.Groups[1].Value:input).Replace("\r","").Replace("**","").Replace("\u200b","").Trim();
    }
    public static string Title(string script){
        var t=Strip(script).Split('\n').FirstOrDefault(x=>x.StartsWith("# "))?.TrimStart('#',' ')??Strip(script).Split('\n').FirstOrDefault(x=>!x.StartsWith(">")&&!x.StartsWith("#")&&x.Trim().Length>0)?.Trim()??"";
        return t.Length>65?t.Substring(0,62)+"…":t;
    }
    public static List<Cue> Parse(string script){
        List<Cue> result=new();
        string section="Начало",hint="";bool screen=false;int block=0;
        foreach(var raw in Strip(script).Split('\n')){
            string line=raw.Trim();
            if(line==""||line.StartsWith("# ")||line.StartsWith("\x60\x60\x60"))continue;
            if(line.StartsWith("##")){
                section=line.TrimStart('#',' ');screen=section.StartsWith("ЭКРАН",StringComparison.OrdinalIgnoreCase);
                hint="";block++;continue;
            }
            if(line.StartsWith(">")){hint=(hint+" "+line.TrimStart('>',' ')).Trim();continue;}
            var tokens=MatchRu.Words(line);
            if(tokens.Length==0)continue;
            foreach(var span in tokens.Chunk(26)){
                result.Add(new Cue{Section=section,Hint=hint,Text=string.Join(" ",span),Screen=screen,Block=block});
                hint="";
            }
        }
        return result;
    }
}