using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Media;
using Grid = Avalonia.Controls.Grid;
using Border = Avalonia.Controls.Border;
using Button = Avalonia.Controls.Button;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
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
    static SolidColorBrush Ink(string hex)=>new(Color.Parse(hex));
    static readonly SolidColorBrush WaitingInk=Ink("#E6B86C");
    static readonly SolidColorBrush CanvasInk=Ink("#111B24"),SurfaceInk=Ink("#1B2A36"),OutlineInk=Ink("#314655"),
        ForegroundInk=Ink("#EFF6F8"),MutedInk=Ink("#A6BBC6"),AccentInk=Ink("#83E0CE"),
        UserInk=Ink("#22554F"),AiInk=Ink("#263B49"),DangerInk=Ink("#80404B");
    // Mutable shared brushes keep existing bubbles and loaded images intact on a theme change.
    sealed record ChatPalette(string Name,bool Light,string Canvas,string Surface,string Outline,string Foreground,string Muted,string Accent,string User,string Ai,string Danger,string Waiting,string Code,string Red,string Green,string Blue,string Yellow,string Purple);
    static readonly ChatPalette[] Palettes={
        new("ダーク",false,"#111B24","#1B2A36","#526775","#EFF6F8","#A6BBC6","#83E0CE","#22554F","#263B49","#80404B","#E6B86C","#F5CD88","#FFA5AC","#83E0AE","#9DD1FF","#F5CD88","#D8B3FF"),
        new("ライト",true,"#F0F4F7","#FFFFFF","#AABBC5","#192C38","#495F6D","#00695C","#CBEAE3","#E1EDF4","#F4D0D5","#855415","#754700","#9C2335","#17683F","#175A9F","#805300","#753E9A"),
        new("ミッドナイトブルー",false,"#10172C","#19243C","#52678A","#F0F4FF","#B8C6E2","#A9CAFF","#30466E","#273653","#783F58","#EBC582","#F4CB8A","#FFABB7","#A0E5BD","#A9CAFF","#F4CB8A","#D9BBFF"),
        new("セピア",true,"#F5EBDD","#FFF8EC","#B6A38F","#392D24","#675343","#765020","#E7D3B3","#F0E2CE","#F0C9C1","#815211","#74450D","#942C34","#37633D","#315D86","#805300","#754A88")
    };
    static void ApplyPalette(int index)
    {
        var p=Palettes[Math.Clamp(index,0,Palettes.Length-1)];
        var brushes=new[]{CanvasInk,SurfaceInk,OutlineInk,ForegroundInk,MutedInk,AccentInk,UserInk,AiInk,DangerInk,WaitingInk};
        var values=new[]{p.Canvas,p.Surface,p.Outline,p.Foreground,p.Muted,p.Accent,p.User,p.Ai,p.Danger,p.Waiting};
        for(int i=0;i<brushes.Length;i++)brushes[i].Color=Color.Parse(values[i]);
        MarkdownBubble.ApplyPalette(p.Foreground,p.Muted,p.Accent,p.Code,p.Canvas,p.Outline,p.Red,p.Green,p.Blue,p.Yellow,p.Purple);
        if(Avalonia.Application.Current is { } app)app.RequestedThemeVariant=p.Light?Avalonia.Styling.ThemeVariant.Light:Avalonia.Styling.ThemeVariant.Dark;
    }
    readonly StackPanel bubbles=new(){Spacing=10};
    readonly List<(string Role,string Text,bool Streaming,Border Body)> rendered=new();
    readonly Button latestButton=new(){Content="最新へ"};
    readonly Button clearButton=new(){Content="クリア",IsEnabled=false};
    long clearConfirmUntil;
    readonly TextBlock followStatus=new(){Text="自動追従中",FontSize=11,Foreground=MutedInk};
    const double BottomTolerance=12;
    bool scrollQueued,chatVisible=true,following=true,pointerDown;
    long lastMarkdownRender;
    double BottomGap()=>Math.Max(0,historyScroll.Extent.Height-historyScroll.Viewport.Height-historyScroll.Offset.Y);
    bool NearEnd()=>BottomGap()<=BottomTolerance;
    void SetFollowing(bool value){following=value;followStatus.Text=value?"自動追従中":"履歴閲覧中";}
    void FollowEnd()
    {
        if(!following||pointerDown||scrollQueued||!chatVisible||!historyScroll.IsVisible||historyScroll.Viewport.Height<=0||BottomGap()<=0.5)return;
        scrollQueued=true;
        Dispatcher.UIThread.Post(()=>{
            scrollQueued=false;
            if(following&&!pointerDown&&chatVisible&&historyScroll.IsVisible&&historyScroll.Viewport.Height>0&&BottomGap()>0.5)historyScroll.ScrollToEnd();
        },DispatcherPriority.Background);
    }
    async Task<string> OpenAudioLink(Uri target)
    {
        if(busy)return "接続処理中です．完了後に再試行してください．";
        if(!MarkdownImage.Allowed(target))return "許可されていない音声URLです．";
        try{
            if(engine!=null)await Stop();
            var activity=MainActivity.Current;
            if(activity==null)return "Androidの画面を取得できませんでした．";
            using var intent=new global::Android.Content.Intent(global::Android.Content.Intent.ActionView,global::Android.Net.Uri.Parse(target.AbsoluteUri));
            activity.StartActivity(intent);
            return "外部ブラウザ・プレーヤーを開きました．";
        }catch(Exception ex){return "音声リンクを開けませんでした："+ex.GetType().Name;}
    }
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
        Action? refreshTrust=null;
        void ShowSettings(bool show){pointerDown=false;if(show)refreshTrust?.Invoke();chatVisible=!show;root.IsVisible=!show;settingsPage.IsVisible=show;if(!show)FollowEnd();}
        var header=new StackPanel{Spacing=8,Margin=new Thickness(0,0,0,8)};
        var titleRow=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto")};
        var title=new StackPanel{Spacing=1};title.Children.Add(new TextBlock{Text="VoiceEngine",FontSize=24,FontWeight=FontWeight.SemiBold,Foreground=ForegroundInk});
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
        historyScroll.Content=bubbles;historyScroll.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        historyScroll.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        MarkdownBubble.OpenAudio=OpenAudioLink;
        // ScrollChanged is raised after layout. Only geometry changes may trigger
        // automatic scrolling; an offset-only change is the user's position.
        // Ignore ScrollChanged bubbling from nested code/table scrollers.
        historyScroll.ScrollChanged+=(_,e)=>{
            if(!ReferenceEquals(e.Source,historyScroll)||!chatVisible||historyScroll.Viewport.Height<=0)return;
            bool geometry=Math.Abs(e.ExtentDelta.Y)>0.01||Math.Abs(e.ViewportDelta.Y)>0.01;
            if(pointerDown){if(Math.Abs(e.OffsetDelta.Y)>0.01)SetFollowing(false);return;}
            if(!geometry&&Math.Abs(e.OffsetDelta.Y)>0.01){SetFollowing(NearEnd());return;}
            if(geometry&&following)FollowEnd();
        };
        // Cancel queued follow as soon as a user touches the history, before a
        // drag has changed its Offset. Do not consume the native gesture.
        historyScroll.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent,(_,e)=>{
            pointerDown=true;SetFollowing(false);
        },Avalonia.Interactivity.RoutingStrategies.Tunnel,true);
        historyScroll.AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent,(_,e)=>{
            pointerDown=false;SetFollowing(NearEnd());
        },Avalonia.Interactivity.RoutingStrategies.Tunnel,true);
        historyScroll.AddHandler(Avalonia.Input.InputElement.PointerCaptureLostEvent,(_,e)=>{
            pointerDown=false; // offset changes from inertia will update follow state
        },Avalonia.Interactivity.RoutingStrategies.Direct|Avalonia.Interactivity.RoutingStrategies.Bubble,true);
        ActionStyle(latestButton,SurfaceInk);latestButton.HorizontalAlignment=HorizontalAlignment.Right;
        latestButton.MinHeight=30;latestButton.Padding=new Thickness(8,3);
        latestButton.Click+=(_,_)=>{pointerDown=false;SetFollowing(true);FollowEnd();};
        var followRow=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};
        followStatus.VerticalAlignment=VerticalAlignment.Center;followRow.Children.Add(followStatus);
        Grid.SetColumn(latestButton,1);followRow.Children.Add(latestButton);
        var historyCard=Card(historyScroll,SurfaceInk,new Thickness(10));Grid.SetRow(historyCard,1);root.Children.Add(historyCard);
        message.MinWidth=0;message.AcceptsReturn=false;message.Watermark="メッセージを入力…";message.Background=CanvasInk;message.Foreground=ForegroundInk;
        message.MinHeight=44;message.CornerRadius=new CornerRadius(12);message.Margin=new Thickness(0,0,8,0);
        message.KeyDown+=(_,e)=>{if(e.Key==Avalonia.Input.Key.Enter&&send.IsEnabled){SendMessage();e.Handled=true;}};
        var line=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};line.Children.Add(message);Grid.SetColumn(send,1);line.Children.Add(send);
        sendState.FontSize=11;sendState.Foreground=MutedInk;
        var composer=new StackPanel{Spacing=5};composer.Children.Add(followRow);composer.Children.Add(line);composer.Children.Add(sendState);
        var composerCard=Card(composer,SurfaceInk,new Thickness(10));composerCard.Margin=new Thickness(0,8,0,0);Grid.SetRow(composerCard,2);root.Children.Add(composerCard);
        var settingsHeader=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto"),Margin=new Thickness(0,0,0,12)};
        settingsHeader.Children.Add(new TextBlock{Text="設定",FontSize=24,Foreground=ForegroundInk,VerticalAlignment=VerticalAlignment.Center});
        var back=new Button{Content="チャットへ戻る"};ActionStyle(back,UserInk);Grid.SetColumn(back,1);settingsHeader.Children.Add(back);
        back.Click+=(_,_)=>ShowSettings(false);settingsPage.Children.Add(settingsHeader);
        var settingsPanel=new StackPanel{Spacing=8,Margin=new Thickness(4)};
        settingsPanel.Children.Add(Label("接続設定",18,AccentInk));
        foreach(var pair in new (string,Control)[]{("Realtime URL",url),("モデル",model),("APIキー",apiKey),("音声",voice),("システムプロンプト",instructions),("音声モード",mode)}){settingsPanel.Children.Add(Label(pair.Item1));settingsPanel.Children.Add(pair.Item2);}
        settingsPanel.Children.Add(extensions);
        settingsPanel.Children.Add(Label("表示・外部メディア設定",18,AccentInk));
        settingsPanel.Children.Add(Label("カラーテーマ"));
        var themeStatus=Label("");
        string? themePath=null;
        int themeIndex=0;
        try{
            var dir=MainActivity.Current?.FilesDir?.AbsolutePath;
            if(!string.IsNullOrEmpty(dir)){
                themePath=System.IO.Path.Combine(dir,"chat-theme.txt");
                if(System.IO.File.Exists(themePath)&&int.TryParse(System.IO.File.ReadAllText(themePath),out var saved)&&saved>=0&&saved<Palettes.Length)themeIndex=saved;
            }
        }catch(Exception){themeStatus.Text="テーマ設定を読み込めませんでした．";}
        ApplyPalette(themeIndex);
        var themeSelect=new ComboBox{ItemsSource=Palettes.Select(p=>p.Name).ToArray(),SelectedIndex=themeIndex,HorizontalAlignment=HorizontalAlignment.Stretch};
        themeSelect.SelectionChanged+=(_,_)=>{
            int index=themeSelect.SelectedIndex;if(index<0||index>=Palettes.Length)return;
            ApplyPalette(index);
            try{if(themePath!=null)System.IO.File.WriteAllText(themePath,index.ToString(System.Globalization.CultureInfo.InvariantCulture));themeStatus.Text="テーマを適用しました．";}
            catch(Exception){themeStatus.Text="テーマを適用しましたが，保存に失敗しました．";}
        };
        settingsPanel.Children.Add(themeSelect);settingsPanel.Children.Add(themeStatus);
        BuildMessageSoundSettings(settingsPanel);
        settingsPanel.Children.Add(Label("相対URLの基準（任意・絶対URLには不要）"));
        var imageBase=new TextBox{Watermark="http://kiwix.example:8080/"};
        var safeTypography=new Avalonia.Controls.CheckBox{Content="フォント互換モード（強調は色，コードは通常フォント）",IsChecked=true};
        var allowHttp=new Avalonia.Controls.CheckBox{Content="HTTPの画像・リンクを許可",IsChecked=true};
        var autoLoad=new Avalonia.Controls.CheckBox{Content="外部画像を自動読み込み",IsChecked=false};
        bool legacyIgnore=false;
        var markdownStatus=Label("");
        string? preferencePath=null;
        try {
            var dir=MainActivity.Current?.FilesDir?.AbsolutePath;
            if(!string.IsNullOrEmpty(dir)){
                preferencePath=System.IO.Path.Combine(dir,"markdown-display.txt");
                if(System.IO.File.Exists(preferencePath)){
                    var lines=System.IO.File.ReadAllLines(preferencePath);
                    if(lines.Length>0)imageBase.Text=lines[0];
                    if(lines.Length>1)safeTypography.IsChecked=lines[1]!="false";
                    if(lines.Length>2)legacyIgnore=lines[2]=="true";
                    if(lines.Length>3)allowHttp.IsChecked=lines[3]!="false";
                    if(lines.Length>4)autoLoad.IsChecked=lines[4]=="true";
                }
            }
        }catch(Exception){markdownStatus.Text="表示設定を読み込めませんでした．";}
        MarkdownBubble.ImageBase=MarkdownImage.ParseBase(imageBase.Text);
        MarkdownBubble.SafeTypography=safeTypography.IsChecked==true;
        MarkdownImage.AllowHttp=allowHttp.IsChecked==true;MarkdownImage.AutoLoad=autoLoad.IsChecked==true;
        try{MarkdownImage.InitializeTrust(preferencePath==null?null:System.IO.Path.Combine(System.IO.Path.GetDirectoryName(preferencePath)!,"media-trusted-origins.txt"),legacyIgnore?MarkdownBubble.ImageBase:null);}
        catch(Exception){markdownStatus.Text="証明書の許可リストを読み込めませんでした．";}
        settingsPanel.Children.Add(imageBase);settingsPanel.Children.Add(safeTypography);
        settingsPanel.Children.Add(allowHttp);settingsPanel.Children.Add(autoLoad);
        settingsPanel.Children.Add(Label("HTTP通信は暗号化されません．画像の自動読み込みは外部サーバーへの通信を伴います．",12,WaitingInk));
        var trustedLabel=Label(MarkdownImage.TrustSummary(),12,WaitingInk);
        refreshTrust=()=>trustedLabel.Text=MarkdownImage.TrustSummary();
        settingsPanel.Children.Add(trustedLabel);
        var clearTrust=new Button{Content="証明書検証の省略許可をすべて解除"};ActionStyle(clearTrust,SurfaceInk);
        clearTrust.Click+=(_,_)=>{try{MarkdownImage.ClearTrust();markdownStatus.Text="許可を解除しました．";}catch(Exception){markdownStatus.Text="許可の保存に失敗しました．再起動前に再試行してください．";}refreshTrust?.Invoke();};
        settingsPanel.Children.Add(clearTrust);
        settingsPanel.Children.Add(Label("TLSエラー時のみ画像の吹き出しからサーバーを許可できます．Realtime APIや外部プレーヤーには適用しません．",12,WaitingInk));
        var saveDisplay=new Button{Content="Markdown表示設定を適用"};ActionStyle(saveDisplay,SurfaceInk);
        saveDisplay.Click+=(_,_)=>{
            var value=imageBase.Text?.Trim()??"";
            var parsed=MarkdownImage.ParseBase(value);
            if(value.Length>0&&parsed==null){markdownStatus.Text="HTTP/HTTPSの基準URLを入力してください（認証情報・クエリ・フラグメントなし）．";return;}
            MarkdownBubble.ImageBase=parsed;MarkdownBubble.SafeTypography=safeTypography.IsChecked==true;
            MarkdownImage.AllowHttp=allowHttp.IsChecked==true;MarkdownImage.AutoLoad=autoLoad.IsChecked==true;
            try{
                if(preferencePath!=null)System.IO.File.WriteAllLines(preferencePath,new[]{parsed?.AbsoluteUri??"",MarkdownBubble.SafeTypography?"true":"false","false",MarkdownImage.AllowHttp?"true":"false",MarkdownImage.AutoLoad?"true":"false"});
                markdownStatus.Text="適用しました．画像の読み込みは設定に従います．";
            }catch(Exception){markdownStatus.Text="適用しましたが，設定の保存に失敗しました．";}
            rendered.Clear();bubbles.Children.Clear();RefreshHistory();
        };
        settingsPanel.Children.Add(saveDisplay);settingsPanel.Children.Add(markdownStatus);
        var preview=new Button{Content="Markdown表示テスト（画像は設定に従う）"};ActionStyle(preview,SurfaceInk);
        preview.Click+=(_,_)=>{AddHistory("Markdownテスト",MarkdownBubble.Preview);RefreshHistory();ShowSettings(false);pointerDown=false;SetFollowing(true);FollowEnd();};settingsPanel.Children.Add(preview);settingsPanel.Children.Add(Label("音声診断",18,AccentInk));settingsPanel.Children.Add(tone);settingsPanel.Children.Add(Label("出力テスト：接続中・マイクOFF・応答・再生中でない状態．"));audioDetails.FontSize=11;audioDetails.Foreground=MutedInk;settingsPanel.Children.Add(audioDetails);
        var settingsScroll=new ScrollViewer{Content=settingsPanel,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
        Grid.SetRow(settingsScroll,1);settingsPage.Children.Add(settingsScroll);
        var pages=new Grid();pages.Children.Add(root);pages.Children.Add(settingsPage);Content=pages;
        // Android <= 14: AdjustResize handles non-edge-to-edge windows. Android 15+
        // may force edge-to-edge, in which case Avalonia's automatic safe area
        // covers system bars but not the IME. OccludedRect is in logical units
        // and AndroidInsetsManager already subtracts the navigation bar inset.
        // Reuse the existing 100 ms UI timer to observe final/animated insets.
        // Do not change UserControl.Padding (Avalonia owns its safe area).
        bool keyboardWasOpen=false;
        double keyboardMargin=0;
        void UpdateKeyboardLayout()
        {
            var top=TopLevel.GetTopLevel(this);
            var pane=top?.InputPane;
            if(pane==null)return;
            var height=pane.OccludedRect.Height;
            bool open=pane.State==Avalonia.Controls.Platform.InputPaneState.Open||height>1;
            double bottom=top?.InsetsManager?.DisplayEdgeToEdge==true&&open&&double.IsFinite(height)
                ?Math.Max(0,height):0;
            bool changed=Math.Abs(bottom-keyboardMargin)>0.5||open!=keyboardWasOpen;
            if(!changed)return;
            keyboardMargin=bottom;keyboardWasOpen=open;
            pages.Margin=new Thickness(0,0,0,bottom);
            // Keep the composer visible even in landscape/small windows.
            // The conversation controls return when the IME closes.
            header.IsVisible=!open;
            followRow.IsVisible=!open;
            if(chatVisible)FollowEnd();
            else Dispatcher.UIThread.Post(()=>{
                if(!chatVisible&&TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused)
                    focused.BringIntoView();
            },DispatcherPriority.Background);
        }
        timer.Tick+=(_,_)=>UpdateKeyboardLayout();

    }
    void RefreshHistory()
    {
        // Keep completed bubbles intact. Coalesce streaming AST rebuilds to at most 4 Hz.
        var snapshot=engine?.ResponseSnapshot;
        while(rendered.Count>history.Count){rendered.RemoveAt(rendered.Count-1);bubbles.Children.RemoveAt(bubbles.Children.Count-1);}
        for(int i=0;i<history.Count;i++){
            var entry=history[i];bool ai=entry.Role=="AI",preview=entry.Role=="Markdownテスト";
            bool streaming=ai&&i==assistantIndex&&snapshot is { Completed:false }&&
                !string.IsNullOrEmpty(snapshot.ResponseId)&&lastResponse==snapshot.Epoch+":"+snapshot.ResponseId;
            if(i<rendered.Count&&rendered[i].Role==entry.Role&&rendered[i].Text==entry.Text&&rendered[i].Streaming==streaming)continue;
            if(streaming&&i<rendered.Count&&rendered[i].Role==entry.Role&&rendered[i].Streaming&&
                Environment.TickCount64-lastMarkdownRender<250)continue;
            Control contentBody;
            if(ai||preview){contentBody=MarkdownBubble.Render(entry.Text,streaming);if(streaming)lastMarkdownRender=Environment.TickCount64;}
            else {var text=MarkdownBubble.Plain(entry.Text,15,ForegroundInk);text.LineHeight=21;contentBody=text;}
            if(i<rendered.Count&&rendered[i].Role==entry.Role){
                var existing=rendered[i].Body;existing.Child=contentBody;
                rendered[i]=(entry.Role,entry.Text,streaming,existing);continue;
            }
            var body=new Border{Child=contentBody};
            var content=new StackPanel{Spacing=4};content.Children.Add(Label(preview?"MARKDOWN PREVIEW":ai?"VOICEENGINE":"YOU",10,ai||preview?AccentInk:ForegroundInk));content.Children.Add(body);
            var bubble=Card(content,ai||preview?AiInk:UserInk,new Thickness(12,9),16);
            bubble.HorizontalAlignment=ai||preview?HorizontalAlignment.Left:HorizontalAlignment.Right;
            bubble.Margin=ai||preview?new Thickness(0,0,24,0):new Thickness(24,0,0,0);
            // Stretch rich assistant messages to the available viewport, not the
            // intrinsic width of code blocks or remote images.
            if(ai||preview)bubble.HorizontalAlignment=HorizontalAlignment.Stretch;
            if(i<rendered.Count){rendered[i]=(entry.Role,entry.Text,streaming,body);bubbles.Children[i]=bubble;}else{rendered.Add((entry.Role,entry.Text,streaming,body));bubbles.Children.Add(bubble);}
        }
        clearButton.IsEnabled=history.Count>0;
        if(pendingMessageSound){pendingMessageSound=false;TryPlayMessageSound();}
        // ScrollChanged handles actual extent changes; no scroll on every text update.
    }
    partial void UpdateVisualState()
    {
        bool connected=engine?.Connected==true;
        if(clearConfirmUntil!=0&&Environment.TickCount64>=clearConfirmUntil)ResetClearConfirmation();
        if(!CanPlayMessageSound())StopMessageSound();
        if(engine==null&&rendered.Any(x=>x.Streaming))RefreshHistory();
        stateDot.Background=connected?AccentInk:busy?WaitingInk:MutedInk;
        voiceState.Text=connected?(engine!.MicMuted?"MIC OFF":engine.PlaybackActive?"PLAYING":"MIC ON"):"OFFLINE";
    }
}
