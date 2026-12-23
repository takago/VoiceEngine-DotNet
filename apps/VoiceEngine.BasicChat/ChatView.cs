using Expander = Avalonia.Controls.Expander;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Grid = Avalonia.Controls.Grid;
using CheckBox = Avalonia.Controls.CheckBox;
using Button = Avalonia.Controls.Button;
using ProgressBar = Avalonia.Controls.ProgressBar;
using Orientation = Avalonia.Layout.Orientation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using MotionAI.DotNet.UChat;
using VoiceEngine.Mobile;

namespace VoiceEngine.Chat;
public sealed partial class ChatView : UserControl
{
    readonly TextBox url=new(){Watermark="wss://…/v1/realtime"},model=new(){Watermark="Realtime model"},apiKey=new(){Watermark="API key（保存しません）",PasswordChar='●'},voice=new(){Watermark="Voice"},instructions=new(){Watermark="Instructions",Text="日本語で自然に短く応答してください．"},message=new(){Watermark="テキストで送信"};
    readonly ComboBox mode=new(){ItemsSource=new[]{"Half duplex（初期設定）","Android標準AEC（試験的）","Full duplex（イヤホン用）"},SelectedIndex=0};
    readonly CheckBox extensions=new(){Content="Gateway拡張",IsChecked=true};
    readonly Button start=new(){Content="会話を開始"},stop=new(){Content="切断"},interrupt=new(){Content="応答停止"},mute=new(){Content="マイクOFF"},send=new(){Content="送信"};
    readonly TextBlock status=new(){Text="未接続",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    readonly ProgressBar meter=new(){Minimum=0,Maximum=1};readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    UChatEngine? engine;AndroidAudio? audio;CancellationTokenSource? connecting;bool busy;int revision;
    // Imported private Realtime settings (ADB provisioning).
    UChatSettings? importedSettings;
    void LoadPrivateSettings()
    {
        try
        {
            var directory=MainActivity.Current?.FilesDir?.AbsolutePath;
            if(string.IsNullOrEmpty(directory))return;
            var path=System.IO.Path.Combine(directory,"voiceengine-import.json");
            if(!System.IO.File.Exists(path))return;
            if(new System.IO.FileInfo(path).Length>131072)throw new System.IO.IOException();
            var c=System.Text.Json.JsonSerializer.Deserialize<UChatSettings>(System.IO.File.ReadAllText(path)) ?? throw new System.IO.IOException();
            c.Endpoint();
            importedSettings=c;
            url.Text=c.Url;model.Text=c.Model;apiKey.Text=c.ApiKey;voice.Text=c.Voice;instructions.Text=c.Instructions;extensions.IsChecked=c.GatewayExtensions;
            status.Text="PCの接続設定を読み込みました．会話を開始できます．";
        }
        catch(System.Exception){status.Text="接続設定を読み込めません．手入力または再転送してください．";}
    }

    // VOICEENGINE_ANDROID_CHAT_V2
    readonly ScrollViewer historyScroll=new();
    readonly TextBlock sendState=new(){Text="接続してから入力してください．",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    readonly TextBlock audioDetails=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    readonly Button tone=new(){Content="出力テスト（1秒）"};
    readonly List<(string Role,string Text)> history=new();
    string lastUser="",lastResponse="";
    int assistantIndex=-1;
    public ChatView()
    {
        BuildLayout();
        start.Click+=async(_,_)=>await Start();stop.Click+=async(_,_)=>await Stop();
        interrupt.Click+=(_,_)=>{engine?.Interrupt();sendState.Text="応答停止を要求しました．";};
        mute.Click+=(_,_)=>{if(engine is { } e){e.MicMuted=!e.MicMuted;mute.Content=e.MicMuted?"マイクON":"マイクOFF";Buttons();}};
        send.Click+=(_,_)=>SendMessage();message.TextChanged+=(_,_)=>Buttons();
        tone.Click+=(_,_)=>{if(engine is { Connected:true,MicMuted:true,Busy:false,PlaybackActive:false }&&audio is { } a){a.RequestTestTone();sendState.Text="出力テストを要求しました．";}};
        timer.Tick+=(_,_)=>Update();timer.Start();LoadPrivateSettings();Buttons();
    }
    void AddHistory(string role,string value)
    {
        if(string.IsNullOrWhiteSpace(value))return;
        history.Add((role,value));
        if(history.Count>100){history.RemoveAt(0);if(assistantIndex>=0)assistantIndex--;}
        OnHistoryAdded(role);
    }
    partial void OnHistoryAdded(string role);
    partial void OnSuspending();
    void ObserveHistory(UChatEngine e)
    {
        var user=e.UserText;
        if(!string.IsNullOrWhiteSpace(user)&&user!=lastUser){lastUser=user;AddHistory("ユーザ（音声）",user);}
        var snapshot=e.ResponseSnapshot;
        if(!string.IsNullOrEmpty(snapshot.ResponseId)){
            string key=snapshot.Epoch+":"+snapshot.ResponseId;
            if(key!=lastResponse){lastResponse=key;assistantIndex=-1;}
            string text=snapshot.Text;
            if(!string.IsNullOrWhiteSpace(text)&&assistantIndex!=-2){
                if(assistantIndex<0){AddHistory("AI",text);assistantIndex=history.Count-1;}
                else history[assistantIndex]=("AI",text);
            }
        }
        RefreshHistory();
    }
    void SendMessage()
    {
        string text=message.Text?.Trim()??"";
        if(text.Length==0)return;
        if(engine is not { Connected:true } e){sendState.Text="未接続です．入力は保持しています．";return;}
        ObserveHistory(e);
        if(!e.SendText(text,true)){sendState.Text="まだ送信できません．応答終了後に再送してください．";return;}
        lastUser=text;
        AddHistory("ユーザ（テキスト）",text);RefreshHistory();message.Text="";
        sendState.Text="送信を受け付けました．AIの応答を待っています．";Buttons();
    }
    static StackPanel Row(params Control[] controls){var p=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};foreach(var c in controls)p.Children.Add(c);return p;}
    async Task Start(){if(busy||engine!=null)return;if(MainActivity.Current?.EnsureMicrophone()!=true){status.Text="マイク権限を許可し，もう一度開始してください．";return;}busy=true;Buttons();int myRevision=++revision;UChatEngine? e=null;AndroidAudio? a=null;connecting=new();try{bool native=mode.SelectedIndex==1;var c=(importedSettings??new UChatSettings()).WithAudioMode(mode.SelectedIndex==0?UChatAudioMode.HalfDuplex:UChatAudioMode.FullDuplex);c.Url=url.Text??"";c.Model=model.Text??"";c.ApiKey=apiKey.Text??"";c.Voice=voice.Text??"";c.Instructions=instructions.Text??"";c.GatewayExtensions=extensions.IsChecked==true;c.AecLogEvents=false;c.AecRecordWav=false;c.Endpoint();e=new UChatEngine(c);a=new AndroidAudio(e,native);var local=a;await Task.Run(local.Start);connecting.Token.ThrowIfCancellationRequested();await e.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(30),connecting.Token);if(myRevision!=revision)throw new OperationCanceledException();engine=e;audio=a;lastUser=lastResponse="";assistantIndex=-1;mute.Content="マイクOFF";sendState.Text="入力できます．";status.Text="接続中";}
        catch(Exception ex){try{if(a!=null)await Task.Run(a.Dispose);}finally{e?.Dispose();}status.Text=ex is OperationCanceledException?"接続を中止しました．":ex.GetType().Name+": 接続または音声デバイスを確認してください．";}finally{connecting?.Dispose();connecting=null;busy=false;Buttons();}}
    async Task Stop(string? reason=null){revision++;connecting?.Cancel();var a=audio;var e=engine;audio=null;engine=null;if(a==null&&e==null)return;busy=true;Buttons();try{await Task.Run(()=>{try{a?.Dispose();}finally{e?.Dispose();}});}finally{busy=false;status.Text=reason??"切断しました．";Buttons();}}
    internal void Suspend(){OnSuspending();_ = Stop();}
    void Buttons(){
        bool connected=!busy&&engine?.Connected==true;
        start.IsEnabled=!busy&&engine==null;stop.IsEnabled=busy||engine!=null;
        mute.IsEnabled=interrupt.IsEnabled=connected;
        send.IsEnabled=connected&&engine?.Busy==false&&!string.IsNullOrWhiteSpace(message.Text);
        tone.IsEnabled=connected&&engine is { MicMuted:true,Busy:false,PlaybackActive:false };
        send.Content=connected&&engine?.Busy==true?"応答待ち":"送信";
        UpdateVisualState();
    }
    partial void UpdateVisualState();
    void Update()
    {
        if(engine is { } e){
            if(audio is { } a&&!string.IsNullOrEmpty(a.Fault)){_ = Stop(a.Fault);return;}
            if(!e.Connected){_ = Stop(e.Status);return;}
            status.Text=e.PlaybackActive?"AI音声再生中":e.Busy?"AI応答待ち":e.MicMuted?"接続中・マイクOFF":"接続中・入力可能";
            audioDetails.Text=e.Status+"\n"+audio?.Description+"\n"+audio?.PlaybackStatus;
            ObserveHistory(e);
            if(sendState.Text=="送信を受け付けました．AIの応答を待っています．"&&!e.Busy)sendState.Text="次のメッセージを入力できます．";
            meter.Value=Math.Clamp((audio?.MicLevel??0)*5,0,1);
        }else meter.Value=0;
        Buttons();
    }
}
