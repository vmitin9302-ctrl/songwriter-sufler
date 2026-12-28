namespace Studio;

static partial class ChromeDemo {
    // These are navigation tiles in the public home page. No arbitrary URLs,
    // text-derived commands, account changes or generation buttons are added.
    static void AddRoutes(Dictionary<string,Step> all){
        void Tile(string tag,string label,string subtitle,string destination,string id=""){
            // Chrome may join text from two adjacent inline spans without a space.
            string[] titles=destination=="motion-control"?[label,"Видео шаблоны"]:[label];
            var names=titles.SelectMany(t=>new[]{t,t+" "+subtitle,t+subtitle}).ToList();
            if(destination=="photo?sticker=1")
                names.AddRange(names.ToArray().SelectMany(t=>new[]{"Новое "+t,"Новое"+t}));
            // A generic «Чарты» is a navigation link. Only the reviewed subtitle identifies the weekly tile.
            if(tag=="ЧАРТЫ_НЕДЕЛИ")names.Remove(label);
            all.Add("@"+tag,new Step(tag=="ЧАРТЫ_НЕДЕЛИ"?label+" · "+subtitle:label,"home",new Rule(names.ToArray(),Css:"act",Id:id),
                true,"goto:/webapp/"+destination));
        }
        void Link(string tag,string label,string destination){
            all.Add("@"+tag,new Step(label,"home",new Rule([label],"link"),true,"goto:/webapp/"+destination));
        }
        Link("МЕДИА","Медиа","media");
        Link("ЧАРТЫ","Чарты","charts");
        Link("ТАРИФЫ","Тарифы","pricing");
        Link("ЗАРАБОТАТЬ","Заработать","earn");
        Tile("СОЗДАТЬ_ПЕСНЮ","Создать песню","Нажмите, чтобы создать песню","create","createSongBtn");
        Tile("СОЗДАТЬ_КАВЕР","Создать кавер","Дайте песням новое звучание","create?mode=cover");
        Tile("СТИХИ","Создать стихи","Сгенерировать текст","create?mode=poems");
        Tile("ОБРЕЗАТЬ_ПЕСНЮ","Обрезать песню","Вырезать фрагмент","trim");
        Tile("УБРАТЬ_ВОКАЛ","Убрать вокал","Сделать минус","split?tool=vocal");
        Tile("ТОНАЛЬНОСТЬ","Изменить тональность","Выше или ниже на 1–5 полутонов","pitch");
        Tile("КАРАОКЕ","Караоке-видео","Текст с подсветкой","video-cover?tool=karaoke");
        Tile("ВИДЕООБЛОЖКА","Видеообложка","Картинка + аудио","video-cover?tool=cover");
        Tile("СТЕМЫ","Разделить на стемы","Вокал, бас, барабаны","split?tool=stems");
        Tile("ИЗОБРАЖЕНИЯ","Создать/изменить изображения","Лучшая нейросеть для работы с фото и картинками","photo");
        Tile("НОВОГОДНЯЯ_ОТКРЫТКА","Новогодняя открытка","Ваше фото на праздничной открытке","postcards?holiday=newyear","newyearPcTile");
        Tile("СТИКЕР","Создать стикер","Мультяшный стикер из вашего фото или по описанию","photo?sticker=1","stickerTile");
        Tile("ОТКРЫТКА_GIF","Анимированная открытка (gif)","Опишите — нейросеть нарисует живую открытку","gif","gifTile");
        Tile("ОТКРЫТКА_УЧИТЕЛЮ","Открытка учителю","Фото учителя на праздничной открытке","postcards?holiday=teacher","teacherPcTile");
        Tile("ОТКРЫТКА_ПАПЕ","Открытка папе","Фото папы на праздничной открытке","postcards?holiday=father","fatherPcTile");
        Tile("ОТКРЫТКА_БАБУШКЕ_И_ДЕДУШКЕ","Открытка бабушке и дедушке","Их фото на праздничной открытке","postcards?holiday=grandparents","grandPcTile");
        Tile("ОТКРЫТКА_ХЭЛЛОУИН","Открытка на Хэллоуин","Ваше фото в жутко-праздничном образе","postcards?holiday=halloween","halloweenPcTile");
        Tile("ГЕНЕРАЦИЯ_ВИДЕО","Генерация видео","Создавайте видео с ИИ","video");
        Tile("ВИДЕО_ДЕДА_МОРОЗА","Видео от Деда Мороза","Поздравит по имени","greeting","morozVideoTile");
        Tile("МУЛЬТИК","Мультик про ребёнка","Ваш ребёнок — герой сказки","cartoon","cartoonTile");
        Tile("ВИДЕОШАБЛОНЫ","Видеошаблоны","Вирусные танцы и мемы с вами","motion-control");
        Tile("ОЖИВИТЬ_ФОТО","Оживить фото","Оживите вашу фотографию","live-photo");
        Tile("НЕЙРОАВАТАР","Нейроаватар","Ваше видео скажет любой текст","neuroavatar","naTile");
        Tile("ПОЮЩЕЕ_ФОТО","Поющее фото","Фото споёт вашу песню","singing-photo");
        Tile("ОЖИВИТЬ_РИСУНОК","Оживить рисунок","Детский рисунок станет мультиком","animate-drawing");
        Tile("СУБТИТРЫ","Субтитры на видео","Распознаём речь и накладываем текст","subtitles");
        Tile("ОЗВУЧИТЬ_ТЕКСТ","Озвучить текст","Прочитаем ваш текст живым голосом","voice");
        Tile("МОИ_ТЕКСТЫ","Мои тексты","Библиотека ваших текстов","texts");
        Tile("ЧАРТЫ_НЕДЕЛИ","Чарты","Лучшие треки недели","charts");

    }

    // Keep one source of truth for registration and verification. Preserve
    // query keys and values exactly, even if another tile uses the same path.
    static bool SameOriginRoute(Uri url)=>url is {IsAbsoluteUri:true,Scheme:"https",Host:"easysong.ru",IsDefaultPort:true,
        UserInfo:"",Fragment:""}&&url.OriginalString=="https://easysong.ru"+url.PathAndQuery;
    static bool KnownRoute(Uri url)=>SameOriginRoute(url)&&
        Steps.Values.Any(step=>step.Result=="goto:"+url.PathAndQuery);
    static bool ReachedRoute(Uri url,string result)=>KnownRoute(url)&&result=="goto:"+url.PathAndQuery;
    static bool NavLinkMatches(string name,Uri url){
        if(!SameOriginRoute(url)||url.Query!="")return false;
        if(name=="Главная")return url.AbsolutePath is "/webapp" or "/webapp/";
        if(name=="Песни")return SongsPage(url.AbsolutePath);
        return Steps.Values.Any(step=>step.Match.Kind=="link"&&step.Label==name&&step.Result=="goto:"+url.PathAndQuery);
    }
}
