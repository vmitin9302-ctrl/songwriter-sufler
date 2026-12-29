using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Threading;
namespace Studio;

sealed partial class AppWindow {
    static readonly Brush Ahead=Paint("#a6abb8"), Later=Paint("#8790a2"), ReadInk=Paint("#d2b587");
    readonly Dictionary<int,WrapPanel> rows=new();
    readonly TranslateTransform track=new();
    Canvas viewport;
    StackPanel sheet;
    FrameworkElement controlBar,infoBar;
    TextBlock stageStatus;
    bool placing;
    double anchor=double.NaN,compensate;
    int paintedLine=-1;
    double DisplaySize=>Math.Max(24,Math.Min(db.Font,Math.Min(Math.Max(340,viewport.ActualWidth)/8,
        Math.Max(160,viewport.ActualHeight)/4.9)));
    FrameworkElement CreateViewport(){
        rows.Clear();anchor=double.NaN;paintedLine=-1;compensate=0;
        track.BeginAnimation(TranslateTransform.YProperty,null);
        track.Y=0;
        sheet=new StackPanel{RenderTransform=track};
        viewport=new Canvas{ClipToBounds=true,Background=Ink};
        viewport.Children.Add(sheet);
        viewport.SizeChanged+=(sender,_)=>{if(sender==viewport)Reflow();};
        return viewport;
    }
    void Reflow(){
        if(viewport.ActualWidth<=0||viewport.ActualHeight<=0)return;
        double width=Math.Min(viewport.ActualWidth-8,DisplaySize*21);
        sheet.Width=Math.Max(1,width);
        Canvas.SetLeft(sheet,Math.Max(0,(viewport.ActualWidth-width)/2));
        sheet.LayoutTransform=mirror?new ScaleTransform(-1,1):Transform.Identity;
        foreach(var row in rows.Values)
            foreach(TextBlock w in row.Children)SetType(w);
        anchor=double.NaN;compensate=0;
        ScrollToWord();
    }
    void SetType(TextBlock w){
        double font=DisplaySize;
        w.FontSize=font;
        w.MaxWidth=Math.Max(1,double.IsNaN(sheet.Width)?1100:sheet.Width-20);
        w.Margin=new Thickness(0,0,font*.245,font*.20);
    }
    WrapPanel MakeRow(int n){
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,0,0,6)};
        int i=0;
        foreach(string token in MatchRu.Words(cues[n].Text)){
            var w=T(token,DisplaySize,Paper,true);
            SetType(w);
            int pos=i++;
            if(!cues[n].Screen){
                w.Cursor=Cursors.Hand;
                w.MouseLeftButtonUp+=(_,e)=>{
                    e.Handled=true;
                    bool resume=voice!=null||retrying;
                    Jump(n,pos);
                    if(resume)ToggleMic();
                };
            }
            row.Children.Add(w);
        }
        return row;
    }
    void Draw(int n,bool automatic=false){
        // Reuse the preview line as it moves into focus. Only five cues are live.
        if(!automatic){anchor=double.NaN;compensate=0;paintedLine=-1;}
        int low=automatic?Math.Max(0,n-1):n;
        int high=n;
        if(db.Next&&!cues[n].Screen)
            while(high<n+3&&high+1<cues.Count&&!cues[high+1].Screen)high++;
        if(automatic&&n!=paintedLine&&rows.TryGetValue(n,out var incoming)&&incoming.IsArrangeValid){
            double y=incoming.TranslatePoint(new Point(),sheet).Y;
            compensate=y;paintedLine=n;
        }else if(n!=paintedLine){anchor=double.NaN;paintedLine=-1;compensate=0;}
        foreach(var key in rows.Keys.Where(k=>k<low||k>high).ToList()){
            sheet.Children.Remove(rows[key]);rows.Remove(key);
        }
        for(int k=low;k<=high;k++){
            if(!rows.TryGetValue(k,out var row)){
                row=MakeRow(k);rows.Add(k,row);
                sheet.Children.Insert(k-low,row);
            }
            if(k==n)continue;
            bool past=k<n;
            row.IsHitTestVisible=!past;
            foreach(TextBlock w in row.Children){
                w.Foreground=past?ReadInk:k==n+1?Ahead:Later;
                w.TextDecorations=past&&db.Mark==2?TextDecorations.Strikethrough:null;
                OpacityFor(w,past?(db.Mark==0?0:.66):1,!automatic);
            }
        }
        line=n;Labels();words.Clear();
        rows[n].IsHitTestVisible=true;
        words.AddRange(rows[n].Children.Cast<TextBlock>());
        PaintWords(true);
    }
    void Jump(int n,int pos=0,bool keepCarry=false){
        if(n<0||n>=cues.Count)return;
        Stop(keepCarry);aligner.Reset();complete=false;basis=0;previousCue=-1;
        // A manual click on the final word must never arm only a command suffix.
        if(ScriptPlan&&cues[n].Action!="")pos=0;
        pending=stable=confirmed=Math.Clamp(pos,0,Math.Max(0,MatchRu.Words(cues[n].Text).Length-1));
        Draw(n);go.Content="По голосу";
        Remember(n,pending);
        feedback.Text=cues[n].Screen?"Действие без речи. Листай стрелками.":"Нажми «По голосу» или пробел. Начни с золотого слова.";
        stageStatus.Text=cues[n].Screen?"Действие на экране    ·    →":"Пробел    ·    начать чтение";
    }
    void Remember(int n,int pos){
        if(project==null)return;
        project.At=n;project.Word=pos;
        Delay();
    }
    void OpacityFor(TextBlock w,double opacity,bool reset){
        if(!reset&&w.Tag is double prev&&prev==opacity)return;
        var old=w.Opacity;
        w.BeginAnimation(OpacityProperty,null);
        w.Opacity=opacity;w.Tag=opacity;
        if(!reset&&opacity==0&&old>0&&SystemParameters.ClientAreaAnimation){
            var duration=TimeSpan.FromMilliseconds(db.Fade switch{0=>140,2=>670,_=>310});
            w.BeginAnimation(OpacityProperty,new DoubleAnimation(old,0,duration){FillBehavior=FillBehavior.Stop});
        }
    }
    void PaintWords(bool reset=false){
        int count=pending-basis,solid=stable-basis;
        for(int i=0;i<words.Count;i++){
            var w=words[i];bool spoken=i<solid,now=i==count&&!cues[line].Screen;
            OpacityFor(w,spoken&&db.Mark==0?0:i<count&&i>=solid?.66:1,reset);
            w.Foreground=now?Gold:i<count?ReadInk:Paper;
            w.TextDecorations=spoken&&db.Mark==2?TextDecorations.Strikethrough:null;
        }
        ScrollToWord();
    }
    void ScrollToWord(){
        if(placing)return;
        placing=true;
        Dispatcher.InvokeAsync(()=>{
            placing=false;
            if(project==null||words.Count==0||!viewport.IsLoaded)return;
            PositionText();
        },DispatcherPriority.Loaded);
    }
    void PositionText(){
        if(viewport.ActualHeight<=0||words.Count==0)return;
        var w=words[Math.Clamp(pending-basis,0,words.Count-1)];
        // All offsets are in untransformed sheet coordinates. Rebase on recycling.
        double center=w.TranslatePoint(new Point(0,w.ActualHeight/2),sheet).Y;
        double goal=Math.Round(viewport.ActualHeight*.28-center);
        if(paintedLine==line&&compensate==0&&goal==anchor)return;
        double from=track.Y;
        if(paintedLine==line&&compensate!=0)
            from+=compensate-rows[line].TranslatePoint(new Point(),sheet).Y;
        bool glide=double.IsFinite(anchor)&&Math.Abs(from-goal)>.5&&SystemParameters.ClientAreaAnimation;
        anchor=goal;compensate=0;paintedLine=line;
        track.BeginAnimation(TranslateTransform.YProperty,null);
        track.Y=goal;
        if(glide){
            var shift=new DoubleAnimation(from,goal,TimeSpan.FromMilliseconds(205)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
            track.BeginAnimation(TranslateTransform.YProperty,shift);
        }
    }
    void Size(double diff){
        db.Font=Math.Clamp(db.Font+diff,24,104);
        Delay();Reflow();
    }
}
