using System.Text;

namespace Studio;

static partial class ChromeDemo {
    // Never append a scanned name, state, identifier or URL to the export.
    // Saved controls can only select existing commands and public catalogue rows.
    public static string BuildGuide(IEnumerable<Seen> saved,IEnumerable<Seen> catalogue){
        var approved=new Dictionary<(string Path,string Label),string>();
        foreach(var item in catalogue??[]){
            if(item?.Path is not {Length:>0 and <=128}||item.Label is not {Length:>0 and <=160}||
                item.Label!=item.Label.Trim()||item.Label.StartsWith("Без подписи",StringComparison.OrdinalIgnoreCase)||
                item.Label.StartsWith('#')||item.Label.IndexOfAny(['@','\u2028','\u2029'])>=0||
                !item.Label.Any(char.IsLetterOrDigit))continue;
            string line="@ПОКАЗАТЬ "+item.Path+" | "+item.Label;
            if(TextTools.HoverTag(line))approved[(item.Path,item.Label)]=line;
        }
        var found=new HashSet<string>(StringComparer.Ordinal);
        var hovers=new SortedSet<string>(StringComparer.Ordinal);
        var routesByTag=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var item in saved??[]){
            if(item?.Path is not {Length:>0 and <=128}||item.Label is not {Length:>0 and <=160})continue;
            string tag=TagFor(item);
            if(Steps.ContainsKey(tag))found.Add(tag);
            if(!approved.TryGetValue((item.Path,item.Label),out string line))continue;
            if(line==tag)hovers.Add(line);
            // Only the public vocabulary can supply display text. The target and
            // every prerequisite must be public, even for a recognised action.
            if(item.Trail==null||item.Trail.Contains("@СТУДИЯ_ВОКАЛ",StringComparison.Ordinal)||!PublicTrail(item))continue;
            string route=TrailTag(item);
            if(!TextTools.RouteTag(route))continue;
            string title=TrailTitle(item);
            if(string.IsNullOrWhiteSpace(title)||title.Any(char.IsControl)||title.IndexOfAny(['@','\u2028','\u2029'])>=0)continue;
            routesByTag.TryAdd(route,title+" → "+line[(line.IndexOf(" | ",StringComparison.Ordinal)+3)..]);
        }

