using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Studio;
sealed partial class AppWindow {
    // No live blur or
    // frame callbacks behind the reading surface, even when recording at 60 fps.
    static LinearGradientBrush Blend(double angle,params string[] colors){
        var gradient=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(Math.Cos(angle),Math.Sin(angle))};
        for(int i=0;i<colors.Length;i++)gradient.GradientStops.Add(new GradientStop(Paint(colors[i]).Color,(double)i/(colors.Length-1)));
        gradient.Freeze();
        return gradient;
    }
    static readonly Brush Rim=Blend(1.21,"#668EA9BB","#1FBCD6FA","#3683DACA");
    static readonly Brush Frost=Blend(1.23,"#DD283446","#D7192335","#EE141A28");
    static readonly Brush ActionSurface=Blend(1.52,"#FFF5D4","#FFDB9B","#F8BE74");
    static readonly Brush ButtonSurface=Blend(1.48,"#9945566B","#BA324052","#B62D364B");
    static readonly Brush Twilight=Blend(.81,"#212843","#111629","#0C1322","#0B202B");
    static Border Capsule(string text,Brush ink,Brush fill){
        var label=T(text,12,ink,true);
        label.TextWrapping=TextWrapping.NoWrap;
        return new Border{Background=fill,BorderBrush=Rim,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(21),
            HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(4,0,4,5),Padding=new Thickness(9,0,9,0),Child=label};
    }
    static void ButtonMotion(Button button,bool primary){
        var size=new ScaleTransform();
        button.RenderTransformOrigin=new Point(.5,.5);
        button.RenderTransform=size;
        void Change(double scale){
            if(!SystemParameters.ClientAreaAnimation)return;
            var anim=new DoubleAnimation(scale,TimeSpan.FromMilliseconds(145)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
            size.BeginAnimation(ScaleTransform.ScaleXProperty,anim);
            size.BeginAnimation(ScaleTransform.ScaleYProperty,anim);
        }
        button.MouseEnter+=(_,_)=>{button.Background=primary?Paint("#FFE8B8"):Paint("#43546B");Change(1.023);};
        button.MouseLeave+=(_,_)=>{button.Background=primary?ActionSurface:ButtonSurface;Change(1);};
        button.PreviewMouseLeftButtonDown+=(_,_)=>Change(.97);
        button.PreviewMouseLeftButtonUp+=(_,_)=>Change(button.IsMouseOver?1.023:1);
        button.IsEnabledChanged+=(_,_)=>button.Opacity=button.IsEnabled?1:.55;
    }
}
