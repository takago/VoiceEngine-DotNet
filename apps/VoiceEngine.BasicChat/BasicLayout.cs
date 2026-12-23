using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Grid = Avalonia.Controls.Grid;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Expander = Avalonia.Controls.Expander;

namespace VoiceEngine.Chat;
public sealed partial class ChatView
{
    readonly TextBlock dialog=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap,MinHeight=100};
    void BuildLayout()
    {
        var root=new Grid{RowDefinitions=new RowDefinitions("Auto,*,Auto,Auto"),Margin=new Thickness(12)};
        var header=new StackPanel{Spacing=5};
        header.Children.Add(new TextBlock{Text="VoiceEngine Basic Chat",FontSize=22});
        header.Children.Add(status);header.Children.Add(meter);header.Children.Add(Row(start,stop));header.Children.Add(Row(interrupt,mute));
        Grid.SetRow(header,0);root.Children.Add(header);
        dialog.MinHeight=0;
        historyScroll.Content=dialog;historyScroll.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        Grid.SetRow(historyScroll,1);root.Children.Add(historyScroll);
        var composer=new StackPanel{Spacing=4};
        var line=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};
        message.MinWidth=0;message.AcceptsReturn=false;Grid.SetColumn(message,0);line.Children.Add(message);
        Grid.SetColumn(send,1);line.Children.Add(send);composer.Children.Add(line);composer.Children.Add(sendState);
        Grid.SetRow(composer,2);root.Children.Add(composer);
        var settingsPanel=new StackPanel{Spacing=7};
        foreach(var c in new Control[]{url,model,apiKey,voice,instructions,mode,extensions,tone,new TextBlock{Text="出力テストは接続中・マイクOFF・応答待ちでない状態で実行できます．",TextWrapping=Avalonia.Media.TextWrapping.Wrap},audioDetails})settingsPanel.Children.Add(c);
        var settings=new Expander{Header="接続設定・音声診断",IsExpanded=false,Content=new ScrollViewer{Content=settingsPanel,MaxHeight=220}};
        Grid.SetRow(settings,3);root.Children.Add(settings);Content=root;
    }
    long displayedVersion=-1;
    void RefreshHistory()
    {
        if(displayedVersion==history.Version)return;
        displayedVersion=history.Version;
        string next=string.Join("\n\n",history.Entries.Select(x=>x.Role+"："+x.Text));
        if(dialog.Text==next)return;
        bool follow=historyScroll.Extent.Height-historyScroll.Viewport.Height-historyScroll.Offset.Y<50;
        dialog.Text=next;
        if(follow)Dispatcher.UIThread.Post(()=>historyScroll.ScrollToEnd(),DispatcherPriority.Background);
    }
}