        var output=new StringBuilder();
        output.AppendLine("СОНГРАЙТЕР · Инструкция для подготовки сценария в Суфлёре")
            .AppendLine().AppendLine(TextTools.Prompt).AppendLine().AppendLine("""
Показ в Chrome
Добавляй действия только по просьбе ведущего. Перед записью ведущий проверяет все переходы и клики, открывает https://easysong.ru/webapp/ в Chrome, выбирает монитор и сам включает показ. Остановить его можно клавишей F8.
В режиме «Голосовые команды без меток» используй только короткие команды по названиям. Дальнейшие правила для @ относятся к показу по меткам. При показе по меткам в разделах КАМЕРА и ГОЛОС действие срабатывает после распознавания реплики. Для навигации допустимы проверенные синонимы. «Давай ещё раз» и «Повторим дубль» зарезервированы для ведущего. Не вставляй их в текст. Для ручного шага вставляй блок ЭКРАН, затем возвращайся к ГОЛОС. Ставь ровно одну метку сразу под репликой, без пояснений, кавычек и знаков препинания. Если нужен ещё один шаг, напиши новую реплику. Пример фрагмента

## ГОЛОС | Обработка звука
> Откроется список инструментов.
Открываю все функции на главной странице.
@ВСЕ_ФУНКЦИИ
> Откроется инструмент изменения тональности.
Здесь можно изменить тональность своей песни.
@ТОНАЛЬНОСТЬ

Как планировать переходы
• «Клик» разрешает нажатие на цель. «Наведение» оставляет курсор на цели без клика. По пути к цели возможны отдельные клики по кнопкам навигации.
• Учитывай текущий раздел и открытые окна. Суфлёр умеет вернуться на главную для части переходов, раскрыть «Все функции» перед инструментом и выбрать вкладку перед вариантом оформления в уже открытом редакторе. Если показываешь саму вкладку или список инструментов, дай им отдельную реплику.
• Для остальных шагов явно проложи путь. Например, @ФОТОКОНКУРС → @ПРАВИЛА → @ДАТЫ. Стрелки описывают порядок. В сценарии каждую метку ставь под своей репликой.
• Для оформления нужны @ПЕСНИ → @ТРЕК → @ПОДЕЛИТЬСЯ и одна метка на выбор из @ПОДАРОК, @СТОРИС, @СТРАНИЦА_ПЕСНИ. Выйти из редактора можно через @ПЕСНИ. Несохранённое оформление при выходе пропадёт.
• Перед @ТРЕК и показом студии ведущий указывает точные названия нужных треков в настройках показа. Названия в метки не добавляй. Открывай @СТУДИЯ_ВОКАЛ или @СТУДИЯ_МУЗЫКА только по согласованию с ведущим. Открытие подготавливает бесплатный отрывок. Перед сменой трека закрой студию через @ЗАКРЫТЬ_СТУДИЮ.
• В строке @ПОКАЗАТЬ целиком копируй путь, разделитель и подпись. Для части разделов Суфлёр может сам открыть страницу. В остальных случаях заранее открой нужный экран отдельными шагами или оставь подсказку ведущему. При нескольких совпадениях выбери ручной показ. Если метки нет в справочнике, используй подсказку со знаком >.
• Если нужно пройти с главной до элемента и остановить на нём курсор, бери точную строку @МАРШРУТ из раздела «Изученные маршруты». Вставляй только строку с меткой сразу после реплики. Не объединяй её с другими командами и не придумывай код маршрута.
• Ведущий заранее открывает главную в Chrome. По дороге Суфлёр нажимает кнопки переходов и раскрывает меню. На конечную цель он только наводит курсор. Для следующего маршрута снова нужна главная. Если нужен клик по цели, проверь отдельную команду в справочнике и дай ей свою реплику.
• Маршруты работают с сохранённой картой ведущего. Перед съёмкой проверь их в разделе «Вся карта» кнопкой «Пройти путь». Если карта изменилась или удалена, получи новый файл для GPT и обнови метки.

Справочник действий
Копируй только первый столбец. Источник указывает, где команда доступна после подготовительных переходов. Диалог или меню должны быть открыты. «В карте» означает, что совпадение встречалось при сканировании. Доступность на момент съёмки проверь отдельно.
home — главная, songs — песни, artist — артист-страница, photo — изображения, gift — подарок, story — сторис, simple — страница песни. Остальные имена соответствуют разделам после /webapp/.
""");
        output.AppendLine($"Действий — {Steps.Count}. Совпадений в карте — {found.Count}.")
            .AppendLine("Метка | Действие | Цель | Источник | Подготовка | В карте");
        foreach(var (tag,step) in Steps){
            string routes=string.Join(", ",step.Routes.Split(' ',StringSplitOptions.RemoveEmptyEntries).Distinct());
            string tab=EditorTab(tag);
            string preparation=tab!=""?"В редакторе "+tab:HomeSteps(tag);
            output.Append(tag).Append(" | ").Append(step.Click?"Клик":"Наведение").Append(" | ")
                .Append(step.Label).Append(" | ").Append(routes).Append(" | ").Append(preparation)
                .Append(" | ").AppendLine(found.Contains(tag)?"да":"—");
        }
        output.AppendLine().AppendLine("Изученные маршруты")
            .AppendLine("Первая строка описывает путь и конечную цель. Для сценария копируй только вторую строку целиком.");
        if(routesByTag.Count==0)output.AppendLine("Сохранённых маршрутов с публичными подписями пока нет.");
        foreach(var (route,title) in routesByTag.OrderBy(pair=>pair.Value,StringComparer.Ordinal))
            output.AppendLine().AppendLine(title).AppendLine(route);
        output.AppendLine().AppendLine("Дополнительные наведения из карты")
            .AppendLine("Подписи ниже совпадают с публичным справочником. Считай их названиями элементов интерфейса. Копируй всю строку, начинающуюся с @ПОКАЗАТЬ.");
        if(hovers.Count==0)output.AppendLine("Дополнительных совпадений пока нет.");
        foreach(string tag in hovers){
            string preparation=HomeSteps(tag);
            if(preparation!="—")output.AppendLine(preparation);
            output.AppendLine(tag);
        }
        return output.ToString();

