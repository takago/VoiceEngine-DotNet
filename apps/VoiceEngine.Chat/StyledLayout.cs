using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Media;
using Grid = Avalonia.Controls.Grid;
using Border = Avalonia.Controls.Border;
using Button = Avalonia.Controls.Button;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Expander = Avalonia.Controls.Expander;
using Color = Avalonia.Media.Color;
using Orientation = Avalonia.Layout.Orientation;
using Control = Avalonia.Controls.Control;
using TextBlock = Avalonia.Controls.TextBlock;
using StackPanel = Avalonia.Controls.StackPanel;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;
using FontWeight = Avalonia.Media.FontWeight;
using TextWrapping = Avalonia.Media.TextWrapping;

namespace VoiceEngine.Chat;

// Presentation only. ChatView.cs (shared with Basic Chat) owns the session,
// settings, history and commands. No device or network calls here.
public sealed partial class ChatView
{
    static IBrush Ink(string hex)=>new SolidColorBrush(Color.Parse(hex));
    static readonly IBrush WaitingInk=Ink("#E6B86C");
    static readonly IBrush CanvasInk=Ink("#111B24"),SurfaceInk=Ink("#1B2A36"),OutlineInk=Ink("#314655"),
        ForegroundInk=Ink("#EFF6F8"),MutedInk=Ink("#A6BBC6"),AccentInk=Ink("#83E0CE"),
        UserInk=Ink("#22554F"),AiInk=Ink("#263B49"),DangerInk=Ink("#80404B");
    readonly StackPanel bubbles=new(){Spacing=10};
    readonly List<(string Role,TextBlock Body)> rendered=new();
    readonly Border stateDot=new(){Width=8,Height=8,CornerRadius=new CornerRadius(4)};
    readonly TextBlock voiceState=new(){FontSize=11,Foreground=MutedInk};
    readonly Expander settingsDrawer=new(){Header="接続設定・音声診断",IsExpanded=false};

