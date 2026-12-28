namespace Studio;

// No raw captions, selectors, window handles, track names or query strings
// leave ChromeDemo. This object belongs to one operation, including rechecks.
internal sealed class RehearsalObservation {
    public string Before {get;set;}="";
    public string After {get;set;}="";
    public string Found {get;set;}="";
    public string Evidence {get;set;}="";
    public int Attempts {get;set;}=1;
    public bool Already {get;set;}
    public bool Recovered {get;set;}
    public bool Intervened {get;set;}
    public bool Clicked {get;set;}
    public bool Capture {get;set;}
    public byte[] Screenshot {get;set;}
}