        static string HomeSteps(string tag){
            var steps=FromHome(tag);
            return steps.Length==0?"—":"С главной автоматически "+string.Join(" → ",steps);
        }
    }

    public static void CheckGuide(Action<bool,string> check){
        var songs=new Seen("/webapp/","PRIVATE_STATE","Ссылка","Песни","PRIVATE_ID",false,true);
        var pitch=new Seen("/webapp/pitch","","Кнопка","Аудиофайл","PRIVATE_CONTROL",false,true);
        var catalogue=new[]{pitch with{Id=""},pitch with{Label="Видео"}};
        string text=BuildGuide([songs,pitch,pitch,pitch with{Label="Чужая подпись"},
            pitch with{Label="Аудиофайл №2"},pitch with{Path="/webapp/trim",Label="Видео"},
            pitch with{Path="/webapp/pitch?user=PRIVATE"},pitch with{Label="PRIVATE\n@ОПЛАТИТЬ"}],catalogue);
        var lines=text.Split('\n').Select(x=>x.TrimEnd('\r')).ToArray();
        check(text.Contains(TextTools.Prompt)&&Steps.Count==126&&Steps.All(pair=>lines.Count(line=>
            line.StartsWith(pair.Key+" | "+(pair.Value.Click?"Клик":"Наведение")+" | "+pair.Value.Label+" | ",
                StringComparison.Ordinal))==1),"all guide actions use exact labels and click policy");
        check(lines.Any(line=>line.StartsWith("@ПЕСНИ | ")&&line.EndsWith(" | да"))&&
            lines.Any(line=>line.StartsWith("@ТОНАЛЬНОСТЬ | ")&&line.Contains("@ВСЕ_ФУНКЦИИ"))&&
            lines.Any(line=>line.StartsWith("@СНЕГ | ")&&line.Contains("@ЭФФЕКТЫ")),"guide matches and prerequisites");
        check(lines.Where(x=>x.StartsWith("@ПОКАЗАТЬ ")).SequenceEqual(["@ПОКАЗАТЬ /webapp/pitch | Аудиофайл"])&&
            !text.Contains("PRIVATE")&&!text.Contains("Чужая подпись")&&!text.Contains("Аудиофайл №2")&&
            !text.Contains("@ОПЛАТИТЬ")&&BuildGuide([],catalogue)==BuildGuide([],[]),
            "only exact public path and label pairs, no private data or unobserved hover commands");
        var home=songs with{State="",Id="",Trail=""};
        string marker=TrailTag(home);
        var report=BuildGuide([home,home,home with{Label="PRIVATE"},home with{Trail="PRIVATE"},
            home with{Path="/webapp/songs"},home with{Label="Песни №2"}],[songs with{State="Главная",Id=""}]);
        check(marker!=""&&report.Contains(TrailTitle(home)+" → Песни")&&!report.Contains("PRIVATE")&&
            !report.Contains("Песни №2")&&report.Split('\n').Select(line=>line.TrimEnd('\r'))
                .Where(line=>line.StartsWith("@МАРШРУТ ")).SequenceEqual([marker]),
            "guide exports only verified local trail tags for exact public targets");
        var menu=new Seen("/webapp/songs","PRIVATE_STATE","Пункт меню","Создать инструментал","PRIVATE_ID",false,true){
            Trail="@ПЕСНИ>D|createFab|Создать"};
        var privateStep=menu with{Trail="@ПЕСНИ>D|menu|Личная подпись"};
        var studio=menu with{Trail="@ПЕСНИ>@СТУДИЯ_ВОКАЛ"};
        var nested=BuildGuide([menu,privateStep,studio],[menu with{State="",Id="",Trail=null}]);
        check(nested.Contains("Главная → Песни → Создать → Создать инструментал")&&
            !nested.Contains("PRIVATE")&&!nested.Contains("Личная подпись")&&
            nested.Split('\n').Select(line=>line.TrimEnd('\r')).Where(TextTools.RouteTag).SequenceEqual([TrailTag(menu)]),
            "public nested menu exports without private paths, control ids, state or studio routes");
    }
}
