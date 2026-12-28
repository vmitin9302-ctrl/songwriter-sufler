using System.IO;
using System.Text;
using System.Text.Json;

namespace Studio;

public static class StorageChecks {
    // Real writes, replacements and corruption tests, confined to a disposable profile.
    public static void Run(Action<bool,string> check){
        var root=Directory.CreateTempSubdirectory("Sufler3-").FullName;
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
            check(store.Folder==Path.Combine(root,"Sufler3")&&p.Id==id&&p.Title==old.Title&&p.Script==script&&p.At==1&&p.Word==0&&p.Done.SequenceEqual(old.Done),"v2.1 project ID, cue and completed blocks survive migration");
            check(db.Font==66&&db.Fade==0&&db.Mark==2&&!db.Next&&!db.Room&&!db.Tips&&db.Device=="USB"&&db.Pronunciation==data.Pronunciation,"v2.1 audio, text, pronunciation settings");
            check(store.LoadDraft()?.Script=="Вторая версия"&&File.ReadAllBytes(store.FilePath+".bak").SequenceEqual(bytes["projects.json.bak"]),"v2.1 draft and previous revision");
            check(bytes.All(pair=>{
                string path=Path.Combine(store.SnapshotFolder,pair.Key);
                return File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)&&File.ReadAllBytes(path).SequenceEqual(pair.Value);
            }),"protected exact backup of legacy data");
            var parsed=TextTools.Parse("## КАМЕРА | Блок\n> Вдох\n"+string.Join(" ",Enumerable.Repeat("слово",27))+"\n## ЭКРАН | Действие\nОткрой меню.");
            check(parsed.Count==3&&parsed[0].Hint=="Вдох"&&parsed[1].Hint==""&&parsed[1].Block==1&&parsed[2].Screen&&parsed[2].Block==2,"same cue numbers, unspoken breathing notes");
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
            check(Directory.GetFiles(legacy).Length==files.Count&&bytes.All(pair=>File.ReadAllBytes(Path.Combine(legacy,pair.Key)).SequenceEqual(pair.Value)),"v2.1 files unchanged by v3 saves and recovery");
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
            check(backupOnly.Load().Projects.Single().Title=="Раньше"&&File.Exists(backupOnly.FilePath)&&!File.Exists(Path.Combine(oldFolder,"projects.json")),"restore legacy backup only inside v3");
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
}
