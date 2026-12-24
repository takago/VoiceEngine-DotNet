using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Grid = Avalonia.Controls.Grid;
using Button = Avalonia.Controls.Button;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Control = Avalonia.Controls.Control;
using TextBlock = Avalonia.Controls.TextBlock;
using StackPanel = Avalonia.Controls.StackPanel;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace VoiceEngine.Chat;

public sealed partial class ChatView
{
    // Settings page, media preferences and existing on-device storage formats.
    Action? refreshTrust;

    void BuildSettingsPage(Grid settingsPage, Action<bool> showSettings)
    {
        var settingsHeader=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),Margin=new Thickness(0,0,0,12)};
        settingsHeader.Children.Add(new TextBlock{Text="設定",FontSize=24,Foreground=ForegroundInk,VerticalAlignment=VerticalAlignment.Center});
        var back=new Button{Content="チャットへ戻る"};ActionStyle(back,UserInk);Grid.SetColumn(back,1);settingsHeader.Children.Add(back);
        back.Click+=(_,_)=>showSettings(false);settingsPage.Children.Add(settingsHeader);
        var settingsPanel=new StackPanel{Spacing=8,Margin=new Thickness(4)};
        settingsPanel.Children.Add(Label("接続設定",18,AccentInk));
        foreach(var pair in new (string,Control)[]{("Realtime URL",url),("モデル",model),("APIキー",apiKey),("音声",voice),("システムプロンプト",instructions),("音声モード",mode)}){settingsPanel.Children.Add(Label(pair.Item1));settingsPanel.Children.Add(pair.Item2);}
        settingsPanel.Children.Add(extensions);
        settingsPanel.Children.Add(Label("表示・外部メディア設定",18,AccentInk));
        BuildThemeSettings(settingsPanel);
        BuildMessageSoundSettings(settingsPanel);
        BuildMediaSettings(settingsPanel);
        var preview=new Button{Content="Markdown表示テスト（画像は設定に従う）"};ActionStyle(preview,SurfaceInk);
        preview.Click+=(_,_)=>{AddHistory("Markdownテスト",MarkdownBubble.Preview);RefreshHistory();showSettings(false);pointerDown=false;SetFollowing(true);FollowEnd();};settingsPanel.Children.Add(preview);settingsPanel.Children.Add(Label("音声診断",18,AccentInk));settingsPanel.Children.Add(tone);settingsPanel.Children.Add(Label("出力テスト：接続中・マイクOFF・応答・再生中でない状態．"));audioDetails.FontSize=11;audioDetails.Foreground=MutedInk;settingsPanel.Children.Add(audioDetails);
        var settingsScroll=new ScrollViewer{Content=settingsPanel,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
        Grid.SetRow(settingsScroll,1);settingsPage.Children.Add(settingsScroll);
    }

    void BuildMediaSettings(StackPanel settingsPanel)
    {
        settingsPanel.Children.Add(Label("相対URLの基準（任意・絶対URLには不要）"));
        var imageBase=new TextBox{Watermark="http://kiwix.example:8080/"};
        var safeTypography=new Avalonia.Controls.CheckBox{Content="フォント互換モード（強調は色，コードは通常フォント）",IsChecked=true};
        var allowHttp=new Avalonia.Controls.CheckBox{Content="HTTPの画像・リンクを許可",IsChecked=true};
        var autoLoad=new Avalonia.Controls.CheckBox{Content="外部画像を自動読み込み",IsChecked=false};
        bool legacyIgnore=false;
        var markdownStatus=Label("");
        string? preferencePath=null;
        try {
            preferencePath=ChatLocalSettings.PathFor("markdown-display.txt");
            var lines=ChatLocalSettings.ReadLines(preferencePath);
            if(lines.Length>0)imageBase.Text=lines[0];
            if(lines.Length>1)safeTypography.IsChecked=lines[1]!="false";
            if(lines.Length>2)legacyIgnore=lines[2]=="true";
            if(lines.Length>3)allowHttp.IsChecked=lines[3]!="false";
            if(lines.Length>4)autoLoad.IsChecked=lines[4]=="true";
        }catch(Exception){markdownStatus.Text="表示設定を読み込めませんでした．";}
        MarkdownBubble.ImageBase=ExternalMediaAccess.ParseBase(imageBase.Text);
        MarkdownBubble.SafeTypography=safeTypography.IsChecked==true;
        ExternalMediaAccess.AllowHttp=allowHttp.IsChecked==true;MarkdownImage.AutoLoad=autoLoad.IsChecked==true;
        try{ExternalMediaAccess.InitializeTrust(ChatLocalSettings.PathFor("media-trusted-origins.txt"),legacyIgnore?MarkdownBubble.ImageBase:null);}
        catch(Exception){markdownStatus.Text="証明書の許可リストを読み込めませんでした．";}
        settingsPanel.Children.Add(imageBase);settingsPanel.Children.Add(safeTypography);
        settingsPanel.Children.Add(allowHttp);settingsPanel.Children.Add(autoLoad);
        settingsPanel.Children.Add(Label("HTTP通信は暗号化されません．画像の自動読み込みは外部サーバーへの通信を伴います．",12,WaitingInk));
        var trustedLabel=Label(ExternalMediaAccess.TrustSummary(),12,WaitingInk);
        refreshTrust=()=>trustedLabel.Text=ExternalMediaAccess.TrustSummary();
        settingsPanel.Children.Add(trustedLabel);
        var clearTrust=new Button{Content="証明書検証の省略許可をすべて解除"};ActionStyle(clearTrust,SurfaceInk);
        clearTrust.Click+=(_,_)=>{try{ExternalMediaAccess.ClearTrust();markdownStatus.Text="許可を解除しました．";}catch(Exception){markdownStatus.Text="許可の保存に失敗しました．再起動前に再試行してください．";}refreshTrust?.Invoke();};
        settingsPanel.Children.Add(clearTrust);
        settingsPanel.Children.Add(Label("TLSエラー時のみ画像の吹き出しからサーバーを許可できます．Realtime APIや外部プレーヤーには適用しません．",12,WaitingInk));
        var saveDisplay=new Button{Content="Markdown表示設定を適用"};ActionStyle(saveDisplay,SurfaceInk);
        saveDisplay.Click+=(_,_)=>{
            var value=imageBase.Text?.Trim()??"";
            var parsed=ExternalMediaAccess.ParseBase(value);
            if(value.Length>0&&parsed==null){markdownStatus.Text="HTTP/HTTPSの基準URLを入力してください（認証情報・クエリ・フラグメントなし）．";return;}
            bool changed=MarkdownBubble.ImageBase!=parsed||MarkdownBubble.SafeTypography!=(safeTypography.IsChecked==true)||
                ExternalMediaAccess.AllowHttp!=(allowHttp.IsChecked==true)||MarkdownImage.AutoLoad!=(autoLoad.IsChecked==true);
            MarkdownBubble.ImageBase=parsed;MarkdownBubble.SafeTypography=safeTypography.IsChecked==true;
            ExternalMediaAccess.AllowHttp=allowHttp.IsChecked==true;MarkdownImage.AutoLoad=autoLoad.IsChecked==true;
            try{
                ChatLocalSettings.WriteLines(preferencePath,new[]{parsed?.AbsoluteUri??"",MarkdownBubble.SafeTypography?"true":"false","false",ExternalMediaAccess.AllowHttp?"true":"false",MarkdownImage.AutoLoad?"true":"false"});
                markdownStatus.Text="適用しました．画像の読み込みは設定に従います．";
            }catch(Exception){markdownStatus.Text="適用しましたが，設定の保存に失敗しました．";}
            if(changed){InvalidateHistoryPresentation();RefreshHistory();}
        };
        settingsPanel.Children.Add(saveDisplay);settingsPanel.Children.Add(markdownStatus);
    }
}
