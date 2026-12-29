using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace Studio;
static partial class ChromeDemo {
    sealed record PublicRoute(string marker,string[] steps,string target,string path,DateTimeOffset? checkedUtc);
    sealed record PublicItem(string path,string section,string label,string role,string[] actions,
        bool available,DateTimeOffset? observedUtc,string route,string status);
    sealed record Snapshot(HashSet<string> Tags,SortedSet<string> Hovers,List<PublicRoute> Routes,List<PublicItem> Items,int Pending);
    internal static bool VerifiedPath(Seen item)=>item is {Enabled:true,Trail:not null,ReplayedUtc:{ } proof}&&
        (!item.ObservedUtc.HasValue||item.ObservedUtc.Value<=proof);
    static Snapshot PublicSnapshot(IEnumerable<Seen> saved,IEnumerable<Seen> catalogue){
        var approved=new Dictionary<(string,string),List<Seen>>();
        static string Key(string path)=>path=="/webapp"?"/webapp/":path;
        foreach(var c in catalogue??[]){
            if(c?.Path is not {Length:>0 and <=128}||c.Label is not {Length:>0 and <=160}||
                c.Label!=c.Label.Trim()||c.Label.StartsWith("Без подписи",StringComparison.OrdinalIgnoreCase)||
                c.Label.StartsWith('#')||c.Label.IndexOfAny(['@','\u2028','\u2029'])>=0||
                !c.Label.Any(char.IsLetterOrDigit)||!TextTools.HoverTag("@ПОКАЗАТЬ "+c.Path+" | "+c.Label))continue;
            var pair=(Key(c.Path),c.Label);
            if(!approved.TryGetValue(pair,out var options))approved.Add(pair,options=new());
            options.Add(c);
        }
        var found=new HashSet<string>(StringComparer.Ordinal);
        var hovers=new SortedSet<string>(StringComparer.Ordinal);
        var routes=new Dictionary<string,PublicRoute>();
        var pending=new HashSet<string>();
        var items=new List<PublicItem>();
        var rows=(saved??[]).Where(i=>i?.Path is {Length:>0 and <=128}&&i.Label is {Length:>0 and <=160}).Distinct().ToArray();
        var counts=rows.CountBy(r=>(Key(r.Path),r.Label)).ToDictionary();
        foreach(var item in rows){
            var tags=MatchingTags(item).Distinct().ToArray();
            found.UnionWith(tags);
            if(!approved.TryGetValue((Key(item.Path),item.Label),out var options))continue;
            var role=options.Where(o=>o.Kind==item.Kind).ToList();
            if(role.Count==0&&item.Kind=="Пункт меню")role=options.Where(o=>o.Kind=="Кнопка").ToList();
            if(role.Count==0)continue;
            if(role.Count>1){
                var section=item.State.Split(" · ")[0];
                role=role.Where(o=>o.State==section).ToList();
            }
            if(role.Count!=1)continue;
            var c=role.Single();
            // A tuple in the public directory, never text from the active window.
            string path=Key(c.Path),label=c.Label,line="@ПОКАЗАТЬ "+path+" | "+label;
            bool duplicate=counts[(path,label)]>1;
            if(tags.Length==0&&item.Enabled&&!duplicate&&TagFor(item).StartsWith("@ПОКАЗАТЬ ",StringComparison.Ordinal))hovers.Add(line);
            string marker=null,status=!item.Enabled?"Недоступно":duplicate?"Требуется контекст":"Найдено";
            if(item.Enabled&&PublicTrail(item)){
                string key=TrailTag(item),title=TrailTitle(item);
                if(TextTools.RouteTag(key)&&!string.IsNullOrWhiteSpace(title)&&!title.Any(char.IsControl)&&
                    title.IndexOfAny(['@','\u2028','\u2029'])<0){
                    if(VerifiedPath(item)){
                        marker=key;
                        routes.TryAdd(key,new(key,title.Split(" → "),label,path,item.ReplayedUtc));
                        status="Путь проверен";
                    }else{pending.Add(key);status="Ожидает «Пройти путь»";}
                }
            }
            // Do not expose scanner states, arbitrary ids, speaker/track names, form values,
            // URL parameters, current slider positions, or account-dependent range bounds.
            items.Add(new(path,c.State,label,item.Kind=="Пункт меню"?"Пункт меню":c.Kind,tags,item.Enabled,item.ObservedUtc,marker,status));
        }
        return new(found,hovers,routes.Values.OrderBy(e=>e.marker,StringComparer.Ordinal).ToList(),items,pending.Count);
    }
    static readonly JsonSerializerOptions MapJson=new(){WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public static string WriteGuide(string filename,IEnumerable<Seen> saved,IEnumerable<Seen> catalogue){
        var snap=PublicSnapshot(saved,catalogue);
        var dir=Path.GetDirectoryName(Path.GetFullPath(filename));
        var target=Path.Combine(dir,"Songwriter-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N",System.Globalization.CultureInfo.InvariantCulture)[..5]);
        var temp=Path.Combine(dir,"."+Guid.NewGuid().ToString("N")+".tmp");
        var txt=new UTF8Encoding(true,true);
        Directory.CreateDirectory(temp);
        bool moved=false;
        try{
            var guide=BuildGuide(saved,catalogue);
            void Put(string name,string data)=>File.WriteAllText(Path.Combine(temp,name),data,txt);
            Put("Songwriter-GPT.txt",guide);
            var actions=Steps.Select(p=>new{tag=p.Key,label=p.Value.Label,click=p.Value.Click,observed=snap.Tags.Contains(p.Key),
                routes=p.Value.Routes.Split(' ').Distinct(),prerequisites=FromHome(p.Key),tab=EditorTab(p.Key),
                selector=p.Value.Match,spoken=SpokenCatalog("*",true,true).Where(v=>v.Tag==p.Key).Select(v=>v.Name).Distinct()});
            Put("Songwriter-UI-Map.json",JsonSerializer.Serialize(new{schema=3,format="sufler-local-public",source="Chrome UI Automation",items=snap.Items,actions},MapJson));
            Put("Songwriter-Routes.json",JsonSerializer.Serialize(new{schema=3,format="sufler-local-routes",source="Пройти путь",routes=snap.Routes},MapJson));
            Put("Songwriter-Verification.md","# Проверка в Chrome\n\n"+
                $"В выгрузке {snap.Items.Select(x=>x.path).Distinct().Count()} страниц и {snap.Items.Count} публичных наблюдений. "+
                $"Совпало меток — {snap.Tags.Count} из {Steps.Count}. Подтверждено повторным проходом — {snap.Routes.Count}. "+
                $"Ожидают проверки — {snap.Pending}.\n\n"+
                "Учитываются только допустимые публичные подписи. Отметка о совпадении не подтверждает клик. "+
                "Путь проверен после «Пройти путь» с остановкой на цели. После обновления сайта повтори проверку. Даты указаны в UTC. "+
                "Названия треков, введённые данные, личные маршруты и настройки не включены.\n\n"+
                "## Метки без совпадения\n\n"+string.Join("\n",Steps.Keys.Where(k=>!snap.Tags.Contains(k)).Select(t=>"- "+t))+"\n");
            Directory.Move(temp,target);
            moved=true;
            AtomicExport.WriteText(filename,guide);
            return target;
        }catch{
            try{Directory.Delete(moved?target:temp,true);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
            throw;
        }
    }
    static void CheckPublicPackage(Action<bool,string> check,Seen alias,Seen songs){
        var dir=Directory.CreateTempSubdirectory("sufler-guide-");
        try{
            bool failed=false;
            try{WriteGuide(dir.FullName,[],[]);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){failed=true;}
            check(failed&&Directory.Exists(dir.FullName),"export refuses to replace an existing directory");
            var later=alias with{ObservedUtc=alias.ReplayedUtc.Value.AddSeconds(1)};
            check(!VerifiedPath(later)&&!VerifiedPath(alias with{Enabled=false})&&VerifiedPath(alias)&&
                !BuildGuide([later],[songs]).Contains(TrailTag(alias)),"another observation needs a fresh route check");
            var target=WriteGuide(Path.Combine(dir.FullName,"Songwriter-GPT.txt"),
                [alias,alias with{Label="PRIVATE_USER"},alias with{Path="/webapp?PRIVATE"}],
                [songs with{State="Главная",Id=""}]);
            using var map=JsonDocument.Parse(File.ReadAllText(Path.Combine(target,"Songwriter-UI-Map.json")));
            using var routes=JsonDocument.Parse(File.ReadAllText(Path.Combine(target,"Songwriter-Routes.json")));
            check(map.RootElement.GetProperty("items").GetArrayLength()==1&&
                map.RootElement.GetProperty("actions").GetArrayLength()==126&&
                routes.RootElement.GetProperty("routes").GetArrayLength()==1&&
                Directory.GetFiles(target).All(f=>!File.ReadAllText(f).Contains("PRIVATE")),
                "public package includes confirmed route without private labels or identity");
        }finally{dir.Delete(true);}
    }
}
