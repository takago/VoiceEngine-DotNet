using Avalonia.Controls;
using Avalonia.Threading;
using Button = Avalonia.Controls.Button;
using CheckBox = Avalonia.Controls.CheckBox;
using StackPanel = Avalonia.Controls.StackPanel;
using MediaPlayer = global::Android.Media.MediaPlayer;

namespace VoiceEngine.Chat;

public sealed partial class ChatView
{
    bool messageSoundEnabled=true, soundWithLiveMic=false, pendingMessageSound;
    long lastMessageSound;
    MediaPlayer? messagePlayer;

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
        history.Clear();rendered.Clear();bubbles.Children.Clear();
        pendingMessageSound=false;clearButton.IsEnabled=false;
        pointerDown=false;SetFollowing(true);
        sendState.Text="表示履歴を消去しました．会話の文脈は維持されます．";
    }
    partial void OnHistoryAdded(string role)
    {
        // One cue per newly observed message (coalesce arrivals in a single UI tick).
        // Streaming updates, image completion and theme changes are not new messages.
        if(role!="Markdownテスト")pendingMessageSound=true;
    }
    bool CanPlayMessageSound()=>messageSoundEnabled&&!busy&&
        (engine==null||engine.MicMuted||soundWithLiveMic);
    partial void OnSuspending(){pendingMessageSound=false;StopMessageSound();}
    void StopMessageSound()
    {
        var player=messagePlayer;messagePlayer=null;
        if(player==null)return;
        try{player.Release();}catch(Exception){}
        try{player.Dispose();}catch(Exception){}
    }
    bool TryPlayMessageSound()
    {
        if(!CanPlayMessageSound()||Environment.TickCount64-lastMessageSound<120)return false;
        var activity=MainActivity.Current;
        if(activity==null)return false;
        try{
            StopMessageSound();
            int id=activity.Resources?.GetIdentifier("chat_pop","raw",activity.PackageName)??0;
            if(id==0)return false;
            var player=MediaPlayer.Create(activity,id);
            if(player==null)return false;
            messagePlayer=player;
            player.Completion+=(_,_)=>Dispatcher.UIThread.Post(()=>{
                if(ReferenceEquals(messagePlayer,player))StopMessageSound();
            });
            player.SetVolume(0.55f,0.55f);
            player.Start();lastMessageSound=Environment.TickCount64;return true;
        }catch(Exception){StopMessageSound();return false;}
    }
    void BuildMessageSoundSettings(StackPanel panel)
    {
        panel.Children.Add(Label("メッセージ通知音",16,AccentInk));
        string? path=null;
        var feedback=Label("");
        try{
            var dir=MainActivity.Current?.FilesDir?.AbsolutePath;
            if(!string.IsNullOrEmpty(dir)){
                path=System.IO.Path.Combine(dir,"chat-sound.txt");
                if(System.IO.File.Exists(path)){
                    var lines=System.IO.File.ReadAllLines(path);
                    if(lines.Length>0)messageSoundEnabled=lines[0]!="false";
                    if(lines.Length>1)soundWithLiveMic=lines[1]=="true";
                }
            }
        }catch(Exception){feedback.Text="通知音設定の読み込みに失敗しました．";}
        var enabled=new CheckBox{Content="新着メッセージで通知音を鳴らす",IsChecked=messageSoundEnabled};
        var liveMic=new CheckBox{Content="マイクON中も鳴らす（エコー注意）",IsChecked=soundWithLiveMic,IsEnabled=messageSoundEnabled};
        void Save(){
            messageSoundEnabled=enabled.IsChecked==true;soundWithLiveMic=liveMic.IsChecked==true;
            liveMic.IsEnabled=messageSoundEnabled;
            if(!CanPlayMessageSound())StopMessageSound();
            try{if(path!=null)System.IO.File.WriteAllLines(path,new[]{messageSoundEnabled?"true":"false",soundWithLiveMic?"true":"false"});feedback.Text="通知音設定を適用しました．";}
            catch(Exception){feedback.Text="適用しましたが，保存できませんでした．";}
        }
        enabled.PropertyChanged+=(_,e)=>{if(e.Property==Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)Save();};
        liveMic.PropertyChanged+=(_,e)=>{if(e.Property==Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)Save();};
        panel.Children.Add(enabled);panel.Children.Add(liveMic);
        panel.Children.Add(Label("初期状態ではマイクON中は無音です．許可すると音声認識に回り込む場合があります．",12,WaitingInk));
        var test=new Button{Content="通知音を試す"};ActionStyle(test,SurfaceInk);
        test.Click+=(_,_)=>feedback.Text=TryPlayMessageSound()?"通知音を再生しました．":"通知音OFF・接続処理中・マイクONの設定，または端末の音声出力を確認してください．";
        panel.Children.Add(test);panel.Children.Add(feedback);
    }
}
