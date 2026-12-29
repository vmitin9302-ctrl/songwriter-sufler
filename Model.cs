using System.IO;
using System.IO.Compression;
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
    public string DeviceId {get;set;} = "";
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
    internal Task SaveProgress(Project p)=>Store.SaveProgress(p,Font);
    internal static void NormalizePosition(Project p){
        p.Done??=new();
        if(p.At==0&&p.Word==0&&p.Done.Count==0)return;
        var cues=TextTools.Parse(p.Script);
        if(p.At<0||p.At>=cues.Count)p.Word=0;
        p.At=Math.Clamp(p.At,0,Math.Max(0,cues.Count-1));
        p.Word=cues.Count==0?0:Math.Clamp(p.Word,0,Math.Max(0,MatchRu.Words(cues[p.At].Text).Length-1));
        var blocks=cues.Select(c=>c.Block).ToHashSet();
        p.Done=p.Done.Where(blocks.Contains).Distinct().ToList();
    }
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
        if(ps==null||ps.Count==0||ps.Count>ProjectArchive.MaxProjects||ps.Any(p=>p==null||string.IsNullOrWhiteSpace(p.Title)||p.Title.Length>160||p.Script==null||p.Script.Length>150000))throw new InvalidDataException("Файл не содержит подходящих проектов.");
        foreach(var p in ps){NormalizePosition(p);p.Id=Guid.NewGuid();p.Changed=DateTime.Now;}
        return ps;
    }
}
// A small backup stays a normal JSON. Every larger archive contains independently
// importable JSON parts. Validation uses the same reader as both import dialogs.
internal static class ProjectArchive {
    public const int MaxProjects=10_000;
    const int PartSize=50_000_000,MaxBytes=256_000_000;
    static readonly byte[] Prefix="{\"Projects\":["u8.ToArray(),Suffix="]}"u8.ToArray();
    // A large restore may contain thousands of versions with the same title.
    // Check each occupied suffix only once, including a shared truncated stem.
    internal static void ResolveTitles(IEnumerable<Project> existing,IEnumerable<Project> incoming){
        var used=existing.Select(p=>p.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var next=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(var project in incoming){
            if(used.Add(project.Title))continue;
            string stem=TextTools.FitTitle(project.Title,145);
            int suffix=next.GetValueOrDefault(stem,2);
            string candidate;
            do{candidate=stem+" · "+suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);suffix++;}
            while(!used.Add(candidate));
            project.Title=candidate;
            next[stem]=suffix;
        }
    }
    internal static List<byte[]> Prepare(List<Project> projects){
        if(projects.Count==0)throw new InvalidDataException("Нет сохранённых проектов. Сначала сохрани черновик в «Мои проекты».");
        var parts=new List<byte[]>();
        using var chunk=new MemoryStream();
        int count=0;
        void Finish(){
            chunk.Write(Suffix);
            parts.Add(chunk.ToArray());
            chunk.SetLength(0);
            count=0;
        }
        foreach(var p in projects){
            var raw=JsonSerializer.SerializeToUtf8Bytes(p,Library.Json);
            if(raw.Length+Prefix.Length+Suffix.Length>PartSize)
                throw new InvalidDataException("Один проект превышает размер части архива.");
            if(count>=500||chunk.Length+1+raw.Length+Suffix.Length>PartSize)Finish();
            if(count++==0)chunk.Write(Prefix);else chunk.WriteByte((byte)',');
            chunk.Write(raw);
        }
        Finish();
        return parts;
    }
    public static bool Separate(List<byte[]> parts,int count)=>count>MaxProjects||parts.Sum(p=>(long)p.Length)>MaxBytes;
    static string Part(int n)=>$"Projects-{n:D5}.json";
    public static void Save(string path,List<byte[]> parts,List<Project> expected){
        string temp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid()+".tmp");
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                if(parts.Count==1)stream.Write(parts[0]);
                else{
                    using var zip=new ZipArchive(stream,ZipArchiveMode.Create,true);
                    for(int i=0;i<parts.Count;i++){
                        using var target=zip.CreateEntry(Part(i+1),CompressionLevel.Fastest).Open();
                        target.Write(parts[i]);
                    }
                }
                stream.Flush(true);
            }
            // Reopen the actual staged file before replacing a user's backup.
            int index=0;
            foreach(var part in ReadParts(temp,parts.Count>1,true)){
                foreach(var p in part){
                    if(index>=expected.Count||p.Title!=expected[index].Title||p.Script!=expected[index].Script)
                        throw new InvalidDataException("Данные не совпали при проверке архива.");
                    index++;
                }
            }
            if(index!=expected.Count)throw new InvalidDataException("Не все проекты попали в архив.");
            File.Move(temp,path,true);
        }finally{File.Delete(temp);}
    }
    public static List<Project> Load(string path)=>ReadParts(path,string.Equals(Path.GetExtension(path),".zip",StringComparison.OrdinalIgnoreCase),false)
        .SelectMany(part=>part).ToList();
    static IEnumerable<List<Project>> ReadParts(string path,bool zipped,bool verifying){
        using var input=File.OpenRead(path);
        if(!zipped){
            if(input.Length>MaxBytes)throw new InvalidDataException("Размер JSON превышает 256 МБ.");
            var bytes=new byte[(int)input.Length];
            input.ReadExactly(bytes);
            yield return Library.Import(LibraryStore.StrictText(bytes));
            yield break;
        }
        const string limit="Распакуй ZIP и добавь файлы Projects по очереди через «Импорт JSON».";
        if(!verifying&&input.Length>MaxBytes+1_000_000)throw new InvalidDataException(limit);
        using var archive=new ZipArchive(input,ZipArchiveMode.Read);
        if(archive.Entries.Count==0)throw new InvalidDataException("Архив пуст.");
        long size=0,projects=0;
        int i=0;
        foreach(var entry in archive.Entries){
            if(entry.FullName!=Part(++i)||entry.Length is <=0 or >PartSize)
                throw new InvalidDataException("Выбери ZIP с проектами Суфлёра или отдельный JSON.");
            size+=entry.Length;
            if(!verifying&&size>MaxBytes)throw new InvalidDataException(limit);
            var bytes=new byte[(int)entry.Length];
            using var src=entry.Open();
            src.ReadExactly(bytes);
            if(src.ReadByte()!=-1)throw new InvalidDataException("Размер части архива не совпал.");
            var part=Library.Import(LibraryStore.StrictText(bytes));
            projects+=part.Count;
            if(!verifying&&projects>MaxProjects)throw new InvalidDataException(limit);
            yield return part;
        }
    }
}

