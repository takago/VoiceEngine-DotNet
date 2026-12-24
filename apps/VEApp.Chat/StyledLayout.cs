using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Grid = Avalonia.Controls.Grid;
using Border = Avalonia.Controls.Border;
using Button = Avalonia.Controls.Button;
using Control = Avalonia.Controls.Control;
using TextBlock = Avalonia.Controls.TextBlock;
using StackPanel = Avalonia.Controls.StackPanel;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;
using FontWeight = Avalonia.Media.FontWeight;
using TextWrapping = Avalonia.Media.TextWrapping;

namespace VoiceEngine.Chat;

public sealed partial class ChatView
{
    // Chat shell and status composition. Feature-specific presentation is in sibling files.
    readonly Border stateDot=new(){Width=8,Height=8,CornerRadius=new CornerRadius(4)};
    readonly TextBlock voiceState=new(){FontSize=11,Foreground=MutedInk};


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
        var root=new Grid{RowDefinitions=new RowDefinitions("Auto,*,Auto"),Margin=new Thickness(14,10,14,10)};
        var settingsPage=new Grid{RowDefinitions=new RowDefinitions("Auto,*"),Margin=new Thickness(14,10,14,10),IsVisible=false};
        void ShowSettings(bool show){pointerDown=false;if(show)refreshTrust?.Invoke();chatVisible=!show;root.IsVisible=!show;settingsPage.IsVisible=show;if(!show)FollowEnd();}
        var header=new StackPanel{Spacing=8,Margin=new Thickness(0,0,0,8)};
        var titleRow=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto")};
        var title=new StackPanel{Spacing=1};title.Children.Add(new TextBlock{Text="VE App. Chat",FontSize=24,FontWeight=FontWeight.SemiBold,Foreground=ForegroundInk});
        title.Children.Add(Label("REALTIME CHAT",10,AccentInk));titleRow.Children.Add(title);
        ActionStyle(clearButton,SurfaceInk);clearButton.Margin=new Thickness(0,0,6,0);Grid.SetColumn(clearButton,1);titleRow.Children.Add(clearButton);
        clearButton.Click+=(_,_)=>RequestHistoryClear();
        var settingsButton=new Button{Content="設定"};ActionStyle(settingsButton,SurfaceInk);Grid.SetColumn(settingsButton,2);titleRow.Children.Add(settingsButton);
        settingsButton.Click+=(_,_)=>ShowSettings(true);header.Children.Add(titleRow);
        status.FontSize=13;status.Foreground=ForegroundInk;
        var badgeRow=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto")};stateDot.VerticalAlignment=VerticalAlignment.Center;stateDot.Margin=new Thickness(0,0,8,0);badgeRow.Children.Add(stateDot);
        Grid.SetColumn(status,1);badgeRow.Children.Add(status);Grid.SetColumn(voiceState,2);voiceState.VerticalAlignment=VerticalAlignment.Center;badgeRow.Children.Add(voiceState);
        meter.Height=5;meter.Foreground=AccentInk;meter.Background=OutlineInk;
        var audioState=new StackPanel{Spacing=8};audioState.Children.Add(badgeRow);audioState.Children.Add(meter);header.Children.Add(Card(audioState,SurfaceInk,new Thickness(12)));
        ActionStyle(start,UserInk);ActionStyle(stop,SurfaceInk);ActionStyle(mute,SurfaceInk);ActionStyle(interrupt,DangerInk);ActionStyle(send,UserInk);ActionStyle(tone,SurfaceInk);
        var actions=new Grid{RowDefinitions=new RowDefinitions("Auto,Auto"),ColumnDefinitions=new ColumnDefinitions("*,*")};Pair(actions,start,stop,0);Pair(actions,mute,interrupt,1);header.Children.Add(actions);
        Grid.SetRow(header,0);root.Children.Add(header);
        var followRow=ConfigureHistoryScroll();
        var historyCard=Card(historyScroll,SurfaceInk,new Thickness(10));Grid.SetRow(historyCard,1);root.Children.Add(historyCard);
        message.MinWidth=0;message.AcceptsReturn=false;message.Watermark="メッセージを入力…";message.Background=CanvasInk;message.Foreground=ForegroundInk;
        message.MinHeight=44;message.CornerRadius=new CornerRadius(12);message.Margin=new Thickness(0,0,8,0);
        message.KeyDown+=(_,e)=>{if(e.Key==Avalonia.Input.Key.Enter&&send.IsEnabled){SendMessage();e.Handled=true;}};
        var line=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};line.Children.Add(message);Grid.SetColumn(send,1);line.Children.Add(send);
        sendState.FontSize=11;sendState.Foreground=MutedInk;
        var composer=new StackPanel{Spacing=5};composer.Children.Add(followRow);composer.Children.Add(line);composer.Children.Add(sendState);
        var composerCard=Card(composer,SurfaceInk,new Thickness(10));composerCard.Margin=new Thickness(0,8,0,0);Grid.SetRow(composerCard,2);root.Children.Add(composerCard);
        BuildSettingsPage(settingsPage,ShowSettings);
        var pages=new Grid();pages.Children.Add(root);pages.Children.Add(settingsPage);Content=pages;
        ConfigureKeyboardLayout(pages,header,followRow);
    }
    partial void UpdateVisualState()
    {
        bool connected=engine?.Connected==true;
        if(clearConfirmUntil!=0&&Environment.TickCount64>=clearConfirmUntil)ResetClearConfirmation();
        if(!CanPlayMessageSound())StopMessageSound();
        if(engine==null&&(displayedStreaming||deferredRender))RefreshHistory();
        stateDot.Background=connected?AccentInk:busy?WaitingInk:MutedInk;
        voiceState.Text=connected?(engine!.MicMuted?"MIC OFF":engine.PlaybackActive?"PLAYING":"MIC ON"):"OFFLINE";
    }
}
