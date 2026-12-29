namespace Studio;
static partial class ChromeDemo {
    // The account-specific releases link is optional in the winter walkthrough.
    // A missing link never authorizes a click on an adjacent control.
    public static Task<bool> OptionalReleasesMissing(Binding window,CancellationToken token)=>Inspect(()=>{
        var page=Current(window);
        if(page==null||!FocusOk(window.H)||Route(page.Url)!="home")return false;
        var rows=Scan(page,token);
        return rows.Count>0&&!HasModal(rows)&&rows.Any(x=>x.Label.StartsWith("Загрузить на площадки",StringComparison.Ordinal))&&
            !rows.Any(x=>x.Label.StartsWith("Мои релизы",StringComparison.Ordinal))&&ReadCurrent(page);
    },token);
}