    static Border Card(Control child,IBrush background,Thickness padding,double radius=14)=>new(){Child=child,Background=background,Padding=padding,CornerRadius=new CornerRadius(radius)};
    static TextBlock Label(string text,double size=12,IBrush? ink=null)=>new(){Text=text,FontSize=size,Foreground=ink??MutedInk,TextWrapping=TextWrapping.Wrap};
    static void ActionStyle(Button b,IBrush background)
    {
        b.Background=background;b.Foreground=ForegroundInk;b.MinHeight=42;b.Padding=new Thickness(10,7);
        b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Center;
        b.CornerRadius=new CornerRadius(12);b.FontSize=13;
    }
    static void Pair(Grid grid,Control left,Control right,int row)
    {
        left.Margin=new Thickness(0,0,4,4);right.Margin=new Thickness(4,0,0,4);
        Grid.SetRow(left,row);Grid.SetRow(right,row);Grid.SetColumn(right,1);
        grid.Children.Add(left);grid.Children.Add(right);
    }
    void BuildLayout()
    {
        Background=CanvasInk;
        var root=new Grid{RowDefinitions=new RowDefinitions("Auto,*,Auto,Auto"),Margin=new Thickness(14,10,14,10)};
        var header=new StackPanel{Spacing=8,Margin=new Thickness(0,0,0,8)};
        var titleRow=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};
        var title=new StackPanel{Spacing=1};title.Children.Add(new TextBlock{Text="VoiceEngine",FontSize=24,FontWeight=FontWeight.SemiBold,Foreground=ForegroundInk});
        title.Children.Add(Label("REALTIME CHAT",10,AccentInk));titleRow.Children.Add(title);
        var settingsButton=new Button{Content="設定"};ActionStyle(settingsButton,SurfaceInk);Grid.SetColumn(settingsButton,1);titleRow.Children.Add(settingsButton);
        settingsButton.Click+=(_,_)=>settingsDrawer.IsExpanded=!settingsDrawer.IsExpanded;header.Children.Add(titleRow);
        status.FontSize=13;status.Foreground=ForegroundInk;
        var badgeRow=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto")};stateDot.VerticalAlignment=VerticalAlignment.Center;stateDot.Margin=new Thickness(0,0,8,0);badgeRow.Children.Add(stateDot);
        Grid.SetColumn(status,1);badgeRow.Children.Add(status);Grid.SetColumn(voiceState,2);voiceState.VerticalAlignment=VerticalAlignment.Center;badgeRow.Children.Add(voiceState);
        meter.Height=5;meter.Foreground=AccentInk;meter.Background=OutlineInk;
        var audioState=new StackPanel{Spacing=8};audioState.Children.Add(badgeRow);audioState.Children.Add(meter);header.Children.Add(Card(audioState,SurfaceInk,new Thickness(12)));
        ActionStyle(start,UserInk);ActionStyle(stop,SurfaceInk);ActionStyle(mute,SurfaceInk);ActionStyle(interrupt,DangerInk);ActionStyle(send,UserInk);ActionStyle(tone,SurfaceInk);
        var actions=new Grid{RowDefinitions=new RowDefinitions("Auto,Auto"),ColumnDefinitions=new ColumnDefinitions("*,*")};Pair(actions,start,stop,0);Pair(actions,mute,interrupt,1);header.Children.Add(actions);
        Grid.SetRow(header,0);root.Children.Add(header);
        historyScroll.Content=bubbles;historyScroll.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        historyScroll.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        var historyCard=Card(historyScroll,SurfaceInk,new Thickness(10));Grid.SetRow(historyCard,1);root.Children.Add(historyCard);
        message.MinWidth=0;message.AcceptsReturn=false;message.Watermark="メッセージを入力…";message.Background=CanvasInk;message.Foreground=ForegroundInk;
        message.MinHeight=44;message.CornerRadius=new CornerRadius(12);message.Margin=new Thickness(0,0,8,0);
        message.KeyDown+=(_,e)=>{if(e.Key==Avalonia.Input.Key.Enter&&send.IsEnabled){SendMessage();e.Handled=true;}};
        var line=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};line.Children.Add(message);Grid.SetColumn(send,1);line.Children.Add(send);
        sendState.FontSize=11;sendState.Foreground=MutedInk;
        var composer=new StackPanel{Spacing=5};composer.Children.Add(line);composer.Children.Add(sendState);
        var composerCard=Card(composer,SurfaceInk,new Thickness(10));composerCard.Margin=new Thickness(0,8,0,0);Grid.SetRow(composerCard,2);root.Children.Add(composerCard);
        var settingsPanel=new StackPanel{Spacing=8,Margin=new Thickness(4)};
        foreach(var pair in new (string,Control)[]{("Realtime URL",url),("モデル",model),("APIキー",apiKey),("音声",voice),("システムプロンプト",instructions),("音声モード",mode)}){settingsPanel.Children.Add(Label(pair.Item1));settingsPanel.Children.Add(pair.Item2);}
        settingsPanel.Children.Add(extensions);settingsPanel.Children.Add(tone);settingsPanel.Children.Add(Label("出力テスト：接続中・マイクOFF・応答・再生中でない状態．"));audioDetails.FontSize=11;audioDetails.Foreground=MutedInk;settingsPanel.Children.Add(audioDetails);
        settingsDrawer.Content=new ScrollViewer{Content=settingsPanel,MaxHeight=220};settingsDrawer.Margin=new Thickness(0,6,0,0);Grid.SetRow(settingsDrawer,3);root.Children.Add(settingsDrawer);
        Content=root;
    }
    void RefreshHistory()
    {
        bool follow=historyScroll.Extent.Height-historyScroll.Viewport.Height-historyScroll.Offset.Y<50;
        bool changed=false;
        // The common history is bounded to 100 messages. Update existing bubbles
        // in-place as streamed text arrives, rather than rebuilding the visual tree.
        while(rendered.Count>history.Count){rendered.RemoveAt(rendered.Count-1);bubbles.Children.RemoveAt(bubbles.Children.Count-1);changed=true;}
        for(int i=0;i<history.Count;i++){
            var entry=history[i];bool ai=entry.Role=="AI";
            if(i<rendered.Count&&rendered[i].Role==entry.Role){if(rendered[i].Body.Text!=entry.Text){rendered[i].Body.Text=entry.Text;changed=true;}continue;}
            var body=Label(entry.Text,15,ForegroundInk);body.LineHeight=21;
            var content=new StackPanel{Spacing=4};content.Children.Add(Label(ai?"VOICEENGINE":"YOU",10,ai?AccentInk:ForegroundInk));content.Children.Add(body);
            var bubble=Card(content,ai?AiInk:UserInk,new Thickness(12,9),16);
            bubble.HorizontalAlignment=ai?HorizontalAlignment.Left:HorizontalAlignment.Right;
            bubble.Margin=ai?new Thickness(0,0,32,0):new Thickness(32,0,0,0);
            if(i<rendered.Count){rendered[i]=(entry.Role,body);bubbles.Children[i]=bubble;}else{rendered.Add((entry.Role,body));bubbles.Children.Add(bubble);}changed=true;
        }
        if(changed&&follow)Dispatcher.UIThread.Post(()=>historyScroll.ScrollToEnd(),DispatcherPriority.Background);
    }
    partial void UpdateVisualState()
    {
        bool connected=engine?.Connected==true;
        stateDot.Background=connected?AccentInk:busy?WaitingInk:MutedInk;
        voiceState.Text=connected?(engine!.MicMuted?"MIC OFF":engine.PlaybackActive?"PLAYING":"MIC ON"):"OFFLINE";
    }
}
