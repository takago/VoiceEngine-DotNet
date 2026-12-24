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
            path=ChatLocalSettings.PathFor("chat-sound.txt");
            var lines=ChatLocalSettings.ReadLines(path);
            if(lines.Length>0)messageSoundEnabled=lines[0]!="false";
            if(lines.Length>1)soundWithLiveMic=lines[1]=="true";
        }catch(Exception){feedback.Text="通知音設定の読み込みに失敗しました．";}
        var enabled=new CheckBox{Content="新着メッセージで通知音を鳴らす",IsChecked=messageSoundEnabled};
        var liveMic=new CheckBox{Content="マイクON中も鳴らす（エコー注意）",IsChecked=soundWithLiveMic,IsEnabled=messageSoundEnabled};
        void Save(){
            messageSoundEnabled=enabled.IsChecked==true;soundWithLiveMic=liveMic.IsChecked==true;
            liveMic.IsEnabled=messageSoundEnabled;
            if(!CanPlayMessageSound())StopMessageSound();
            try{ChatLocalSettings.WriteLines(path,new[]{messageSoundEnabled?"true":"false",soundWithLiveMic?"true":"false"});feedback.Text="通知音設定を適用しました．";}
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
