using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Seen=Studio.ChromeDemo.Seen;

namespace Studio;

// Local to the map UI and route replay. Projects, backups and JSON export
// have no reference to this file. ProtectedData ships in Microsoft.WindowsDesktop.App.
internal sealed class LearnedMap(string folder) {
    const int MaxRows=25000,MaxBytes=20*1024*1024;
    readonly string file=Path.Combine(folder,"chrome-map.dat");
    public static LearnedMap Current {get;}=new(Library.Folder);
    readonly object gate=new();
    sealed record Index(long Written,long Created,byte[] Cipher,Dictionary<string,Seen> Tags);
    Index index;
    static readonly byte[] Purpose="Songwriter.Sufler.ChromeMap.1"u8.ToArray();
    static readonly Regex Route=new(@"\A/webapp(?:/[a-z][a-z0-9_-]{0,45}){0,4}/?\z",RegexOptions.CultureInvariant);
    static readonly Regex Identifier=new(@"\A[A-Za-z][A-Za-z0-9_-]{0,63}\z",RegexOptions.CultureInvariant);
    static readonly Regex Sensitive=new(
        @"[\p{Cc}\p{Cf}@₽$€£]|://|www\.|t\.me/|\b[\w-]+\.(ru|com|net|org|me|io)\b|"+
        @"баланс|кошел[её]к|доход|выплат|реквизит|банковск|алмаз|руб(?:л|\b)|сч[её]т|"+
        @"адрес|телефон|почт|контакт|логин|парол|секрет|фамил|имя пользователя|имя артиста|"+
        @"контрольн\w* фраз|код (?:доступ|подтвержден|вход)|дата рожден|паспорт|личн\w* данн|"+
        @"\b(?:идентификатор|инн|фио|id|смс|sms|pin|otp)\b|balance|wallet|secret|token|passw|mail|phone|"+
        @"(?:user|account|client|session)[_-]?id|[a-z0-9_+=/-]{28,}|\d{4,}",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool Private(string s)=>Sensitive.IsMatch(s)||s.Count(char.IsDigit)>=6;
    internal static bool SafeCaption(string text)=>text is {Length:>0 and <=90}&&!Private(text)&&text.IndexOfAny(['>','<','|','@',':','\u2028','\u2029'])<0;
    // Do not weaken the financial filter by permitting arbitrary text after "Баланс".
    static bool StudioBalance(Seen e)=>e.Path.TrimEnd('/')=="/webapp/songs"&&e.Kind=="Кнопка"&&
        e.State is "Студия звука" or "Студия обработки звука"&&
        e.Label is "Баланс" or "Баланс Мягкая коррекция" or "БалансМягкая коррекция";
    static bool Keep(Seen e){
        if(e==null||e.Path is not {Length:>0 and <=128}||!Route.IsMatch(e.Path)||
           e.State is not {Length:<=96}||e.Label is not {Length:>0 and <=160}||
           e.Kind is not ("Кнопка" or "Кнопка с меню" or "Ссылка" or "Флажок" or "Переключатель" or
               "Вкладка" or "Вкладки" or "Строка меню" or "Меню" or "Пункт меню" or "Вариант" or
               "Раздел" or "Панель инструментов" or "Ползунок" or "Поле выбора" or "Раскрывающийся список"))return false;
        if(e.Kind=="Раздел"&&!ChromeDemo.MatchingTags(e).Any())return false;
        if(e.Path.Split('/').Any(x=>x is "auth" or "login" or "signin" or "payment" or "account" or "profile" or "chat"||
            x.Length>0&&Private(x)))return false;
        return e.Label.Any(char.IsLetterOrDigit)&&!e.Label.StartsWith('#')&&
            !e.Label.StartsWith("Без подписи",StringComparison.OrdinalIgnoreCase)&&
            (!Private(e.Label)||StudioBalance(e))&&!Private(e.State);
    }
    // Never serialize a live UIA identity. Fields and user-entered values have
    // no representation in the persisted schema. A saved row is never "visible".
    static List<Seen> Filter(IEnumerable<Seen> items){
        var rows=new Dictionary<(string,string,string,string,string),Seen>();
        foreach(var e in items){
            if(!Keep(e))continue;
            string id=e.Id is {Length:>0 and <=64}&&Identifier.IsMatch(e.Id)&&!Private(e.Id)?e.Id:"";
            var key=(e.Path.TrimEnd('/'),e.State,e.Kind,e.Label,id);
            string trail=id==e.Id&&ChromeDemo.ValidTrail(e.Trail)?e.Trail:null;
            var replay=trail!=null&&ChromeDemo.VerifiedPath(e)?e.ReplayedUtc:null;
            if(rows.TryGetValue(key,out var old)){
                // Identity may have collapsed after sanitisation. Do not infer a path.
                if(old.Trail!=trail||id!=e.Id){trail=null;replay=null;}
            }
            bool slider=e.Kind=="Ползунок";
            rows[key]=new Seen(e.Path,e.State,e.Kind,e.Label,id,false,e.Enabled){
                Trail=trail,ObservedUtc=e.ObservedUtc,ReplayedUtc=replay,
                Minimum=slider?e.Minimum:null,Maximum=slider?e.Maximum:null,SmallChange=slider?e.SmallChange:null
            };
            if(rows.Count>MaxRows)throw new IOException("Карта превышает 25 000 элементов. Предыдущий файл сохранён.");
        }
        return rows.Values.ToList();
    }
    // Read the revision from the same handle as the data. Descriptions can use
    // metadata, but before moving the mouse verify the actual ciphertext too.
    FileStream Open(){
        var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(stream.Length is >=1 and <=MaxBytes)return stream;
        stream.Dispose();
        throw new IOException("Файл карты пуст или слишком велик.");
    }
    static byte[] ReadBytes(FileStream stream){
        var cipher=new byte[checked((int)stream.Length)];
        stream.ReadExactly(cipher);
        return cipher;
    }
    static List<Seen> Decode(byte[] cipher){
        try{
            byte[] data=ProtectedData.Unprotect(cipher,Purpose,DataProtectionScope.CurrentUser);
            try{
                var rows=JsonSerializer.Deserialize<List<Seen>>(data);
                if(rows==null||rows.Count>MaxRows)throw new InvalidDataException();
                return Filter(rows);
            }finally{CryptographicOperations.ZeroMemory(data);}
        }catch(Exception e)when(e is CryptographicException or JsonException or InvalidDataException){
            throw new IOException("Сохранённую карту не удалось открыть. Файл повреждён или зашифрован для другой учётной записи Windows.",e);
        }
    }
    public List<Seen> Load(){
        try{
            using var stream=Open();
            return Decode(ReadBytes(stream));
        }catch(Exception e)when(e is FileNotFoundException or DirectoryNotFoundException){return new();}
        catch(UnauthorizedAccessException e){throw new IOException("Не удалось прочитать карту. Проверь доступ к папке Суфлёра.",e);}
    }
    public Seen Lookup(string tag,bool verify){
        lock(gate){
            try{
                using var stream=Open();
                long written=File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks;
                long created=File.GetCreationTimeUtc(stream.SafeFileHandle).Ticks;
                bool same=index!=null&&index.Written==written&&index.Created==created&&index.Cipher.Length==stream.Length;
                if(same&&!verify)return index.Tags.GetValueOrDefault(tag);
                var cipher=ReadBytes(stream);
                if(!same||!cipher.AsSpan().SequenceEqual(index.Cipher)){
                    index=null;
                    var tags=new Dictionary<string,Seen>(StringComparer.Ordinal);
                    foreach(var row in Decode(cipher)){
                        // Unverified rows remain visible for manual replay, never for script execution.
                        if(!ChromeDemo.VerifiedPath(row))continue;
                        var key=ChromeDemo.TrailTag(row);
                        if(key!=""&&!tags.TryAdd(key,row))tags[key]=null;
                    }
                    index=new(written,created,cipher,tags);
                }
                return index.Tags.GetValueOrDefault(tag);
            }catch(Exception e)when(e is FileNotFoundException or DirectoryNotFoundException){index=null;return null;}
            catch(UnauthorizedAccessException e){index=null;throw new IOException("Нет доступа к файлу карты.",e);}
            catch(IOException){index=null;throw;}
        }
    }
    public List<Seen> Save(IEnumerable<Seen> items,CancellationToken token=default){
        ArgumentNullException.ThrowIfNull(items);
        var rows=Filter(items);
        if(rows.Count==0){lock(gate){token.ThrowIfCancellationRequested();Clear();}return rows;}
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(rows);
        byte[] cipher;
        try{
            if(data.Length>MaxBytes)throw new IOException("Карта слишком велика для сохранения.");
            cipher=ProtectedData.Protect(data,Purpose,DataProtectionScope.CurrentUser);
        }catch(CryptographicException e){
            throw new IOException("Windows не смогла зашифровать карту. Прежний файл остался без изменений.",e);
        }finally{CryptographicOperations.ZeroMemory(data);}
        if(cipher.Length>MaxBytes)throw new IOException("Карта слишком велика для сохранения.");
        // Only ciphertext ever reaches disk. Rename within the same directory
        // after the new content is durable, with no plaintext fallback or backup.
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            Directory.CreateDirectory(folder);
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                stream.Write(cipher);stream.Flush(true);
            }
            lock(gate){token.ThrowIfCancellationRequested();File.Move(temp,file,true);index=null;}
            return rows;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            throw new IOException("Не удалось сохранить карту. Проверь доступ к папке Суфлёра и свободное место на диске.",e);
        }finally{
            try{File.Delete(temp);}catch(Exception cleanup)when(cleanup is IOException or UnauthorizedAccessException){}
        }
    }
    public void Clear(){
        try{lock(gate){index=null;File.Delete(file);}}
        catch(DirectoryNotFoundException){}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            throw new IOException("Не удалось удалить сохранённую карту. Проверь права на файл chrome-map.dat.",e);
        }
    }
    public static void Check(Action<bool,string> check){
        var dir=Directory.CreateTempSubdirectory("SuflerMap-");
        try{
            var map=new LearnedMap(dir.FullName);
            var songs=new Seen("/webapp/","","Ссылка","Песни","navSongs",true,true);
            var menu=new Seen("/webapp/songs","Действия с треком","Кнопка","Поделиться песней","bad id",true,false);
            check(map.Load().Count==0,"empty map store");
            var opt=new Seen("/webapp/songs","Студия звука","Кнопка","Баланс Мягкая коррекция","",true,true);
            var combo=songs with{Kind="Поле выбора",Label="Жанр"};
            check(Filter([opt,combo,opt with{Label="Баланс 15"},opt with{State=""},opt with{Path="/webapp/"},
                combo with{Label="Личный счёт"},opt with{Label="Баланс Мягкая коррекция 124"}]).Count==2&&
                Keep(opt)&&Keep(combo)&&!Keep(songs with{Label="Баланс"}),"exact studio balance and selector, no financial captions");
            map.Save([songs]);
            map.Save([songs,songs,menu,songs with{Label="user@example.org"},songs with{Label="+7 (900) 123 45 67"},
                songs with{Label="Баланс 15"},songs with{Label="Без подписи №3"},songs with{Label="#navSongs"},
                songs with{Kind="Поле ввода"},songs with{Path="/webapp/../auth"},songs with{Path="/webapp/songs?id=1"},
                songs with{Label=new string('я',161)},songs with{State="Секретный код"}]);
            var loaded=map.Load();
            check(loaded.Count==2&&loaded.Contains(songs with{Shown=false})&&loaded.Contains(menu with{Shown=false,Id=""}),
                "current-user map round trip, validation, hidden controls and deduplication");
            var now=DateTimeOffset.UtcNow;
            var replayed=songs with{Trail="",ObservedUtc=now,ReplayedUtc=now};
            map.Save([replayed,menu with{Enabled=true,Trail="@ПЕСНИ",ReplayedUtc=now}]);
            var checkedRows=map.Load();
            check(checkedRows.Any(e=>e==replayed with{Shown=false})&&
                checkedRows.Any(e=>e.Id==""&&e.Trail==null&&e.ReplayedUtc==null),
                "replay timestamp survives, rejected identity cannot inherit route");
            var firstTag=ChromeDemo.TrailTag(replayed);
            foreach(var stale in new[]{replayed with{ObservedUtc=now.AddSeconds(1)},replayed with{Enabled=false},replayed with{ReplayedUtc=null}}){
                map.Save([stale]);
                check(map.Load().Single().Trail==""&&map.Lookup(firstTag,true)==null&&map.Lookup(firstTag,false)==null,
                    "stale or disabled trail remains a candidate, never an automatic action");
            }
            var entries=Enumerable.Range(0,1000).Select(i=>replayed with{Label="Раздел "+i}).ToList();
            map.Save(entries);
            var tag=ChromeDemo.TrailTag(entries[^1]);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            for(int n=0;n<30;n++)
                if(map.Load().SingleOrDefault(e=>ChromeDemo.TrailTag(e)==tag)?.Label!=entries[^1].Label)
                    throw new InvalidOperationException("route scan");
            long scan=clock.ElapsedMilliseconds;
            clock.Restart();
            var match=map.Lookup(tag,false);
            var initial=map.index;
            for(int n=1;n<30;n++)
                if(map.Lookup(tag,false)!=match)throw new InvalidOperationException("route index");
            long indexed=clock.ElapsedMilliseconds;
            check(match?.Label==entries[^1].Label&&map.Lookup(tag,true)==match&&ReferenceEquals(initial,map.index),
                $"route index 1000 rows x 30 lookups, old {scan} ms, indexed {indexed} ms with first load");
            var changed=replayed;
            var changedTag=ChromeDemo.TrailTag(changed);
            new LearnedMap(dir.FullName).Save([changed]);
            check(map.Lookup(tag,false)==null&&map.Lookup(changedTag,true)?.Label==songs.Label,"external map replacement");
            try{map.Save(entries,new CancellationToken(true));}catch(OperationCanceledException){}
            check(map.Lookup(changedTag,true)!=null&&Directory.GetFiles(dir.FullName).Length==1,"cancelled save keeps the previous map");
            map.Save(entries);
            check(map.Lookup(changedTag,false)==null&&map.Lookup(tag,true)!=null,"save invalidates index");
            var written=File.GetLastWriteTimeUtc(map.file);
            var tampered=File.ReadAllBytes(map.file);
            tampered[0]^=1;
            File.WriteAllBytes(map.file,tampered);
            File.SetLastWriteTimeUtc(map.file,written);
            bool refused=false;
            try{map.Lookup(tag,true);}catch(IOException){refused=true;}
            check(refused&&map.index==null,"replay refuses changed ciphertext even with identical timestamp and size");
            map.Save([changed]);
            map.Lookup(changedTag,false);
            map.Clear();
            check(map.Lookup(changedTag,false)==null&&map.index==null,"clear removes route index");
            map.Save([songs,menu]);
            var bytes=File.ReadAllBytes(map.file);
            check(bytes.AsSpan().IndexOf("navSongs"u8)<0&&Directory.GetFiles(dir.FullName).Length==1,
                "no plain map labels, temporary file or backup");
            File.WriteAllBytes(map.file,[1,2,3,4]);
            bool rejected=false;
            try{map.Load();}catch(IOException){rejected=true;}
            check(rejected&&File.Exists(map.file),"invalid encrypted map is rejected without overwriting it");
            map.Clear();map.Clear();
            check(!Directory.EnumerateFileSystemEntries(dir.FullName).Any()&&map.Load().Count==0,"map clear is idempotent");
        }finally{dir.Delete(true);}
    }
}
