using System.IO;
using System.Text;
using System.Text.Json;

namespace Studio;

public static class StorageChecks {
    static readonly string[] BlockTexts=["Раз","Два","Три"];
    static readonly string[] ExpectedTags=["@ПЕСНИ","@ТРЕК","@ПОДЕЛИТЬСЯ","@НАВЕСТИ",""];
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
            check(store.Folder==Path.Combine(root,"Sufler543")&&p.Id==id&&p.Title==old.Title&&p.Script==script&&p.At==1&&p.Word==0&&p.Done.SequenceEqual(old.Done),"v2.1 project ID, cue and completed blocks survive migration");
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
            CheckArchives(root,check);
            CheckSideBySide(root,check);
            CheckUpgrade54(root,check,"Sufler54","5.4.0","Sufler5");
            CheckUpgrade54(root,check,"Sufler541","5.4.1","Sufler54");
            CheckUpgrade54(root,check,"Sufler542","5.4.2","Sufler541");
            CheckUpgrade(root,check);
            CheckAutosaves(root,check);
            CheckPositionRecovery(root,check);
            check(TextTools.FitsPaste(150000,5,"12345",150000)&&
                !TextTools.FitsPaste(150000,4,"12345",150000)&&
                !TextTools.FitsPaste(149996,0,"1\n2\n",150000)&&
                TextTools.FitsPaste(149994,0,"1\n2\n",150000)&&
                !TextTools.FitsPaste(1,0,"А\0Б",150000),"paste respects selection, CRLF, NUL and the 150000 character limit");
            var prefix=new string('а',144);
            check(TextTools.FitTitle(prefix+"🎙️ текст",145)==prefix&&
                TextTools.FitTitle(prefix+"е\u0301 текст",145)==prefix&&
                TextTools.FitTitle(prefix+"🎙️ текст",147)==prefix+"🎙️",
                "duplicate and generated titles keep complete Unicode text elements");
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

