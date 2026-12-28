using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Encodings.Web;
using System.Text.Unicode;
namespace Studio;
public sealed class Cue {
    public string Section {get;set;} = "Начало";
    public string Hint {get;set;} = "";
    public string Text {get;set;} = "";
    public bool Screen {get;set;}
    public string Action {get;set;} = "";
    public int Block {get;set;}
}
public sealed class Project {
    public Guid Id {get;set;} = Guid.NewGuid();
    public string Title {get;set;} = "";
    [JsonRequired] public string Script {get;set;} = "";
    public int At {get;set;}
    public int Word {get;set;} // Zero-based offset in cue At. A 2.1 archive starts at its first word.
    public DateTime Changed {get;set;} = DateTime.Now;
    public List<int> Done {get;set;} = new();
    public override string ToString() => Title;
}
public sealed class Library {
    [JsonRequired] public List<Project> Projects {get;set;} = new();
    public double Font {get;set;} = 48;
    public int Fade {get;set;} = 1;
    public int Mark {get;set;}
    public string Device {get;set;} = "";
    public bool Tips {get;set;} = true;
    public int PresenterQuietMs {get;set;} = 950;
    public bool Next {get;set;} = true;
    public bool Room {get;set;} = true;
    public bool Protect {get;set;} = true;
    public bool Neural {get;set;} = true;
    public string Pronunciation {get;set;} = "";
    static readonly LibraryStore Store = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Songwriter"));
    public static string Folder => Store.Folder;
    public static string FilePath => Store.FilePath;
    public static string DraftPath => Store.DraftPath;
    public static string SnapshotFolder => Store.SnapshotFolder;
    public static string Notice => Store.Notice;
    public static readonly JsonSerializerOptions Json = new(){WriteIndented=true,Encoder=JavaScriptEncoder.Create(UnicodeRanges.All),PropertyNameCaseInsensitive=true};
    public void Save() => Store.Save(this);
    public static Library Load() => Store.Load();
    public static Project LoadDraft() => Store.LoadDraft();
    public static void SaveDraft(Project draft) => Store.SaveDraft(draft);
    public static void ClearDraft() => Store.ClearDraft();
    public static string LoadQuick()=>Store.LoadQuick();
    public static void SaveQuick(string text)=>Store.SaveQuick(text);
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
// Separate store instances keep the smoke test away from the user's real profile.
internal sealed class LibraryStore {
    readonly string v2,v3,v4;
    static readonly string[] Sources={"projects.json","projects.json.bak","unsaved.json","unsaved.json.bak","quick.json","quick.json.bak"};
    string Snapshot4=>Path.Combine(Folder,"Backup-4.3.1");
    bool UseV4=>Directory.Exists(Snapshot4)||(!Directory.Exists(Snapshot2)&&!Directory.Exists(Snapshot3)
        &&(Sources.Any(n=>File.Exists(Path.Combine(v4,n)))||File.Exists(Path.Combine(v4,".initialized"))||File.Exists(Path.Combine(v4,"chrome-map.dat"))));
    string Snapshot3=>Path.Combine(Folder,"Backup-3.0");
    string Snapshot2=>Path.Combine(Folder,"Backup-2.1");
    // Never mix projects or drafts from two profiles. A partial snapshot fixes the source
    // across a restart, even if the user installed another version in the meantime.
    bool UseV3=>Directory.Exists(Snapshot3)||(!Directory.Exists(Snapshot2)&&Sources.Any(n=>File.Exists(Path.Combine(v3,n))));
    public string Folder {get;}
    public string FilePath => Path.Combine(Folder,"projects.json");
    public string DraftPath => Path.Combine(Folder,"unsaved.json");
    public string SnapshotFolder => UseV4?Snapshot4:UseV3?Snapshot3:Snapshot2;
    string Marker => Path.Combine(Folder,".initialized");
    public string Notice {get;private set;}="";
    public LibraryStore(string songwriter){
        v2=Path.Combine(songwriter,"Sufler");
        v3=Path.Combine(songwriter,"Sufler3");
        v4=Path.Combine(songwriter,"Sufler4");
        Folder=Path.Combine(songwriter,"Sufler5");
    }
    void Report(string note){
        if(!Notice.Contains(note))Notice+=(Notice.Length==0?"":"\n")+note;
    }
    // Flush the new file on the same volume before replacing the previous version.
    // When repairing, preserve the good backup and archive the damaged file separately.
    static void Atomic(string path,byte[] data,bool repair=false){
        string dir=Path.GetDirectoryName(path);
        Directory.CreateDirectory(dir);
        string tmp=Path.Combine(dir,Guid.NewGuid()+".tmp");
        try{
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                stream.Write(data);
                stream.Flush(true);
            }
            if(File.Exists(path)) File.Replace(tmp,path,repair?path+".damaged-"+Guid.NewGuid():path+".bak");
            else File.Move(tmp,path);
        }finally{File.Delete(tmp);}
    }
    static void Write<T>(string path,T data) where T:class {
        ArgumentNullException.ThrowIfNull(data);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(data,Library.Json);
        // Closing the reader and the window can both flush the same revision.
        // Replacing it twice would destroy the last distinct .bak file.
        if(File.Exists(path)){
            using var current=File.OpenRead(path);
            if(current.Length==bytes.Length){
                Span<byte> chunk=stackalloc byte[4096];
                int offset=0;
                while(offset<bytes.Length){
                    int n=current.Read(chunk[..Math.Min(chunk.Length,bytes.Length-offset)]);
                    if(n==0||!chunk[..n].SequenceEqual(bytes.AsSpan(offset,n)))break;
                    offset+=n;
                }
                if(offset==bytes.Length)return;
            }
        }
        Atomic(path,bytes);
    }
    public void Save(Library data)=>Write(FilePath,data);
    public void SaveDraft(Project draft)=>Write(DraftPath,draft);
    string QuickPath=>Path.Combine(Folder,"quick.json");
    public string LoadQuick()=>ReadDraft(QuickPath,"Быстрый старт")?.Script??"";
    public void SaveQuick(string text){
        if(text.Length==0){File.Delete(QuickPath+".bak");File.Delete(QuickPath);}
        else if(text!=LoadQuick())Write(QuickPath,new Project{Script=text});
    }
    public void ClearDraft(){
        File.Delete(DraftPath+".bak");
        File.Delete(DraftPath);
    }
    static bool Valid(Project p){
        if(p?.Script==null)return false;
        p.Title??="";
        p.Done??=new();
        p.At=Math.Max(0,p.At);
        p.Word=Math.Max(0,p.Word);
        return true;
    }
    // Keep the original BOM-based formats. UTF-32 LE begins with the same
    // two bytes as UTF-16 LE, so inspect the longer preambles first.
    static readonly Encoding[] LegacyUnicode={
        new UTF32Encoding(false,true,true),new UTF32Encoding(true,true,true),
        new UnicodeEncoding(false,true,true),new UnicodeEncoding(true,true,true)
    };
    static T Decode<T>(ReadOnlySpan<byte> bytes){
        foreach(var enc in LegacyUnicode)
            if(bytes.StartsWith(enc.Preamble))
                return JsonSerializer.Deserialize<T>(enc.GetString(bytes[enc.Preamble.Length..]),Library.Json);
        if(bytes.StartsWith(Encoding.UTF8.Preamble))bytes=bytes[Encoding.UTF8.Preamble.Length..];
        // Invalid data must trigger backup recovery, even in an ignored property.
        if(!System.Text.Unicode.Utf8.IsValid(bytes))throw new JsonException();
        return JsonSerializer.Deserialize<T>(bytes,Library.Json);
    }
    static T TryRead<T>(string path) where T:class {
        if(!File.Exists(path))return null;
        try{
            var data=Decode<T>(File.ReadAllBytes(path));
            if(data is Project p&&!Valid(p))return null;
            if(data is Library db){
                if(db.Projects==null||!db.Projects.All(Valid))return null;
                db.Device??="";db.Pronunciation??="";
                db.Mark=Math.Clamp(db.Mark,0,2);db.Fade=Math.Clamp(db.Fade,0,2);
                db.Font=Math.Clamp(db.Font,24,104);
            }
            return data;
        }catch(JsonException){return null;}
        catch(DecoderFallbackException){return null;}
    }
    T Read<T>(string path,string label) where T:class {
        var current=TryRead<T>(path);
        if(current!=null)return current;
        var backup=TryRead<T>(path+".bak");
        if(backup!=null){
            Atomic(path,File.ReadAllBytes(path+".bak"),true);
            Report(label+" восстановлен из резервной копии.");
        }
        return backup;
    }
    public Project LoadDraft()=>ReadDraft(DraftPath,"Черновик");
    Project ReadDraft(string path,string label){
        var draft=Read<Project>(path,label);
        if(draft==null&&Exists(path)){
            // Do not overwrite damaged drafts on the next autosave.
            foreach(string f in new[]{path,path+".bak"})
                if(File.Exists(f))File.Move(f,f+".damaged-"+Guid.NewGuid());
            Report("Не удалось прочитать «"+label+"». Исходные файлы сохранены в "+Folder);
        }
        return draft;
    }
    static bool Exists(string path)=>File.Exists(path)||File.Exists(path+".bak");
    void Migrate(){
        // Only data files are eligible. No automation permission is imported.
        bool five=UseV4, latest=UseV3;
        string legacy=five?v4:latest?v3:v2, folder=five?Snapshot4:latest?Snapshot3:Snapshot2;
        var names=five?Sources.Append("chrome-map.dat").ToArray():latest?Sources:Sources[..4];
        foreach(var name in names){
            string source=Path.Combine(legacy,name),snapshot=Path.Combine(folder,name);
            if(!File.Exists(snapshot)&&File.Exists(source)){
                if(name=="chrome-map.dat"&&new FileInfo(source).Length>20*1024*1024)continue;
                Atomic(snapshot,File.ReadAllBytes(source));
            }
            if(File.Exists(snapshot)&&!File.GetAttributes(snapshot).HasFlag(FileAttributes.ReadOnly))
                File.SetAttributes(snapshot,File.GetAttributes(snapshot)|FileAttributes.ReadOnly);
        }
        if(!Directory.Exists(folder))return;
        foreach(var name in names){
            string snapshot=Path.Combine(folder,name);
            string target=Path.Combine(Folder,name);
            if(File.Exists(snapshot)&&!File.Exists(target))Atomic(target,File.ReadAllBytes(snapshot));
        }
        Report("Данные версии "+(five?"4":latest?"3":"2.1")+" скопированы. Оригиналы остались на месте.");
    }
    public Library Load(){
        if(!File.Exists(Marker)){
            if(Directory.Exists(SnapshotFolder)||(!Exists(FilePath)&&!Exists(DraftPath)&&!Exists(QuickPath)))Migrate();
            Atomic(Marker,Encoding.UTF8.GetBytes("Sufler5"));
        }
        var db=Read<Library>(FilePath,"Список проектов");
        if(db!=null)return db;
        if(Exists(FilePath))
            throw new InvalidDataException("Не удалось прочитать проекты и резервную копию. Файлы оставлены без изменений.");
        return new Library();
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
    public const string Prompt=@"Когда я прошу подготовить текст для суфлёра, используй мою базу знаний и подтверждённые обновления на дату выпуска. Пиши от первого лица по-русски, как для живого разговора. Верни только готовый сценарий одним текстовым блоком без предисловия и таймкодов.

Начни с # Название. Каждый раздел открывай отдельной строкой в одном из форматов для камеры, закадрового голоса или показа без речи.
## КАМЕРА | Название
## ГОЛОС | Название
## ЭКРАН | Название

Фразы «Давай ещё раз» и «Повторим дубль» оставь ведущему для пересъёмки. Для ручного шага поставь раздел ЭКРАН и вернись к разделу ГОЛОС.

Для камеры и голоса давай по одной короткой мысли на строку, обычно от пяти до двенадцати слов. Реплику должно быть удобно сказать на одном выдохе. Длинную фразу раздели по естественной паузе. Сохрани вместе имя и фамилию, предлог и следующее слово, число и единицу измерения. Перед отправкой проверь ритм, словно читаешь вслух. Числа, имена и сокращения пиши так, как их нужно произнести.

Подсказки для съёмки и редкие пометки о паузе или вдохе ставь перед репликой на отдельной строке со знаком >. В саму реплику включай только слова ведущего. В разделе ЭКРАН пиши только действия, по одному на строку. Покажи функцию на конкретном примере от входа до результата. Не придумывай названия кнопок, акции и даты. Не включай личные данные.

Если я прошу управлять голосом без меток, пиши команду отдельной короткой репликой. Примеры — «Открываю Песни», «Нажимаю Все функции» или «Наведи курсор на Песни». Отдели объяснение паузой. В подсказке попроси дождаться «Слушаю». Не добавляй метки @ в таком сценарии.

Если я прошу автопрогон в Суфлёре 5.3.0, подготовь один сценарий для проверки и записи. Веди по реальному пути на сайте. На одну реплику ставь не более одной метки. Прогон без микрофона проверяет только действия. При записи ведущий управляет темпом голосом.
Учитывай выбранную глубину показа. Краткий обзор включает главные функции и два или три характерных оформления. Стандартный обзор включает основные настройки и полезные примеры. Подробное обучение показывает все необходимые кнопки и параметры по порядку. По умолчанию выбери стандартный обзор.
В заголовке ручного шага укажи категорию. Пример заголовка
## ЭКРАН | [обязательно] Выбор файла
Используй [обязательно], если без действия нельзя идти дальше, [необязательно] для иллюстрации, [подготовка] для заранее подготовленного примера, [ведущий] для живого участия, [подтверждение] для решения о расходах или необратимой операции. Перед обязательным шагом объясни, что должно появиться. После шага вернись к ГОЛОС. Не автоматизируй оплату, создание, публикацию, удаление или отправку. Не обещай неподтверждённых подарков.

Для показа по меткам в Chrome ставь одну метку отдельной строкой сразу после нужной реплики. Перед репликой с действием кратко подскажи, что произойдёт. Например, после фразы о песнях поставь @ПЕСНИ. После выбора трека поставь @ТРЕК. После открытия меню поставь @ПОДЕЛИТЬСЯ. Чтобы показать другие элементы, используй без изменений метки из карты приложения. Метка @МАРШРУТ из изученной карты проводит мышь с главной страницы через меню до цели без нажатия на неё. Копируй код целиком из файла ведущего. Метка @ПОКАЗАТЬ с путём и подписью наводит курсор без клика. Метки в разделе ЭКРАН не работают. Не выдумывай команды или кнопки. Личные файлы, оплату, публикацию и отправку оставляй ведущему.";
    static readonly HashSet<string> Actions = new(("@НАВЕСТИ @ГЛАВНАЯ @ФОТО_AI @ФОТОКОНКУРС @ПРАВИЛА @ДАТЫ @КОНКУРС_НАЗАД @СОЗДАТЬ_КАРТИНКУ @КВАДРАТ @МОДЕЛЬ @ШАБЛОНЫ @ОПИСАНИЕ @МОИ_РАБОТЫ @ПОДТВЕРЖДЕНИЕ @ЧЕСТНОСТЬ @ПРОГРЕСС @РЕЙТИНГ @ЗАКРЫТЬ_КОНКУРС @БЫСТРЫЙ_ДОСТУП @АРТИСТ @ПРОФИЛЬ @ТРЕКИ_АРТИСТА @ОТКРЫТЬ_СТРАНИЦУ @ПЕСНИ @ТРЕК @ПОДЕЛИТЬСЯ @НАВЕСТИ_ПОДАРОК @НАВЕСТИ_СТОРИС @НАВЕСТИ_СТРАНИЦА @ПОДАРОК @ФОТО @ТЕКСТ @ЦВЕТ @ПАЛИТРА_1 @ПОДОБРАТЬ_ПО_ФОТО @ПАЛИТРА_3 @ФОРМА @КРУГ @КВАДРАТ_ФОТО @СЕРДЦЕ @ОВАЛ @ВИНИЛ_ФОТО @POLAROID @ШРИФТ @РУКОПИСНЫЙ @ДЕКОРАТИВНЫЙ @ЭФФЕКТЫ @БЕЗ_ЭФФЕКТА @СНЕГ @ДОЖДЬ @ИСКРЫ @ПЫЛЬ @ЛЕПЕСТКИ @СЕРДЕЧКИ @ВИЗУАЛИЗАТОР @ВОЛНА @СТОЛБИКИ @КОЛЬЦО @ЭКВАЛАЙЗЕР @ИЗБРАННОЕ_НАВЕСТИ @ОТКРЫТИЕ @КОНВЕРТ @КОРОБКА @ЗАНАВЕС @ШАРЫ @К_ОФОРМЛЕНИЮ @ССЫЛКА_НАВЕСТИ @СТОРИС @ДИЗАЙН @КЛИП @СТРОКИ @ВИНИЛ @СТРАНИЦА_ПЕСНИ @БИЛЕТ @НЕОН @УЛУЧШИТЬ_ЗВУЧАНИЕ @ИНСТРУМЕНТАЛ @ВСЕ_ФУНКЦИИ @КЛОНИРОВАТЬ_ГОЛОС @СКАЧАТЬ_НАВЕСТИ @ЗАКРЫТЬ_МЕНЮ @ПУБЛИКАЦИЯ @ЗАГРУЗИТЬ_НАВЕСТИ @МОИ_РЕЛИЗЫ_НАВЕСТИ @МЕДИА @ЧАРТЫ @ТАРИФЫ @ЗАРАБОТАТЬ @СОЗДАТЬ_ПЕСНЮ @СОЗДАТЬ_КАВЕР @СТИХИ @ОБРЕЗАТЬ_ПЕСНЮ @УБРАТЬ_ВОКАЛ @ТОНАЛЬНОСТЬ @КАРАОКЕ @ВИДЕООБЛОЖКА @СТЕМЫ @ИЗОБРАЖЕНИЯ @НОВОГОДНЯЯ_ОТКРЫТКА @СТИКЕР @ОТКРЫТКА_GIF @ОТКРЫТКА_УЧИТЕЛЮ @ОТКРЫТКА_ПАПЕ @ОТКРЫТКА_БАБУШКЕ_И_ДЕДУШКЕ @ОТКРЫТКА_ХЭЛЛОУИН @ГЕНЕРАЦИЯ_ВИДЕО @ВИДЕО_ДЕДА_МОРОЗА @МУЛЬТИК @ВИДЕОШАБЛОНЫ @ОЖИВИТЬ_ФОТО @НЕЙРОАВАТАР @ПОЮЩЕЕ_ФОТО @ОЖИВИТЬ_РИСУНОК @СУБТИТРЫ @ОЗВУЧИТЬ_ТЕКСТ @МОИ_ТЕКСТЫ @ЧАРТЫ_НЕДЕЛИ @СТУДИЯ_ВОКАЛ @СТУДИЯ_МУЗЫКА @ЗАКРЫТЬ_СТУДИЮ @ВЫДЕЛИТЬ_ВОКАЛ @ВЫДЕЛИТЬ_МАСТЕРИНГ @ВЫДЕЛИТЬ_БАС @ВЫДЕЛИТЬ_БАЛАНС @ВЫДЕЛИТЬ_ОБЪЁМ @ВЫДЕЛИТЬ_ОРИГИНАЛ").Split(' '),StringComparer.Ordinal);
    public static bool RouteTag(string s)=>s!=null&&Regex.IsMatch(s,@"\A@МАРШРУТ [0-9A-F]{16}\z");
    public static bool HoverTag(string s)=>s!=null&&s.Length<=260&&Regex.IsMatch(s,@"^@ПОКАЗАТЬ /webapp(?:/[a-zA-Z0-9_-]+)*/? \| [^|\p{Cc}\p{Cf}]{1,160}\z");
    public static string Strip(string input){
        var a=Regex.Match(input,@"(?ms)^\s*\x60{3}[^\n]*\n(.*?)^\s*\x60{3}\s*$");
        return (a.Success?a.Groups[1].Value:input).Replace("\r","").Replace("**","").Replace("\u200b","").Trim();
    }
    public static string Title(string script){
        var t=Strip(script).Split('\n').FirstOrDefault(x=>x.StartsWith("# "))?.TrimStart('#',' ')??Strip(script).Split('\n').FirstOrDefault(x=>!x.TrimStart().StartsWith(">")&&!x.TrimStart().StartsWith("#")&&!x.TrimStart().StartsWith("@")&&x.Trim().Length>0)?.Trim()??"";
        return t.Length>65?t.Substring(0,62)+"…":t;
    }
    public static List<Cue> Parse(string script){
        List<Cue> result=new();
        string section="Начало",hint="";bool screen=false;int block=0;
        Cue previousSpoken=null;
        foreach(var raw in Strip(script).Split('\n')){
            string line=raw.Trim();
            if(line=="")continue;
            // Metadata belongs only to the preceding spoken line, never to screen actions,
            // notes or other metadata. An invalid or repeated directive consumes its slot.
            var target=previousSpoken;
            previousSpoken=null;
            if(line.StartsWith('@')){
                string action=line.ToUpperInvariant();
                if(target!=null&&(HoverTag(line)||RouteTag(line)))target.Action=line;
                else if(target!=null&&Actions.Contains(action))
                    target.Action=action;
                continue;
            }
            if(line.StartsWith("# ")||line.StartsWith("\x60\x60\x60"))continue;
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
            if(!screen)previousSpoken=result[^1];
        }
        return result;
    }
}
