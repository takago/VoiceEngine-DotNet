using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Grid = Avalonia.Controls.Grid;
using Border = Avalonia.Controls.Border;
using Button = Avalonia.Controls.Button;
using Control = Avalonia.Controls.Control;
using TextBlock = Avalonia.Controls.TextBlock;
using StackPanel = Avalonia.Controls.StackPanel;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace VoiceEngine.Chat;

public sealed partial class ChatView
{
    // History projection, streaming throttling, scroll following and local clear.
    readonly StackPanel bubbles=new(){Spacing=10};
    readonly List<(string Role,string Text,bool Streaming,Border Body)> rendered=new();
    readonly Button latestButton=new(){Content="最新へ"};
    readonly Button clearButton=new(){Content="クリア",IsEnabled=false};
    long clearConfirmUntil;
    readonly TextBlock followStatus=new(){Text="自動追従中",FontSize=11,Foreground=MutedInk};
    const double BottomTolerance=12;
    bool scrollQueued,chatVisible=true,following=true,pointerDown;
    long lastMarkdownRender, displayedVersion=-1;
    bool displayedStreaming, deferredRender;

    partial void OnHistoryTrimmed()
    {
        if(rendered.Count==0)return;
        rendered.RemoveAt(0);bubbles.Children.RemoveAt(0);
    }
    void InvalidateHistoryPresentation()
    {
        displayedVersion=-1;displayedStreaming=false;deferredRender=false;
        rendered.Clear();bubbles.Children.Clear();
    }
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

    Grid ConfigureHistoryScroll()
    {
        historyScroll.Content=bubbles;historyScroll.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        historyScroll.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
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
        return followRow;
    }

    void RefreshHistory()
    {
        // Keep completed bubbles intact. Coalesce streaming AST rebuilds to at most 4 Hz.
        var snapshot=engine?.ResponseSnapshot;
        bool activeStreaming=assistantIndex>=0&&assistantIndex<history.Count&&snapshot is { Completed:false }&&
            !string.IsNullOrEmpty(snapshot.ResponseId)&&lastResponse==snapshot.Epoch+":"+snapshot.ResponseId;
        if(displayedVersion==history.Version&&displayedStreaming==activeStreaming&&!deferredRender)return;
        deferredRender=false;
        while(rendered.Count>history.Count){rendered.RemoveAt(rendered.Count-1);bubbles.Children.RemoveAt(bubbles.Children.Count-1);}
        for(int i=0;i<history.Count;i++){
            var entry=history[i];bool ai=entry.Role=="AI",preview=entry.Role=="Markdownテスト";
            bool streaming=ai&&i==assistantIndex&&activeStreaming;
            if(i<rendered.Count&&rendered[i].Role==entry.Role&&rendered[i].Text==entry.Text&&rendered[i].Streaming==streaming)continue;
            if(streaming&&i<rendered.Count&&rendered[i].Role==entry.Role&&rendered[i].Streaming&&
                Environment.TickCount64-lastMarkdownRender<250){deferredRender=true;continue;}
            Control contentBody;
            if(ai||preview){contentBody=MarkdownBubble.Render(entry.Text,streaming,OpenAudioLink);if(streaming)lastMarkdownRender=Environment.TickCount64;}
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
        displayedVersion=history.Version;displayedStreaming=activeStreaming;
        clearButton.IsEnabled=history.Count>0;
        if(pendingMessageSound){pendingMessageSound=false;TryPlayMessageSound();}
        // ScrollChanged handles actual extent changes; no scroll on every text update.
    }

    // Clear the visible local history, not the server-side conversation.
    void ResetClearConfirmation()
    {
        clearConfirmUntil=0;clearButton.Content="クリア";
        if(sendState.Text=="もう一度押すと表示履歴を消去します（会話接続は維持）．")sendState.Text="履歴消去を取り消しました．";
    }
    void RequestHistoryClear()
    {
        if(history.Count==0){ResetClearConfirmation();return;}
        long now=Environment.TickCount64;
        if(clearConfirmUntil==0||now>=clearConfirmUntil){
            clearConfirmUntil=now+5000;clearButton.Content="消去する";
            sendState.Text="もう一度押すと表示履歴を消去します（会話接続は維持）．";return;
        }
        ResetClearConfirmation();
        // Suppress the current snapshot even if its streaming text grows.
        // ObserveHistory resets the sentinel on a genuinely new response ID.
        if(engine is { } e){
            lastUser=e.UserText??"";
            var snapshot=e.ResponseSnapshot;
            if(!string.IsNullOrEmpty(snapshot.ResponseId)){
                lastResponse=snapshot.Epoch+":"+snapshot.ResponseId;assistantIndex=-2;
            }else assistantIndex=-1;
        }else assistantIndex=-1;
        history.Clear();InvalidateHistoryPresentation();
        pendingMessageSound=false;clearButton.IsEnabled=false;
        pointerDown=false;SetFollowing(true);
        sendState.Text="表示履歴を消去しました．会話の文脈は維持されます．";
    }
}