    static void CheckArchives(string root,Action<bool,string> check){
        string files=Directory.CreateDirectory(Path.Combine(root,"exports")).FullName;
        bool refused=false;
        try{ProjectArchive.Prepare([]);}catch(InvalidDataException){refused=true;}
        check(refused,"never write an empty archive");
        var originalTitle=new string('Т',144)+"🎙️";
        var clones=Enumerable.Range(0,10000).Select(_=>new Project{Title=originalTitle}).ToList();
        var stem=new string('Т',144);
        ProjectArchive.ResolveTitles([new Project{Title=originalTitle.ToLowerInvariant()},new Project{Title=stem+" · 3"}],clones);
        check(clones[0].Title==stem+" · 2"&&clones[1].Title==stem+" · 4"&&clones[^1].Title==stem+" · 10002"&&
              clones.Select(p=>p.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count()==10000,
              "10000 same-name imports keep unique numbers across existing suffixes and Unicode boundaries");
        var projects=Enumerable.Range(1,501).Select(i=>new Project{Title="Тест "+i,Script="Первый текст.\nВторая строка.",At=1,Word=1,Done=[0]}).ToList();
        string path=Path.Combine(files,"test.zip");
        var parts=ProjectArchive.Prepare(projects);
        ProjectArchive.Save(path,parts,projects);
        var restored=ProjectArchive.Load(path);
        check(parts.Count==2&&restored.Count==501&&restored.Zip(projects,(a,b)=>a.Id!=b.Id&&a.Title==b.Title&&a.Script==b.Script&&a.At==1&&a.Word==1&&a.Done.SequenceEqual([0])).All(b=>b),
            "501 projects in one verified ZIP, stable order and independent copies");
        string single=Path.Combine(files,"test.json");
        File.WriteAllBytes(single,parts[0]);
        check(ProjectArchive.Load(single).Count==500,"each exported part restores independently");
        var saved=projects[0];var raw=JsonSerializer.Serialize(new{Projects=projects},Library.Json);
        File.WriteAllText(single,raw,new UTF8Encoding(false));
        check(ProjectArchive.Load(single).Count==501,"old unsplit archive above 500 projects");
        refused=false;
        try{ProjectArchive.Save(single,[parts[0]],projects);}catch(InvalidDataException){refused=true;}
        check(refused&&File.ReadAllText(single)==raw&&Directory.GetFiles(files,"*.tmp").Length==0,"incomplete backup cannot overwrite a good archive");
        string plain=JsonSerializer.Serialize(new{Projects=new[]{saved}},Library.Json);
        foreach(var enc in new Encoding[]{new UTF8Encoding(false),Encoding.UTF8,Encoding.Unicode,Encoding.BigEndianUnicode,Encoding.UTF32,new UTF32Encoding(true,true)}){
            File.WriteAllText(single,plain,enc);
            check(ProjectArchive.Load(single).Single().Script==saved.Script,"archive accepts Unicode "+enc.WebName);
        }
        foreach(bool bom in new[]{false,true}){
            byte[] damaged=[..(bom?Encoding.UTF8.GetPreamble():Array.Empty<byte>()),..Encoding.UTF8.GetBytes(plain)];
            damaged[Array.IndexOf(damaged,(byte)0xd0)]=0xff;
            File.WriteAllBytes(single,damaged);refused=false;
            try{ProjectArchive.Load(single);}catch(InvalidDataException){refused=true;}
            check(refused&&File.ReadAllBytes(single).SequenceEqual(damaged),"invalid UTF-8 archive refused without changes, BOM "+bom);
        }
        saved.At=-1;saved.Word=int.MaxValue;saved.Done=[0,0,1,45,-2];
        var normalized=Library.Import(JsonSerializer.Serialize(new{Projects=new[]{saved}},Library.Json)).Single();
        check(normalized.At==0&&normalized.Word==0&&normalized.Done.SequenceEqual([0]),"invalid cursor and completed blocks normalized on import");
        var d=new TextTools.Diagnostics();
        var lines=TextTools.Parse("Открою песни.\r**@ПЕСНИ**\rНа главную.\r@ГЛАВНАЯЯ",d);
        check(d.Invalid==1&&d.FirstLine==4&&lines.Count==2&&lines[0].Action=="@ПЕСНИ"&&lines[1].Action=="","unknown command after bold tag and CR-only newlines");
        var many=TextTools.Parse("```text\nРаз\n@ПЕСНИ\n```\n```\nДва\n```\nТри");
        check(many.Select(c=>c.Text).SequenceEqual(BlockTexts)&&many[0].Action=="@ПЕСНИ","multiple GPT blocks plus closing words retained");
        var repeat=new TextTools.Diagnostics();
        TextTools.Parse("Раз\n@ПЕСНИ\n@ГЛАВНАЯ\n## ЭКРАН\nДальше\n@АРТИСТ",repeat);
        check(repeat.Invalid==2&&repeat.FirstLine==3,"repeated and screen tags counted separately");
    }

    static void CheckSideBySide(string root,Action<bool,string> check){
        var test=Path.Combine(root,"side-by-side");
        var old=Directory.CreateDirectory(Path.Combine(test,"Sufler5")).FullName;
        var p=new Project{Title="Зима",Script="Раз два три.\nЧетыре пять шесть."};
        var src=new Library{Projects=[p],Font=64,PresenterQuietMs=1250,Device="Старый микрофон"};
        var files=new Dictionary<string,byte[]>{
            ["projects.json"]=JsonSerializer.SerializeToUtf8Bytes(src,Library.Json),
            ["projects.json.bak"]=JsonSerializer.SerializeToUtf8Bytes(new Library(),Library.Json),
            ["quick.json"]=JsonSerializer.SerializeToUtf8Bytes(new Project{Script="Короткий текст"},Library.Json),
            ["unsaved.json"]=JsonSerializer.SerializeToUtf8Bytes(new Project{Script="Черновик"},Library.Json),
            ["chrome-map.dat"]=[6,8,15]
        };
        foreach(var f in files)File.WriteAllBytes(Path.Combine(old,f.Key),f.Value);
        var store=new LibraryStore(test);
        var db=store.Load();
        var item=db.Projects.Single();
        check(store.Folder==Path.Combine(test,"Sufler543")&&store.SnapshotFolder==Path.Combine(store.Folder,"Backup-5.3")&&
              db.Font==64&&db.PresenterQuietMs==1250&&db.Device==src.Device&&item.Id==p.Id&&store.LoadQuick()=="Короткий текст"&&store.LoadDraft()?.Script=="Черновик"&&
              files.All(pair=>File.ReadAllBytes(Path.Combine(store.Folder,pair.Key)).SequenceEqual(pair.Value)),
              "5.3 migration preserves library, drafts, settings and map byte for byte");
        Task pending=Task.CompletedTask;
        for(int i=0;i<99;i++){
            item.At=1;item.Word=i%3;pending=store.SaveProgress(item,72);
        }
        pending.GetAwaiter().GetResult();
        var recovered=new LibraryStore(test).Load();
        check(recovered.Projects.Single().At==1&&recovered.Projects.Single().Word==2&&recovered.Font==72&&
           File.ReadAllBytes(store.FilePath).SequenceEqual(files["projects.json"])&&new FileInfo(Path.Combine(store.Folder,"progress.json")).Length<512,
            "last confirmed cursor recovered without rewriting library");
        var cursor=Path.Combine(store.Folder,"progress.json");
        File.Copy(cursor,cursor+".bak",true);
        File.Delete(cursor);
        var restoredCursor=new LibraryStore(test).Load();
        check(restoredCursor.Projects.Single().Word==2&&restoredCursor.Font==72,
            "missing primary cursor restores the correct backup revision");
        item.At=0;item.Word=1;
        var writing=store.SaveProgress(item,74);
        item.Word=2;
        store.Save(db);
        check(writing.IsCompleted&&store.Load().Projects.Single().Word==2&&!File.Exists(Path.Combine(store.Folder,"progress.json")),
            "final full save drains pending cursor and wins");
        db.Projects.Clear();store.Save(db);store.ClearDraft();
        check(new LibraryStore(test).Load().Projects.Count==0&&files.All(pair=>
            File.ReadAllBytes(Path.Combine(old,pair.Key)).SequenceEqual(pair.Value)&&
            File.ReadAllBytes(Path.Combine(store.SnapshotFolder,pair.Key)).SequenceEqual(pair.Value)),
            "5.3 profile and protected snapshot isolated from 5.4 changes");
        var marker=Path.Combine(root,"marker-only");
        Directory.CreateDirectory(Path.Combine(marker,"Sufler4"));
        File.WriteAllText(Path.Combine(marker,"Sufler4",".initialized"),"Sufler4");
        Directory.CreateDirectory(Path.Combine(marker,"Sufler3"));
        File.WriteAllBytes(Path.Combine(marker,"Sufler3","projects.json"),files["projects.json"]);
        var migrated=new LibraryStore(marker);
        check(migrated.Load().Projects.Single().Id==p.Id&&migrated.Notice.Contains("профиле"),"marker alone does not hide an existing library");
    }

    static void CheckUpgrade54(string root,Action<bool,string> check,string oldFolder,string version,string olderFolder){
        string test=Path.Combine(root,"upgrade-"+version);
        string origin=Directory.CreateDirectory(Path.Combine(test,oldFolder)).FullName;
        string earlier=Directory.CreateDirectory(Path.Combine(test,olderFolder)).FullName;
        File.WriteAllText(Path.Combine(earlier,"projects.json"),"{bad");
        var p=new Project{Title="Старый обзор",Script="Первая реплика.\nВторая реплика."};
        var db=new Library{Projects=[p],DeviceId="test-device",PresenterQuietMs=950,Font=45};
        byte[] Json(object obj)=>JsonSerializer.SerializeToUtf8Bytes(obj,Library.Json);
        var files=new Dictionary<string,byte[]>{
            ["projects.json"]=Json(db),
            ["projects.json.bak"]=Json(new Library{Font=63}),
            ["unsaved.json"]=Json(new Project{Script="Текущий черновик"}),
            ["unsaved.json.bak"]=Json(new Project{Script="Предыдущий черновик"}),
            ["quick.json"]=Json(new Project{Script="Текущий текст"}),
            ["quick.json.bak"]=Json(new Project{Script="Предыдущий текст"}),
            ["chrome-map.dat"]=[11,8,15],
            ["progress.json"]=Json(new{p.Id,Revision=p.Changed,At=1,Word=1,Font=57}),
            ["progress.json.bak"]=Json(new{p.Id,Revision=p.Changed,At=0,Word=1,Font=58})
        };
        foreach(var f in files)File.WriteAllBytes(Path.Combine(origin,f.Key),f.Value);
        var store=new LibraryStore(test);
        var migrated=store.Load();
        var current=migrated.Projects.Single();
        check(store.Folder==Path.Combine(test,"Sufler543")&&store.SnapshotFolder==Path.Combine(store.Folder,"Backup-"+version)&&
            current.Id==p.Id&&current.At==1&&current.Word==1&&migrated.Font==57&&migrated.DeviceId==db.DeviceId&&
            store.LoadDraft()?.Script=="Текущий черновик"&&store.LoadQuick()=="Текущий текст"&&
            files.All(f=>File.ReadAllBytes(Path.Combine(store.Folder,f.Key)).SequenceEqual(f.Value)),
            version+" precedes "+olderFolder+" and restores cursor, drafts, settings, encrypted map and backups");
        File.Delete(Path.Combine(store.Folder,"progress.json"));
        var restart=new LibraryStore(test).Load();
        check(restart.Projects.Single().At==0&&restart.Projects.Single().Word==1&&restart.Font==58,
            "migrated "+version+" cursor backup usable on restart");
        current.Title="Версия 5.4.3";store.Save(migrated);
        store.ClearDraft();store.SaveQuick("");
        check(new LibraryStore(test).Load().Projects.Single().Title==current.Title&&store.LoadDraft()==null&&store.LoadQuick()==""&&
            files.All(f=>File.ReadAllBytes(Path.Combine(origin,f.Key)).SequenceEqual(f.Value)&&
                File.ReadAllBytes(Path.Combine(store.SnapshotFolder,f.Key)).SequenceEqual(f.Value)&&
                File.GetAttributes(Path.Combine(store.SnapshotFolder,f.Key)).HasFlag(FileAttributes.ReadOnly)),
            "5.4.3 restarts never overwrite the old profile or protected "+version+" snapshot");
        string interrupted=Path.Combine(root,"interrupted-"+version);
        var next=new LibraryStore(interrupted);
        string partial=Directory.CreateDirectory(Path.Combine(next.Folder,"Backup-"+version)).FullName;
        File.WriteAllBytes(Path.Combine(partial,"projects.json"),files["projects.json"]);
        var previous=Directory.CreateDirectory(Path.Combine(interrupted,oldFolder)).FullName;
        foreach(var f in files)File.WriteAllBytes(Path.Combine(previous,f.Key),f.Value);
        foreach(var name in files.Keys.Where(n=>n.StartsWith("progress.",StringComparison.Ordinal)))
            File.SetLastWriteTimeUtc(Path.Combine(previous,name),DateTime.UtcNow.AddHours(-1));
        var resumed=next.Load();
        check(resumed.Font==45&&resumed.Projects.Single().At==0&&next.LoadQuick()=="Текущий текст"&&
            File.ReadAllBytes(Path.Combine(next.Folder,"chrome-map.dat")).SequenceEqual(files["chrome-map.dat"]),
            "resume interrupted "+version+" snapshot without replaying obsolete progress");
        string orphan=Path.Combine(root,"orphan-"+version);
        var old=Directory.CreateDirectory(Path.Combine(orphan,olderFolder)).FullName;
        var empty=Directory.CreateDirectory(Path.Combine(orphan,oldFolder)).FullName;
        File.WriteAllBytes(Path.Combine(old,"projects.json"),files["projects.json"]);
        File.WriteAllBytes(Path.Combine(empty,"progress.json"),files["progress.json"]);
        check(new LibraryStore(orphan).Load().Projects.Single().Id==p.Id,"orphan "+version+" cursor does not hide earlier library");
    }

    static void CheckPositionRecovery(string root,Action<bool,string> check){
        foreach(string fault in new[]{"empty","missing","negative","no-id","damaged-library","absent-library","stale"}){
            string test=Path.Combine(root,"resume-"+fault);
            var store=new LibraryStore(test);
            var db=store.Load();
            var p=new Project{Title="Проба",Script="Начало.\nОткрываю раздел песен.\nВозвращаюсь на главную."};
            db.Projects.Add(p);store.Save(db);
            db.Font=68;store.Save(db);
            p.At=p.Word=1;store.SaveProgress(p,60).GetAwaiter().GetResult();
            p.At=p.Word=2;store.SaveProgress(p,62).GetAwaiter().GetResult();
            string path=Path.Combine(store.Folder,"progress.json");
            foreach(string file in new[]{store.FilePath,store.FilePath+".bak"})
                File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddHours(-3));
            foreach(string file in new[]{path,path+".bak"})
                File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddHours(-1));
            int expected=1;
            switch(fault){
                case "damaged-library":File.WriteAllText(store.FilePath,"{");expected=2;break;
                case "absent-library":File.Delete(store.FilePath);expected=2;break;
                case "stale":
                    File.WriteAllText(path,JsonSerializer.Serialize(new{p.Id,Revision=p.Changed.AddMinutes(-1),At=1,Word=1,Font=60}));
                    expected=0;break;
                default:
                    File.WriteAllText(path,fault switch{
                        "missing"=>JsonSerializer.Serialize(new{p.Id,Revision=p.Changed,At=2,Font=62}),
                        "negative"=>JsonSerializer.Serialize(new{p.Id,Revision=p.Changed,At=-1,Word=0,Font=62}),
                        "no-id"=>JsonSerializer.Serialize(new{Revision=p.Changed,At=2,Word=2,Font=62}),
                        _=>"{}"
                    });break;
            }
            var restored=new LibraryStore(test).Load();
            var result=restored.Projects.Single();
            check(result.Id==p.Id&&result.At==expected&&result.Word==expected&&restored.Font==(expected==0?68:58+2*expected),
                "resume after storage fault "+fault);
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
        check(four.Count==5&&four.Select(c=>c.Action).SequenceEqual(ExpectedTags),"only supported cues attach, normalized, blank lines ignored");
        var invalid=TextTools.Parse("@ПЕСНИ\nОдин\n@ПОКАЗАТЬ\n@ТРЕК\nДва\n> Вдох\n@ТРЕК\nТри\n## ГОЛОС | Новая глава\n@НАВЕСТИ\nЧетыре\n@ТРЕК файл\n## ЭКРАН | Показ\nПять\n@ПОДЕЛИТЬСЯ");
        check(invalid.Count==5&&invalid.All(c=>c.Action=="")&&invalid[2].Hint=="Вдох"&&invalid[^1].Screen,"unknown, dangling, parameterized, screen and interrupted tags never run or become speech");
        var repeated=TextTools.Parse("Раз\n@ТРЕК\n@ПЕСНИ\n@ТРЕК\nДва");
        check(repeated.Count==2&&repeated[0].Action=="@ТРЕК"&&repeated[1].Action=="","one action slot per spoken line");
        var split=TextTools.Parse(string.Join(" ",Enumerable.Repeat("слово",27))+"\n@ТРЕК");
        check(split.Count==2&&split[0].Action==""&&split[1].Action=="@ТРЕК"&&TextTools.Title("@ТРЕК\n  @ЛИШНЕЕ\nТекст")=="Текст","command follows the last chunk, never becomes the title");
        var d=new TextTools.Diagnostics();
        var manual=TextTools.Parse("\ufeff##\u00a0🎬 **ЭКРАН** | [обязательно] Выбор\r\nОткрой файл.\r\n@ПЕСНИ\r\n## ГОЛОС\r\nДомой.\r\n`@ГЛАВНАЯ`",d);
        check(d.Invalid==1&&d.FirstLine==3&&manual.Count==2&&manual[0].Screen&&manual[0].Action==""&&
            !manual[1].Screen&&manual[1].Action=="@ГЛАВНАЯ","decorated manual heading, BOM and standalone code span");
        d=new();
        TextTools.Parse("## ЭКРАН | Выбор\n> Нужен файл\n## ГОЛОС\nДальше.",d);
        check(d.Invalid==1&&d.FirstLine==1,"empty manual scene cannot silently disappear");
        d=new();
        var misplaced=TextTools.Parse("Раз.\n- `@ПЕСНИ`\n@ТРЕК\nЗдесь @ПЕСНИ.\n@ГЛАВНАЯ",d);
        check(d.Invalid==4&&d.FirstLine==2&&misplaced.All(c=>c.Action=="")&&misplaced[^1].Text=="Здесь @ПЕСНИ.",
            "ambiguous Markdown never triggers a command and preserves reading text");
        d=new();
        var address=TextTools.Parse("Адрес hello@example.ru\nПишите @moderator\n@ГЛАВНАЯ",d);
        check(d.Invalid==0&&address.Count==2&&address[1].Action=="@ГЛАВНАЯ","ordinary contact text remains spoken");
        var sentence=string.Join(" ",Enumerable.Range(1,53).Select(i=>"слово"+i));
        var balanced=TextTools.Parse("> Вдох\n> Смотри в камеру\n"+sentence+"\n@ПЕСНИ");
        check(balanced.Count==3&&balanced[0].Hint=="Вдох Смотри в камеру"&&balanced[1].Hint==""&&
            MatchRu.Words(balanced[^1].Text).Length==5&&balanced[^1].Action=="@ПЕСНИ"&&
            string.Join(" ",balanced.Select(c=>c.Text))==sentence,"long tagged line preserves text and has a complete final phrase");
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
