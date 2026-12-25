using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using VoiceEngine.Core.Realtime;

namespace VoiceEngine.Tester;
internal sealed class WaveView : Control
{
    readonly int channel;readonly Pen signal;
    static readonly Pen grid=new(new SolidColorBrush(Color.Parse("#344554")),1),axis=new(new SolidColorBrush(Color.Parse("#587080")),1);
    static readonly IBrush background=new SolidColorBrush(Color.Parse("#14212B")),missing=new SolidColorBrush(Color.Parse("#3A3030"));
    AudioMonitorSnapshot? snapshot;
    public WaveView(int channel,string color){this.channel=channel;signal=new Pen(new SolidColorBrush(Color.Parse(color)),1);MinHeight=56;}
    public void Update(AudioMonitorSnapshot? value){snapshot=value;InvalidateVisual();}
    public override void Render(DrawingContext ctx){base.Render(ctx);double w=Bounds.Width,h=Bounds.Height;if(w<=0||h<=0)return;ctx.FillRectangle(background,new Rect(0,0,w,h));
        for(int i=1;i<10;i++)ctx.DrawLine(grid,new Point(w*i/10,0),new Point(w*i/10,h));ctx.DrawLine(axis,new Point(0,h/2),new Point(w,h/2));
        var snap=snapshot;if(snap==null)return;var a=snap.Envelope;int n=a.GetLength(1);for(int i=0;i<n;i++){if(!snap.ColumnPresent[i]){ctx.FillRectangle(missing,new Rect(i*w/n,0,w/n,h));continue;}double x=(i+.5)*w/n;double lo=Math.Clamp(a[channel,i,0],-1,1),hi=Math.Clamp(a[channel,i,1],-1,1);ctx.DrawLine(signal,new Point(x,h*.5-hi*h*.46),new Point(x,h*.5-lo*h*.46));}}
}
internal sealed class FlagsView : Control
{
    AudioMonitorSnapshot? snapshot;
    static readonly IBrush bg=new SolidColorBrush(Color.Parse("#14212B"));
    static readonly IBrush[] colors={Brushes.CornflowerBlue,Brushes.MediumSeaGreen,Brushes.Goldenrod,Brushes.Orchid};
    const double RowHeight=18;
    public FlagsView(){Height=4*RowHeight;}
    internal static Control CreateLegend()
    {
        var labels=new[]{"再生参照あり (Far)","近端発話候補 (VAD)","同時発話判定 (DTD)","ローカル送信許可"};
        var tips=new[]{"AECが遠端の再生参照信号を活動中と判定した区間です．",
            "Near-end VADがユーザ発話の候補と判定した区間です．確定ではありません．",
            "DTDが同時発話と判定した区間です．",
            "ローカルの送信判定が許可された区間です．実際のサーバ送信を示すものではありません．"};
        var legend=new Grid{RowDefinitions=new RowDefinitions("*,*,*,*"),Height=4*RowHeight};
        for(int i=0;i<labels.Length;i++){
            var row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(new Border{Width=12,Height=10,Background=colors[i],VerticalAlignment=VerticalAlignment.Center});
            row.Children.Add(new TextBlock{Text=labels[i],FontSize=12,VerticalAlignment=VerticalAlignment.Center});
            ToolTip.SetTip(row,tips[i]);
            Grid.SetRow(row,i);legend.Children.Add(row);
        }
        return legend;
    }
    public void Update(AudioMonitorSnapshot? value){snapshot=value;InvalidateVisual();}
    public override void Render(DrawingContext ctx){base.Render(ctx);double w=Bounds.Width,h=Bounds.Height;ctx.FillRectangle(bg,new Rect(0,0,w,h));var snap=snapshot;if(snap==null||snap.Frames.Length==0)return;var f=snap.Frames;double span=snap.EndTimestamp-snap.StartTimestamp;
        for(int i=0;i<f.Length;i++){var s=f[i];for(int j=0;j<4;j++){bool active=j==0?s.Aec.FarEndActive:j==1?s.VadCandidate:j==2?s.Aec.DoubleTalk:s.SendAllowed&&!s.SetupMode;if(active){double left=Math.Max(0,(s.Timestamp-snap.StartTimestamp)*w/span),right=Math.Min(w,(s.Timestamp+240-snap.StartTimestamp)*w/span);if(right>left)ctx.FillRectangle(colors[j],new Rect(left,j*h/4,right-left,h/4-1));}}}}
}
