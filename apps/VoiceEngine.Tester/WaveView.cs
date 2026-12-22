using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MotionAI.DotNet.UChat;

namespace VoiceEngine.Tester;
internal sealed class WaveView : Control
{
    readonly int channel;readonly Pen signal;
    static readonly Pen grid=new(new SolidColorBrush(Color.Parse("#344554")),1),axis=new(new SolidColorBrush(Color.Parse("#587080")),1);
    static readonly IBrush background=new SolidColorBrush(Color.Parse("#14212B"));
    AudioMonitorSnapshot? snapshot;
    public WaveView(int channel,string color){this.channel=channel;signal=new Pen(new SolidColorBrush(Color.Parse(color)),1);MinHeight=56;}
    public void Update(AudioMonitorSnapshot? value){snapshot=value;InvalidateVisual();}
    public override void Render(DrawingContext ctx){base.Render(ctx);double w=Bounds.Width,h=Bounds.Height;if(w<=0||h<=0)return;ctx.FillRectangle(background,new Rect(0,0,w,h));
        for(int i=1;i<10;i++)ctx.DrawLine(grid,new Point(w*i/10,0),new Point(w*i/10,h));ctx.DrawLine(axis,new Point(0,h/2),new Point(w,h/2));
        var a=snapshot?.Envelope;if(a==null)return;int n=a.GetLength(1);for(int i=0;i<n;i++){double x=(i+.5)*w/n;double lo=Math.Clamp(a[channel,i,0],-1,1),hi=Math.Clamp(a[channel,i,1],-1,1);ctx.DrawLine(signal,new Point(x,h*.5-hi*h*.46),new Point(x,h*.5-lo*h*.46));}}
}
internal sealed class FlagsView : Control
{
    AudioMonitorSnapshot? snapshot;
    static readonly IBrush bg=new SolidColorBrush(Color.Parse("#14212B"));
    static readonly IBrush[] colors={Brushes.CornflowerBlue,Brushes.MediumSeaGreen,Brushes.Goldenrod,Brushes.Orchid};
    public FlagsView(){Height=44;}
    public void Update(AudioMonitorSnapshot? value){snapshot=value;InvalidateVisual();}
    public override void Render(DrawingContext ctx){base.Render(ctx);double w=Bounds.Width,h=Bounds.Height;ctx.FillRectangle(bg,new Rect(0,0,w,h));var f=snapshot?.Frames;if(f==null||f.Length==0)return;
        for(int i=0;i<f.Length;i++){var s=f[i];for(int j=0;j<4;j++){bool active=j==0?s.Aec.FarEndActive:j==1?s.VadCandidate:j==2?s.Aec.DoubleTalk:s.SendAllowed&&!s.SetupMode;if(active)ctx.FillRectangle(colors[j],new Rect(i*w/f.Length,j*h/4,w/f.Length+.1,h/4-1));}}}
}