// Separate store instances keep the smoke test away from the user's real profile.
internal sealed class LibraryStore {
    readonly string v2,v3,v4,v5,v54,v541,v542;
    static readonly string[] Sources={"projects.json","projects.json.bak","unsaved.json","unsaved.json.bak","quick.json","quick.json.bak"};
    static readonly string[] WithMap=[..Sources,"chrome-map.dat"];
    static readonly string[] WithProgress=[..WithMap,"progress.json","progress.json.bak"];
    public string Folder {get;}
    public string FilePath => Path.Combine(Folder,"projects.json");
    public string DraftPath => Path.Combine(Folder,"unsaved.json");
    public string SnapshotFolder => MigrationSource().Snapshot;
    string Marker => Path.Combine(Folder,".initialized");
    public string Notice {get;private set;}="";
    public LibraryStore(string songwriter){
        v2=Path.Combine(songwriter,"Sufler");
        v3=Path.Combine(songwriter,"Sufler3");
        v4=Path.Combine(songwriter,"Sufler4");
        v5=Path.Combine(songwriter,"Sufler5");
        v54=Path.Combine(songwriter,"Sufler54");
        v541=Path.Combine(songwriter,"Sufler541");
        v542=Path.Combine(songwriter,"Sufler542");
        Folder=Path.Combine(songwriter,"Sufler543");
    }
    // A marker alone has no content. A real empty projects.json, on the other
    // hand, must be respected, since the user may have deleted everything.
    (string Origin,string Snapshot,string Version,string[] Names) MigrationSource(){
        var sources=new (string Origin,string Snapshot,string Version,string[] Names)[]{
            (v542,Path.Combine(Folder,"Backup-5.4.2"),"5.4.2",WithProgress),
            (v541,Path.Combine(Folder,"Backup-5.4.1"),"5.4.1",WithProgress),
            (v54,Path.Combine(Folder,"Backup-5.4.0"),"5.4.0",WithProgress),
            (v5,Path.Combine(Folder,"Backup-5.3"),"5.0–5.3",WithMap),
            (v4,Path.Combine(Folder,"Backup-4.3.1"),"4",WithMap),
            (v3,Path.Combine(Folder,"Backup-3.0"),"3",Sources),
            (v2,Path.Combine(Folder,"Backup-2.1"),"2.1",Sources[..4])
        };
        // Pin the same source after an interruption. Never merge two profiles.
        foreach(var src in sources)if(Directory.Exists(src.Snapshot))return src;
        foreach(var src in sources)
            // A cursor alone cannot restore a project. Ignore orphaned
            // progress files when choosing a source, but keep them in a real profile.
            if(src.Names.Any(name=>!name.StartsWith("progress.",StringComparison.Ordinal)&&
                File.Exists(Path.Combine(src.Origin,name))))return src;
        return sources[^1];
    }
    void Report(string note){
        if(!Notice.Contains(note))Notice+=(Notice.Length==0?"":"\n")+note;
    }
    // Flush the new file on the same volume before replacing the previous version.
    // When repairing, preserve the good backup and archive the damaged file separately.
    static void Atomic(string path,byte[] data,bool repair=false,DateTime? modified=null){
        string dir=Path.GetDirectoryName(path);
        Directory.CreateDirectory(dir);
        string tmp=Path.Combine(dir,Guid.NewGuid()+".tmp");
        try{
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                stream.Write(data);
                stream.Flush(true);
            }
            // File timestamps determine whether a temporary cursor is newer
            // than the library. Apply them before the atomic migration rename.
            if(modified.HasValue)File.SetLastWriteTimeUtc(tmp,modified.Value);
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
    // During a take keep a single compact cursor file. Only immutable values
    // cross the dispatcher boundary. The most recent update wins while busy.
    sealed record Cursor([property:JsonRequired] Guid Id,[property:JsonRequired] DateTime Revision,
        [property:JsonRequired] int At,[property:JsonRequired] int Word,[property:JsonRequired] double Font);
    string CursorPath=>Path.Combine(Folder,"progress.json");
    readonly object cursorGate=new();
    Cursor nextCursor;
    Task cursorTask=Task.CompletedTask;
    bool writing;
    public Task SaveProgress(Project project,double font){
        lock(cursorGate){
            nextCursor=new(project.Id,project.Changed,project.At,project.Word,font);
            if(!writing){
                writing=true;
                cursorTask=Task.Run(()=>{
                    while(true){
                        Cursor update;
                        lock(cursorGate){
                            update=nextCursor;nextCursor=null;
                            if(update==null){writing=false;return;}
                        }
                        try{Write(CursorPath,update);}
                        catch{lock(cursorGate)writing=false;throw;}
                    }
                });
            }
            return cursorTask;
        }
    }
    public void Save(Library data){
        // Invoked on the owner thread on close, project switch or explicit edits.
        // This full save includes the latest in-memory position even after an I/O failure.
        try{cursorTask.GetAwaiter().GetResult();}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        Write(FilePath,data);
        try{File.Delete(CursorPath+".bak");File.Delete(CursorPath);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            Report("Не удалось очистить временную позицию чтения.");
        }
    }
    void RestoreProgress(Library data){
        if(!Exists(CursorPath))return;
        try{
            var source=CursorPath;
            var current=TryRead<Cursor>(source);
            if(current==null){source+=".bak";current=TryRead<Cursor>(source);}
            if(current==null){Report("Открыта позиция из библиотеки. Временная позиция повреждена.");return;}
            var target=data.Projects.FirstOrDefault(p=>p.Id==current.Id&&p.Changed==current.Revision);
            if(target==null||File.GetLastWriteTimeUtc(source)<File.GetLastWriteTimeUtc(FilePath))return;
            if(source!=CursorPath)Report("Позиция чтения восстановлена из резервной копии.");
            target.At=current.At;target.Word=current.Word;Library.NormalizePosition(target);
            data.Font=Math.Clamp(current.Font,24,104);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            Report("Открыта последняя позиция из библиотеки.");
        }
    }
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
    internal static string StrictText(ReadOnlySpan<byte> bytes){
        try{
            foreach(var enc in LegacyUnicode)
                if(bytes.StartsWith(enc.Preamble))return enc.GetString(bytes[enc.Preamble.Length..]);
            if(bytes.StartsWith(Encoding.UTF8.Preamble))bytes=bytes[Encoding.UTF8.Preamble.Length..];
            return new UTF8Encoding(false,true).GetString(bytes);
        }catch(DecoderFallbackException e){
            throw new InvalidDataException("Архив содержит повреждённый текст. Выбери исправный файл UTF-8 или Unicode с меткой кодировки.",e);
        }
    }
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
            if(data is Cursor c&&(c.Id==Guid.Empty||c.Revision==default||c.At<0||c.Word<0||
                !double.IsFinite(c.Font)||c.Font<=0))return null;
            if(data is Library db){
                if(db.Projects==null||!db.Projects.All(Valid))return null;
                db.Device??="";db.DeviceId??="";db.Pronunciation??="";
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
            // Recovery must not make the library look newer than its last saved word.
            Atomic(path,File.ReadAllBytes(path+".bak"),true,File.GetLastWriteTimeUtc(path+".bak"));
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
        var (legacy,folder,version,names)=MigrationSource();
        var versions=new[]{v542,v541,v54,v5,v4,v3,v2};
        if(versions.TakeWhile(v=>v!=legacy).Any(v=>File.Exists(Path.Combine(v,".initialized"))))
            Report("В более новом профиле нет данных. Проверена предыдущая библиотека.");
        if(!Exists(Path.Combine(legacy,"projects.json"))){
            foreach(var other in versions.SkipWhile(v=>v!=legacy).Skip(1)){
                if(!Exists(Path.Combine(other,"projects.json")))continue;
                Report("В другой версии есть проекты. Для переноса выбери «Импорт JSON» и файл из "+other);
                break;
            }
        }
        foreach(var name in names){
            string source=Path.Combine(legacy,name),snapshot=Path.Combine(folder,name);
            if(!File.Exists(snapshot)&&File.Exists(source)){
                if(name=="chrome-map.dat"&&new FileInfo(source).Length>20*1024*1024){
                    Report("Старая карта больше 20 МБ. Оригинал сохранён. Повтори изучение сайта.");continue;
                }
                Atomic(snapshot,File.ReadAllBytes(source),modified:File.GetLastWriteTimeUtc(source));
            }
            if(File.Exists(snapshot)&&!File.GetAttributes(snapshot).HasFlag(FileAttributes.ReadOnly))
                File.SetAttributes(snapshot,File.GetAttributes(snapshot)|FileAttributes.ReadOnly);
        }
        if(!Directory.Exists(folder))return;
        foreach(var name in names){
            string snapshot=Path.Combine(folder,name);
            string target=Path.Combine(Folder,name);
            if(File.Exists(snapshot)&&!File.Exists(target))
                Atomic(target,File.ReadAllBytes(snapshot),modified:File.GetLastWriteTimeUtc(snapshot));
        }
        Report("Данные версии "+version+" скопированы. Оригиналы остались на месте.");
    }
    public Library Load(){
        var first=!File.Exists(Marker);
        if(first){
            if(Directory.Exists(SnapshotFolder)||(!Exists(FilePath)&&!Exists(DraftPath)&&!Exists(QuickPath)))Migrate();
            Atomic(Marker,Encoding.UTF8.GetBytes("Sufler543"));
        }
        var db=Read<Library>(FilePath,"Список проектов");
        if(db!=null){
            if(first)foreach(var p in db.Projects)Library.NormalizePosition(p);
            RestoreProgress(db);
            return db;
        }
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

Если я прошу автоматический показ по меткам, ставь одну метку отдельной строкой сразу после нужной реплики. Не добавляй к метке номера, маркеры списка, пояснения и обратные кавычки. В разделе ЭКРАН меток быть не должно.

Если я прошу автопрогон в Суфлёре 5.4.3, подготовь один сценарий для проверки и записи. Веди по реальному пути на сайте. На одну реплику ставь не более одной метки. Прогон без микрофона проверяет только действия. При записи ведущий управляет темпом голосом.
Учитывай выбранную глубину показа. Краткий обзор включает главные функции и два или три характерных оформления. Стандартный обзор включает основные настройки и полезные примеры. Подробное обучение показывает все необходимые кнопки и параметры по порядку. По умолчанию выбери стандартный обзор.
В заголовке ручного шага укажи категорию. Пример заголовка
## ЭКРАН | [обязательно] Выбор файла
Используй [обязательно], если без действия нельзя идти дальше, [необязательно] для иллюстрации, [подготовка] для заранее подготовленного примера, [ведущий] для живого участия, [подтверждение] для решения о расходах или необратимой операции. Перед обязательным шагом объясни, что должно появиться. После шага вернись к ГОЛОС. Не автоматизируй оплату, создание, публикацию, удаление или отправку. Не обещай неподтверждённых подарков.

Для автоматического показа ведущий читает реплику перед меткой целиком. Оставь на ней одну короткую мысль и отдели её от вольного рассказа. В разделе ЭКРАН обязательно укажи действие отдельной строкой. Перед репликой с действием кратко подскажи, что произойдёт. Например, после фразы о песнях поставь @ПЕСНИ. После выбора трека поставь @ТРЕК. После открытия меню поставь @ПОДЕЛИТЬСЯ. Чтобы показать другие элементы, используй без изменений метки из карты приложения. Метка @МАРШРУТ из изученной карты проводит мышь с главной страницы через меню до цели без нажатия на неё. Копируй код целиком из файла ведущего. Метка @ПОКАЗАТЬ с путём и подписью наводит курсор без клика. Метки в разделе ЭКРАН не работают. Не выдумывай команды или кнопки. Личные файлы, оплату, публикацию и отправку оставляй ведущему.";
    static readonly HashSet<string> Actions = new(("@НАВЕСТИ @ГЛАВНАЯ @ФОТО_AI @ФОТОКОНКУРС @ПРАВИЛА @ДАТЫ @КОНКУРС_НАЗАД @СОЗДАТЬ_КАРТИНКУ @КВАДРАТ @МОДЕЛЬ @ШАБЛОНЫ @ОПИСАНИЕ @МОИ_РАБОТЫ @ПОДТВЕРЖДЕНИЕ @ЧЕСТНОСТЬ @ПРОГРЕСС @РЕЙТИНГ @ЗАКРЫТЬ_КОНКУРС @БЫСТРЫЙ_ДОСТУП @АРТИСТ @ПРОФИЛЬ @ТРЕКИ_АРТИСТА @ОТКРЫТЬ_СТРАНИЦУ @ПЕСНИ @ТРЕК @ПОДЕЛИТЬСЯ @НАВЕСТИ_ПОДАРОК @НАВЕСТИ_СТОРИС @НАВЕСТИ_СТРАНИЦА @ПОДАРОК @ФОТО @ТЕКСТ @ЦВЕТ @ПАЛИТРА_1 @ПОДОБРАТЬ_ПО_ФОТО @ПАЛИТРА_3 @ФОРМА @КРУГ @КВАДРАТ_ФОТО @СЕРДЦЕ @ОВАЛ @ВИНИЛ_ФОТО @POLAROID @ШРИФТ @РУКОПИСНЫЙ @ДЕКОРАТИВНЫЙ @ЭФФЕКТЫ @БЕЗ_ЭФФЕКТА @СНЕГ @ДОЖДЬ @ИСКРЫ @ПЫЛЬ @ЛЕПЕСТКИ @СЕРДЕЧКИ @ВИЗУАЛИЗАТОР @ВОЛНА @СТОЛБИКИ @КОЛЬЦО @ЭКВАЛАЙЗЕР @ИЗБРАННОЕ_НАВЕСТИ @ОТКРЫТИЕ @КОНВЕРТ @КОРОБКА @ЗАНАВЕС @ШАРЫ @К_ОФОРМЛЕНИЮ @ССЫЛКА_НАВЕСТИ @СТОРИС @ДИЗАЙН @КЛИП @СТРОКИ @ВИНИЛ @СТРАНИЦА_ПЕСНИ @БИЛЕТ @НЕОН @УЛУЧШИТЬ_ЗВУЧАНИЕ @ИНСТРУМЕНТАЛ @ВСЕ_ФУНКЦИИ @КЛОНИРОВАТЬ_ГОЛОС @СКАЧАТЬ_НАВЕСТИ @ЗАКРЫТЬ_МЕНЮ @ПУБЛИКАЦИЯ @ЗАГРУЗИТЬ_НАВЕСТИ @МОИ_РЕЛИЗЫ_НАВЕСТИ @МЕДИА @ЧАРТЫ @ТАРИФЫ @ЗАРАБОТАТЬ @СОЗДАТЬ_ПЕСНЮ @СОЗДАТЬ_КАВЕР @СТИХИ @ОБРЕЗАТЬ_ПЕСНЮ @УБРАТЬ_ВОКАЛ @ТОНАЛЬНОСТЬ @КАРАОКЕ @ВИДЕООБЛОЖКА @СТЕМЫ @ИЗОБРАЖЕНИЯ @НОВОГОДНЯЯ_ОТКРЫТКА @СТИКЕР @ОТКРЫТКА_GIF @ОТКРЫТКА_УЧИТЕЛЮ @ОТКРЫТКА_ПАПЕ @ОТКРЫТКА_БАБУШКЕ_И_ДЕДУШКЕ @ОТКРЫТКА_ХЭЛЛОУИН @ГЕНЕРАЦИЯ_ВИДЕО @ВИДЕО_ДЕДА_МОРОЗА @МУЛЬТИК @ВИДЕОШАБЛОНЫ @ОЖИВИТЬ_ФОТО @НЕЙРОАВАТАР @ПОЮЩЕЕ_ФОТО @ОЖИВИТЬ_РИСУНОК @СУБТИТРЫ @ОЗВУЧИТЬ_ТЕКСТ @МОИ_ТЕКСТЫ @ЧАРТЫ_НЕДЕЛИ @СТУДИЯ_ВОКАЛ @СТУДИЯ_МУЗЫКА @ЗАКРЫТЬ_СТУДИЮ @ВЫДЕЛИТЬ_ВОКАЛ @ВЫДЕЛИТЬ_МАСТЕРИНГ @ВЫДЕЛИТЬ_БАС @ВЫДЕЛИТЬ_БАЛАНС @ВЫДЕЛИТЬ_ОБЪЁМ @ВЫДЕЛИТЬ_ОРИГИНАЛ").Split(' '),StringComparer.Ordinal);
    public static bool RouteTag(string s)=>s!=null&&Regex.IsMatch(s,@"\A@МАРШРУТ [0-9A-F]{16}\z");
    public static bool HoverTag(string s)=>s!=null&&s.Length<=260&&Regex.IsMatch(s,@"^@ПОКАЗАТЬ /webapp(?:/[a-zA-Z0-9_-]+)*/? \| [^|\p{Cc}\p{Cf}]{1,160}\z");
    // Keep line numbers stable across Markdown, CRLF and old CR-only files.
    // A code fence is just a boundary. Never discard the surrounding script.
    public static string Strip(string input)=>input.ReplaceLineEndings("\n").Replace("**","").Replace("\u200b","").Replace("\ufeff","");
    static bool Fence(string line)=>line.StartsWith("\x60\x60\x60",StringComparison.Ordinal)||line.StartsWith("~~~",StringComparison.Ordinal);
    // Decorative symbols and numbering in a Markdown heading must not
    // turn a manual screen action into a voice-triggered command.
    static readonly Regex ManualHeading=new(@"^[^\p{L}]*ЭКРАН",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex EmbeddedTag=new(@"(?<![\p{L}\p{N}_])@[\p{L}\p{N}_]+");
    static bool HasMisplacedTag(string text){
        foreach(Match m in EmbeddedTag.Matches(text)){
            var key=m.Value.ToUpperInvariant();
            if(Actions.Contains(key)||key is "@ПОКАЗАТЬ" or "@МАРШРУТ")return true;
        }
        return false;
    }
    static string Line(string raw){
        string value=raw.Trim();
        // Accept a single, standalone code span. Never extract an action
        // from a list item, a struck-through example or a sentence.
        if(value.Length>2&&value[0]=='`'&&value[^1]=='`'&&value[1]=='@'&&value.AsSpan(1,value.Length-2).IndexOf('`')<0)
            return value[1..^1];
        return value;
    }
    internal static bool FitsPaste(int length,int selected,string text,int limit){
        int room=limit-(length-selected);
        return text.Length<=room&&!text.Contains('\0')&&text.ReplaceLineEndings("\r\n").Length<=room;
    }
    // Preserve a complete text element at the title limit, including joined emoji.
    internal static string FitTitle(string title,int limit){
        if(title.Length<=limit)return title;
        var it=System.Globalization.StringInfo.GetTextElementEnumerator(title);
        while(it.MoveNext()){
            int pos=it.ElementIndex;
            if(pos+it.GetTextElement().Length>limit)return pos==0?"…":title[..pos];
        }
        return title;
    }
    public static string Title(string script){
        string fallback="";
        foreach(string raw in Strip(script).Split('\n')){
            var line=Line(raw);
            if(line.StartsWith("# ",StringComparison.Ordinal)){
                fallback=line.TrimStart('#',' ');break;
            }
            if(fallback.Length==0&&line.Length!=0&&line[0] is not ('>' or '#' or '@')&&!Fence(line))
                fallback=line;
        }
        return fallback.Length>65?FitTitle(fallback,62)+"…":fallback;
    }
    internal sealed class Diagnostics {
        public int Invalid,FirstLine,Fences;
        public string Reason="";
        public void Reject(int line,string reason){
            if(Invalid++==0){FirstLine=line;Reason=reason;}
        }
        public string Issue=>Invalid==0?"":$"Ошибок в метках — {Invalid}. Строка {FirstLine}. {Reason}";
    }
    public static List<Cue> Parse(string script)=>Parse(script,null);
    internal static List<Cue> Parse(string script,Diagnostics diagnostics){
        const int MaxWords=26,MinTail=5;
        List<Cue> result=new();
        string section="Начало";bool screen=false;int block=0;
        var hint=new StringBuilder();
        int emptyScreen=0;
        string[] previousTokens=null;
        Cue previousSpoken=null;int number=0;
        foreach(var raw in Strip(script).Split('\n')){
            number++;string line=Line(raw);
            if(line=="")continue;
            // Metadata belongs only to the preceding spoken line, never to screen actions,
            // notes or other metadata. An invalid or repeated directive consumes its slot.
            var target=previousSpoken;
            previousSpoken=null;
            var prior=previousTokens;
            previousTokens=null;
            if(line.StartsWith('@')){
                string action=line.ToUpperInvariant();
                if(target!=null&&(HoverTag(line)||RouteTag(line)))target.Action=line;
                else if(target!=null&&Actions.Contains(action))
                    target.Action=action;
                else diagnostics?.Reject(number,screen?"В разделе ЭКРАН команды не выполняются.":
                    target==null?"Поставь одну метку после реплики.":"Неизвестная метка. Сверь её со справочником.");
                // Keep the cue count stable, but do not arm just the last
                // word when the parser itself split a long tagged line.
                if(target!=null&&target.Action!=""&&prior is {Length:>MaxWords}&&prior.Length%MaxWords is >0 and <MinTail){
                    int start=(prior.Length/MaxWords-1)*MaxWords;
                    int end=prior.Length-MinTail;
                    result[^2].Text=string.Join(" ",prior,start,end-start);
                    target.Text=string.Join(" ",prior,end,MinTail);
                }
                continue;
            }
            if(Fence(line)){if(diagnostics!=null)diagnostics.Fences++;continue;}
            if(line.StartsWith("# ",StringComparison.Ordinal))continue;
            if(line.StartsWith("##",StringComparison.Ordinal)){
                if(emptyScreen>0)diagnostics?.Reject(emptyScreen,"Добавь действие на отдельной строке в разделе ЭКРАН.");
                section=line.TrimStart('#').TrimStart();screen=ManualHeading.IsMatch(section);
                emptyScreen=screen?number:0;
                hint.Clear();block++;continue;
            }
            if(line.StartsWith('>')){
                var note=line.TrimStart('>',' ').Trim();
                if(note.Length!=0){
                    if(hint.Length!=0)hint.Append(' ');
                    hint.Append(note);
                }
                continue;
            }
            // Keep the original line available when opening for reading
            // only. It cannot accept another action on the following line.
            bool misplaced=line.Contains('@')&&HasMisplacedTag(line);
            if(misplaced)diagnostics?.Reject(number,"Поставь метку отдельной строкой после реплики, без списка и пояснений.");
            var tokens=MatchRu.Words(line);
            if(tokens.Length==0)continue;
            foreach(var span in tokens.Chunk(MaxWords)){
                result.Add(new Cue{Section=section,Hint=hint.ToString(),Text=string.Join(" ",span),Screen=screen,Block=block});
                hint.Clear();
            }
            emptyScreen=0;
            if(!screen&&!misplaced){previousSpoken=result[^1];previousTokens=tokens;}
        }
        if(emptyScreen>0)diagnostics?.Reject(emptyScreen,"Добавь действие на отдельной строке в разделе ЭКРАН.");
        return result;
    }
}
