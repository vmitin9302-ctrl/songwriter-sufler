using System;

namespace Studio;

static partial class ChromeDemo {
    // Читаем именно классы кнопки. Похожие названия у карточек, вложенных
    // пунктов меню и переключателей параметров не дают права на нажатие.
    static string ReviewedPanel(string path,string kind,string label,string id,string css){
        if(string.IsNullOrEmpty(label)||css==null||id==null)return "";
        // cartoon.html:1769. Нативный summary без id, класс more у родителя.
        if(path=="/webapp/cartoon"&&id==""&&css==""&&kind is "Кнопка" or "Раскрывающийся список"&&
            label is "3. Что прозвучит в мультике" or "3. Что прозвучит в мультике ⌄")return "toggle";
        if(kind!="Кнопка")return "";

        // aichat.js:868,950,2484. Только меню в уже открытом помощнике.
        // Не открываем сам чат, профиль, историю или элементы этого меню.
        if(id=="swc-menu-btn"&&css=="swc-head-btn"&&label=="Меню"&&path is
            "/webapp/" or "/webapp" or "/webapp/songs" or "/webapp/artist" or "/webapp/photo" or
            "/webapp/voice-clone" or "/webapp/animate-drawing" or "/webapp/create" or
            "/webapp/media" or "/webapp/photo-styles" or "/webapp/split" or "/webapp/trim" or
            "/webapp/video-cover" or "/webapp/video-hub" or "/webapp/video")return "toggle";

        switch(path){
            case "/webapp/songs":
                // songs.html:2723,3619. Открывается меню, ни один режим не выбран.
                return (id,css,label)==("createFab","create-fab","Создать")?"toggle":"";
            case "/webapp/create":
                // create.html:5157,5561,7881. Панели меняют видимость, а не
                // выбранную тему, язык или жанр. У двух кнопок меняется подпись.
                if(id=="moreChip"&&css is "chip more" or "more chip"&&label is "Ещё +" or "Свернуть")return "toggle";
                if(id=="genreAllToggle"&&css is "btn-secondary" or "btn-secondary genre-dim"&&
                    label is "Показать все жанры" or "Скрыть все жанры")return "toggle";
                return (id,css,label)==("","lang-btn","Выбрать язык")?"toggle":"";
            case "/webapp/video":
                // video.html:2430,3055–3092. Только раскрытие списка моделей.
                // Выбор model-opt, отдельная модалка подсказки и отправка исключены.
                return id=="modelTrigger"&&css=="model-trigger"&&label is
                    "MiniMax H3 2K Лучшая 2 💎/сек · 4–15 сек" or "Seedance 2 Fast 2 💎/сек · 4–15 сек" or
                    "Grok video 1 💎/сек · 6–15 сек" or "VEO 3.1 8 💎 за ролик · 8 сек"?"toggle":"";
            case "/webapp/media":
                // media.html:2330–2345,2888,3631. Локальные представления уже
                // загруженной галереи. Сохраняют поисковый запрос и содержимое.
                if(css!="chip"&&!ReviewedSelected(css))return "";
                return (id,label) switch {
                    ("","Все" or "Фото" or "Видео" or "Поющее фото" or "Оживление" or
                        "Шаблоны" or "Караоке" or "Видеообложка") or
                    ("chipCards","Открытки с песней") or ("chipSticker","Стикеры") or
                    ("chipGif","Анимированные открытки") or ("chipNeuro","Нейроаватар") or
                    ("chipStory","Сторис") or ("chipNewyear","Новый год") or
                    ("chipSubtitles","Субтитры")=>"tab:media",
                    _=>""
                };
            default:return "";
        }
    }

    static bool ReviewedSelected(string css)=>css is "chip on" or "on chip";

    static void CheckPanels(Action<bool,string> check){
        const string button="Кнопка";
        string Panel(string route,string label,string id,string css,string kind=button)=>
            ReviewedPanel("/webapp/"+route,kind,label,id,css);
        check(Panel("media","Все","","chip on")=="tab:media"&&Panel("media","Фото","","chip")=="tab:media"&&
            Panel("media","Сторис","chipStory","chip")=="tab:media"&&
            ReviewedSelected("chip on")&&ReviewedSelected("on chip")&&!ReviewedSelected("chip only")&&
            !ReviewedSelected("chip")&&!ReviewedSelected("chip on danger"),"media tabs and selected state");
        check(Panel("media","Сторис","","chip")==""&&Panel("media","Фото","chipStory","chip")==""&&
            Panel("media","Фото","","tile")==""&&Panel("media","Все","","chip danger")==""&&
            Panel("media","Все","","chip","Ссылка")==""&&Panel("media?filter=cards","Все","","chip")==""&&
            Panel("media/other","Все","","chip")==""&&Panel("create","Все","","chip")=="","panel identity and route");
        check(Panel("songs","Создать","createFab","create-fab")=="toggle"&&
            Panel("songs","Создать песню","","create-menu-row","Пункт меню")==""&&
            Panel("songs","Создать","","btn-primary")==""&&Panel("songs","Минуса","chipInstr","chip")=="",
            "song menu only, no creation or search reset");
        check(Panel("create","Ещё +","moreChip","chip more")=="toggle"&&
            Panel("create","Свернуть","moreChip","chip more")=="toggle"&&
            Panel("create","Показать все жанры","genreAllToggle","btn-secondary")=="toggle"&&
            Panel("create","Скрыть все жанры","genreAllToggle","btn-secondary genre-dim")=="toggle"&&
            Panel("create","Выбрать язык","","lang-btn")=="toggle"&&
            Panel("create","Русский","","lang-opt")==""&&Panel("create","Поп","","mchip gchip")==""&&
            Panel("create","Дополнительные настройки","fineToggle","fine-toggle")=="","disclosure without preference changes");
        check(Panel("cartoon","3. Что прозвучит в мультике","","","Раскрывающийся список")=="toggle"&&
            Panel("cartoon","3. Что прозвучит в мультике","","segb")==""&&
            Panel("video","Grok video 1 💎/сек · 6–15 сек","modelTrigger","model-trigger")=="toggle"&&
            Panel("video","Grok video 1 💎/сек · 6–15 сек","","model-opt")==""&&
            Panel("video","Создать видео","modelTrigger","model-trigger")==""&&
            Panel("animate-drawing","Посмотреть пример","exampleToggle","ex-toggle")=="","summary and model menu without media or selection");
        check(Panel("","Меню","swc-menu-btn","swc-head-btn")=="toggle"&&
            Panel("unknown","Меню","swc-menu-btn","swc-head-btn")==""&&Panel("","Очистить чат","swc-clear-btn","")==""&&
            Panel("artist","Профиль","apProfileToggle","ap-sec-head")==""&&
            Panel("voice-clone","Записать","vcMicSource","vc-mic")==""&&
            Panel("share-editor","Предпросмотр страницы","edPreview","")=="","no profile, recording, saving or chat actions");
    }
}
