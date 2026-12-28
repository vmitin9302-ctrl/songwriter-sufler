using System.IO;
using System.Text;
using System.Text.Json;

namespace Studio;

public static class StorageChecks {
    // Real writes, replacements and corruption tests, confined to a disposable profile.
    public static void Run(Action<bool,string> check){
        var root=Directory.CreateTempSubdirectory("Sufler5-").FullName;
        try{
            string legacy=Path.Combine(root,"Sufler");
            Directory.CreateDirectory(legacy);
            string script=TextTools.Example;
            var id=Guid.NewGuid();
            var old=new {Id=id,Title="Первый обзор",Script=script,At=1,Done=new[]{2}};
            var data=new {Projects=new[]{old},Font=66,Mark=2,Fade=0,Device="USB",Tips=false,Next=false,Room=false,Pronunciation="вк = вэ ка"};
            var files=new Dictionary<string,string>{
                ["projects.json"]=JsonSerializer.Serialize(data,Library.Json),
                ["projects.json.bak"]=JsonSerializer.Serialize(new {Projects=new[]{old with {Title="Раньше"}}},Library.Json),
                ["unsaved.json"]=JsonSerializer.Serialize(new {Title="Черновик",Script="Вторая версия"},Library.Json)
            };
            foreach(var entry in files)File.WriteAllText(Path.Combine(legacy,entry.Key),entry.Value,Encoding.UTF8);
            var bytes=files.Keys.ToDictionary(name=>name,name=>File.ReadAllBytes(Path.Combine(legacy,name)));
            var store=new LibraryStore(root);
            var db=store.Load();
            var p=db.Projects.Single();
            check(store.Folder==Path.Combine(root,"Sufler5")&&p.Id==id&&p.Title==old.Title&&p.Script==script&&p.At==1&&p.Word==0&&p.Done.SequenceEqual(old.Done),"v2.1 project ID, cue and completed blocks survive migration");
            check(db.Font==66&&db.Fade==0&&db.Mark==2&&!db.Next&&!db.Room&&!db.Tips&&db.Device=="USB"&&db.Pronunciation==data.Pronunciation,"v2.1 audio, text, pronunciation settings");
            check(store.LoadDraft()?.Script=="Вторая версия"&&File.ReadAllBytes(store.FilePath+".bak").SequenceEqual(bytes["projects.json.bak"]),"v2.1 draft and previous revision");
            check(bytes.All(pair=>{
                string path=Path.Combine(store.SnapshotFolder,pair.Key);
                return File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)&&File.ReadAllBytes(path).SequenceEqual(pair.Value);
            }),"protected exact backup of legacy data");
            var parsed=TextTools.Parse("## КАМЕРА | Блок\n> Вдох\n"+string.Join(" ",Enumerable.Repeat("слово",27))+"\n## ЭКРАН | Действие\nОткрой меню.");
            check(parsed.Count==3&&parsed[0].Hint=="Вдох"&&parsed[1].Hint==""&&parsed[1].Block==1&&parsed[2].Screen&&parsed[2].Block==2,"same cue numbers, unspoken breathing notes");
            check(store.SnapshotFolder==Path.Combine(store.Folder,"Backup-2.1"),"legacy profile has its own snapshot");
            CheckTags(check);
            CheckUpgrade(root,check);
            CheckAutosaves(root,check);
            p.Word=3;store.Save(db);
            var copy=store.Load().Projects.Single();
            check(copy.At==1&&copy.Word==3&&Library.Import(JsonSerializer.Serialize(db)).Single().Word==3,"word offset in saved and exported projects");
            p.Word=5;store.Save(db);
            File.WriteAllText(store.FilePath,"{}");
            var recovered=store.Load();
            check(recovered.Projects.Single().Word==3&&Directory.GetFiles(store.Folder,"projects.json.damaged-*").Length==1,"recover from malformed primary and retain damaged file");
            File.Delete(store.FilePath);
            check(store.Load().Projects.Single().Word==3&&File.Exists(store.FilePath),"restore missing primary without consuming backup");
            store.SaveDraft(new Project{Script="Третья версия"});
            File.WriteAllText(store.DraftPath,"{");
            check(store.LoadDraft()?.Script=="Вторая версия","recover interrupted draft");
            store.SaveQuick("Раз");store.SaveQuick("Два");
            check(store.LoadQuick()=="Два"&&store.LoadDraft()?.Script=="Вторая версия","separate quick and editor drafts");
            File.WriteAllText(Path.Combine(store.Folder,"quick.json"),"{");
            check(store.LoadQuick()=="Раз","quick recovery");
            store.SaveQuick("");
            check(store.LoadQuick()=="","quick start can be cleared");
            store.ClearDraft();
            recovered.Projects.Clear();store.Save(recovered);
            var reopened=new LibraryStore(root);
            check(reopened.Load().Projects.Count==0&&reopened.LoadDraft()==null&&reopened.Notice=="","do not resurrect deleted scripts or drafts on next start");
            check(Directory.GetFiles(legacy).Length==files.Count&&bytes.All(pair=>File.ReadAllBytes(Path.Combine(legacy,pair.Key)).SequenceEqual(pair.Value)),"v2.1 files unchanged by v5 saves and recovery");
            File.WriteAllText(store.FilePath,"{");File.WriteAllText(store.FilePath+".bak","null");
            bool stopped=false;
            try{store.Load();}catch(InvalidDataException){stopped=true;}
            check(stopped&&File.ReadAllText(store.FilePath)=="{"&&File.ReadAllText(store.FilePath+".bak")=="null","never replace damaged library with empty data");
            var backupRoot=Path.Combine(root,"без основного файла");
            var oldFolder=Path.Combine(backupRoot,"Sufler");
            Directory.CreateDirectory(oldFolder);
            File.Copy(Path.Combine(legacy,"projects.json.bak"),Path.Combine(oldFolder,"projects.json.bak"));
            File.WriteAllText(Path.Combine(oldFolder,"unsaved.json"),"{}");
            var backupOnly=new LibraryStore(backupRoot);
            check(backupOnly.Load().Projects.Single().Title=="Раньше"&&File.Exists(backupOnly.FilePath)&&!File.Exists(Path.Combine(oldFolder,"projects.json")),"restore legacy backup only inside v5");
            check(backupOnly.LoadDraft()==null&&Directory.GetFiles(backupOnly.Folder,"unsaved.json.damaged-*").Length==1&&File.ReadAllText(Path.Combine(oldFolder,"unsaved.json"))=="{}","retain unreadable draft separately");
            backupOnly.SaveDraft(new Project{Script="Можно начать заново"});
            check(backupOnly.LoadDraft()?.Script=="Можно начать заново","resume draft autosaving after recovery");
            var freshRoot=Path.Combine(root,"fresh");
            var fresh=new LibraryStore(freshRoot);
            check(fresh.Load().Projects.Count==0&&fresh.LoadDraft()==null,"fresh profile");
            Directory.CreateDirectory(Path.Combine(freshRoot,"Sufler"));
            File.Copy(Path.Combine(legacy,"projects.json"),Path.Combine(freshRoot,"Sufler","projects.json"));
            check(new LibraryStore(freshRoot).Load().Projects.Count==0,"migration only on first use");
        }finally{
            foreach(string f in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories))File.SetAttributes(f,FileAttributes.Normal);
            Directory.Delete(root,true);
        }
    }

    static void CheckAutosaves(string root,Action<bool,string> check){
        var store=new LibraryStore(Path.Combine(root,"autosaves"));
        var library=store.Load();
        var project=new Project{Title="Один",Script="Первый текст"};
        library.Projects.Add(project);store.Save(library);
        project.Script="Второй текст";store.Save(library);
        var previous=File.ReadAllBytes(store.FilePath+".bak");
        store.Save(library);
        check(File.ReadAllBytes(store.FilePath+".bak").SequenceEqual(previous),
            "closing without changes keeps the previous distinct project revision");

        store.SaveQuick("Первая строка");store.SaveQuick("Вторая строка");
        string quick=Path.Combine(store.Folder,"quick.json");
        var first=File.ReadAllBytes(quick+".bak");
        store.SaveQuick("Вторая строка");
        check(File.ReadAllBytes(quick+".bak").SequenceEqual(first),
            "identical quick text keeps its previous revision");

        foreach(bool bom in new[]{false,true}){
            store.SaveDraft(new Project{Script="Резерв"});
            store.SaveDraft(new Project{Script="Живой черновик"});
            byte[] broken=[..(bom?Encoding.UTF8.GetPreamble():Array.Empty<byte>()),
                ..Encoding.UTF8.GetBytes("{\"Script\":\""),0xff,..Encoding.UTF8.GetBytes("\"}")];
            File.WriteAllBytes(store.DraftPath,broken);
            check(store.LoadDraft()?.Script=="Резерв"&&Directory.GetFiles(store.Folder,"unsaved.json.damaged-*")
                .Any(p=>File.ReadAllBytes(p).SequenceEqual(broken)),"invalid UTF-8 in script recovers intact draft, BOM "+bom);
        }
        File.WriteAllText(quick,"{");
        File.WriteAllText(quick+".bak","{}");
        var empty=store.LoadQuick();
        store.SaveQuick("Новая строка");
        store.SaveQuick("");
        var retained=Directory.GetFiles(store.Folder,"quick.json*.damaged-*").Select(s=>File.ReadAllText(s)).ToArray();
        check(empty==""&&store.Notice.Contains("Быстрый старт")&&retained.Length==2&&retained.Contains("{")&&retained.Contains("{}"),
            "invalid quick draft and backup survive subsequent autosave and clearing");
        foreach(var enc in new Encoding[]{Encoding.Unicode,Encoding.BigEndianUnicode,Encoding.UTF32,new UTF32Encoding(true,true)}){
            File.WriteAllText(quick,JsonSerializer.Serialize(new Project{Script="Текст 🎤"},Library.Json),enc);
            check(store.LoadQuick()=="Текст 🎤","legacy BOM detection "+enc.WebName);
        }
        project.Script=new string('я',10000)+"А";store.Save(library);
        project.Script=new string('я',10000)+"Б";store.Save(library);
        check(store.Load().Projects.Single().Script==project.Script,
            "changed suffix saved after identical leading chunks");
    }

    static void CheckTags(Action<bool,string> check){
        var four=TextTools.Parse("## ГОЛОС | Проба\nРаз\n\n@песни\nДва\n@ТРЕК\nТри\n@Поделиться\nЧетыре\n@НАВЕСТИ\nПять");
        check(four.Count==5&&four.Select(c=>c.Action).SequenceEqual(new[]{"@ПЕСНИ","@ТРЕК","@ПОДЕЛИТЬСЯ","@НАВЕСТИ",""}),"only supported cues attach, normalized, blank lines ignored");
        var invalid=TextTools.Parse("@ПЕСНИ\nОдин\n@ПОКАЗАТЬ\n@ТРЕК\nДва\n> Вдох\n@ТРЕК\nТри\n## ГОЛОС | Новая глава\n@НАВЕСТИ\nЧетыре\n@ТРЕК файл\n## ЭКРАН | Показ\nПять\n@ПОДЕЛИТЬСЯ");
        check(invalid.Count==5&&invalid.All(c=>c.Action=="")&&invalid[2].Hint=="Вдох"&&invalid[^1].Screen,"unknown, dangling, parameterized, screen and interrupted tags never run or become speech");
        var repeated=TextTools.Parse("Раз\n@ТРЕК\n@ПЕСНИ\n@ТРЕК\nДва");
        check(repeated.Count==2&&repeated[0].Action=="@ТРЕК"&&repeated[1].Action=="","one action slot per spoken line");
        var split=TextTools.Parse(string.Join(" ",Enumerable.Repeat("слово",27))+"\n@ТРЕК");
        check(split.Count==2&&split[0].Action==""&&split[1].Action=="@ТРЕК"&&TextTools.Title("@ТРЕК\n  @ЛИШНЕЕ\nТекст")=="Текст","command follows the last chunk, never becomes the title");
    }

    static void CheckUpgrade(string root,Action<bool,string> check){
        string profile=Path.Combine(root,"обновление");
        string src=Path.Combine(profile,"Sufler3");
        Directory.CreateDirectory(src);
        Directory.CreateDirectory(Path.Combine(profile,"Sufler"));
        File.Copy(Path.Combine(root,"Sufler","projects.json"),Path.Combine(profile,"Sufler","projects.json"));
        var p=new Project{Title="Проект",Script=TextTools.Example,At=1,Word=3,Done=new(){2}};
        var db=new Library{Projects=new(){p},Font=61,Room=false};
        var data=new Dictionary<string,object>{
            ["projects.json"]=db,["projects.json.bak"]=new Library(),
            ["quick.json"]=new Project{Script="Быстрый"},["quick.json.bak"]=new Project{Script="Прежний быстрый"},
            ["unsaved.json"]=new Project{Script="Текст"},["unsaved.json.bak"]=new Project{Script="Прежний текст"}
        };
        var originals=data.ToDictionary(e=>e.Key,e=>JsonSerializer.SerializeToUtf8Bytes(e.Value,Library.Json));
        foreach(var entry in originals)File.WriteAllBytes(Path.Combine(src,entry.Key),entry.Value);
        var store=new LibraryStore(profile);
        var copy=store.Load();
        var item=copy.Projects.Single();
        check(store.SnapshotFolder==Path.Combine(store.Folder,"Backup-3.0")&&item.Id==p.Id&&item.At==1&&item.Word==3&&item.Done.Single()==2&&copy.Font==61&&!copy.Room,"v3 precedes v2, retaining settings, project ID and cursor");
        check(store.LoadQuick()=="Быстрый"&&store.LoadDraft()?.Script=="Текст"&&originals.All(e=>File.ReadAllBytes(Path.Combine(store.Folder,e.Key)).SequenceEqual(e.Value)),"all six v3 data files migrated byte-for-byte");
        File.WriteAllText(Path.Combine(store.Folder,"quick.json"),"{}");
        File.Delete(store.DraftPath);
        check(store.LoadQuick()=="Прежний быстрый"&&store.LoadDraft()?.Script=="Прежний текст","restore migrated quick and editor backups in v5");
        store.Save(new Library());store.SaveQuick("");store.ClearDraft();
        var next=new LibraryStore(profile);
        check(next.Load().Projects.Count==0&&next.LoadDraft()==null&&next.LoadQuick()==""&&next.Notice=="","v3 profile copied only on first launch");
        check(originals.All(e=>{
            string file=Path.Combine(store.SnapshotFolder,e.Key);
            return File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)&&File.ReadAllBytes(file).SequenceEqual(e.Value)
                &&File.ReadAllBytes(Path.Combine(src,e.Key)).SequenceEqual(e.Value);
        }),"protected v3 snapshot and source stay unchanged");
        string migration=Path.Combine(root,"from-431");
        string old=Path.Combine(migration,"Sufler4");
        Directory.CreateDirectory(old);
        Directory.CreateDirectory(Path.Combine(migration,"Sufler3"));
        File.WriteAllText(Path.Combine(migration,"Sufler3","projects.json"),"{bad");
        foreach(var entry in originals)File.WriteAllBytes(Path.Combine(old,entry.Key),entry.Value);
        File.WriteAllBytes(Path.Combine(old,"chrome-map.dat"),new byte[]{21,17,5});
        var five=new LibraryStore(migration);
        var fresh=five.Load();
        check(fresh.Projects.Single().Id==p.Id&&fresh.Neural&&fresh.Protect&&five.LoadQuick()=="Быстрый"&&
            File.ReadAllBytes(Path.Combine(five.Folder,"chrome-map.dat")).SequenceEqual(new byte[]{21,17,5}),"4.3.1 projects, encrypted map, drafts and defaults in 5");
        fresh.Projects.Clear();five.Save(fresh);five.ClearDraft();
        check(new LibraryStore(migration).Load().Projects.Count==0&&originals.All(e=>File.ReadAllBytes(Path.Combine(old,e.Key)).SequenceEqual(e.Value)
           &&File.ReadAllBytes(Path.Combine(five.SnapshotFolder,e.Key)).SequenceEqual(e.Value)),"independent 4.3.1 and 5 profiles and snapshot");
        string empty=Path.Combine(root,"empty-v3");
        Directory.CreateDirectory(Path.Combine(empty,"Sufler3"));
        Directory.CreateDirectory(Path.Combine(empty,"Sufler"));
        File.Copy(Path.Combine(root,"Sufler","projects.json"),Path.Combine(empty,"Sufler","projects.json"));
        check(new LibraryStore(empty).Load().Projects.Single().Title=="Первый обзор","empty v3 directory does not hide v2 data");
    }
}
