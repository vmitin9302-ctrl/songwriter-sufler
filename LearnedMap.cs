using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Seen=Studio.ChromeDemo.Seen;

namespace Studio;

// Explicitly invoked by the map UI only. The projects, backups and JSON export
// have no reference to this file. ProtectedData ships in Microsoft.WindowsDesktop.App.
internal sealed class LearnedMap(string folder) {
    const int MaxRows=25000,MaxBytes=20*1024*1024;
    readonly string file=Path.Combine(folder,"chrome-map.dat");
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
    static bool Keep(Seen e){
        if(e==null||e.Path is not {Length:>0 and <=128}||!Route.IsMatch(e.Path)||
           e.State is not {Length:<=96}||e.Label is not {Length:>0 and <=160}||
           e.Kind is not ("Кнопка" or "Кнопка с меню" or "Ссылка" or "Флажок" or "Переключатель" or
               "Вкладка" or "Вкладки" or "Строка меню" or "Меню" or "Пункт меню" or "Вариант" or
               "Панель инструментов" or "Ползунок" or "Раскрывающийся список"))return false;
        if(e.Path.Split('/').Any(x=>x is "auth" or "login" or "signin" or "payment" or "account" or "profile" or "chat"||
            x.Length>0&&Private(x)))return false;
        return e.Label.Any(char.IsLetterOrDigit)&&!e.Label.StartsWith('#')&&
            !e.Label.StartsWith("Без подписи",StringComparison.OrdinalIgnoreCase)&&
            !Private(e.Label)&&!Private(e.State);
    }
    // Never serialize a live UIA identity. Fields and user-entered values have
    // no representation in the persisted schema. A saved row is never "visible".
    static List<Seen> Filter(IEnumerable<Seen> items){
        var rows=new Dictionary<(string,string,string,string,string),Seen>();
        foreach(var e in items){
            if(!Keep(e))continue;
            string id=e.Id is {Length:>0 and <=64}&&Identifier.IsMatch(e.Id)&&!Private(e.Id)?e.Id:"";
            var key=(e.Path.TrimEnd('/'),e.State,e.Kind,e.Label,id);
            string trail=ChromeDemo.ValidTrail(e.Trail)?e.Trail:null;
            if(trail==null&&rows.TryGetValue(key,out var old))trail=old.Trail;
            rows[key]=new Seen(e.Path,e.State,e.Kind,e.Label,id,false,e.Enabled){Trail=trail};
            if(rows.Count>=MaxRows)break;
        }
        return rows.Values.ToList();
    }
    public List<Seen> Load(){
        try{
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(stream.Length is <1 or >MaxBytes)throw new InvalidDataException();
            byte[] cipher=new byte[(int)stream.Length];
            stream.ReadExactly(cipher);
            byte[] data=ProtectedData.Unprotect(cipher,Purpose,DataProtectionScope.CurrentUser);
            try{
                var rows=JsonSerializer.Deserialize<List<Seen>>(data);
                if(rows==null||rows.Count>MaxRows)throw new InvalidDataException();
                return Filter(rows);
            }finally{CryptographicOperations.ZeroMemory(data);}
        }catch(FileNotFoundException){return new();}
        catch(DirectoryNotFoundException){return new();}
        catch(Exception e)when(e is CryptographicException or JsonException or InvalidDataException){
            throw new IOException("Сохранённую карту не удалось открыть. Файл повреждён или зашифрован для другой учётной записи Windows.",e);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            throw new IOException("Не удалось прочитать карту. Проверь доступ к папке Суфлёра.",e);
        }
    }
    public void Save(IEnumerable<Seen> items){
        ArgumentNullException.ThrowIfNull(items);
        var rows=Filter(items);
        if(rows.Count==0){Clear();return;}
        byte[] data=JsonSerializer.SerializeToUtf8Bytes(rows);
        byte[] cipher;
        try{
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
            File.Move(temp,file,true);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            try{File.Delete(temp);}catch(Exception cleanup)when(cleanup is IOException or UnauthorizedAccessException){}
            throw new IOException("Не удалось сохранить карту. Проверь доступ к папке Суфлёра и свободное место на диске.",e);
        }
    }
    public void Clear(){
        try{File.Delete(file);}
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
            map.Save([songs]);
            map.Save([songs,songs,menu,songs with{Label="user@example.org"},songs with{Label="+7 (900) 123 45 67"},
                songs with{Label="Баланс 15"},songs with{Label="Без подписи №3"},songs with{Label="#navSongs"},
                songs with{Kind="Поле ввода"},songs with{Path="/webapp/../auth"},songs with{Path="/webapp/songs?id=1"},
                songs with{Label=new string('я',161)},songs with{State="Секретный код"}]);
            var loaded=map.Load();
            check(loaded.Count==2&&loaded.Contains(songs with{Shown=false})&&loaded.Contains(menu with{Shown=false,Id=""}),
                "current-user map round trip, validation, hidden controls and deduplication");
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
