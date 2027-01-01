using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Interactivity;
using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;
using VoiceEngine.Desktop;

namespace VoiceEngine.Tester;
public sealed partial class TesterWindow : Window
{
    readonly ComboBox input=new(){MinWidth=220},output=new(){MinWidth=220},mode=new(){ItemsSource=new[]{"aecFullDuplex","halfDuplex","fullDuplex"},SelectedIndex=0};
    readonly TextBox url=Box("Realtime URL"),model=Box("Model"),key=new(){Watermark="API key",PasswordChar='●'},voice=Box("Voice"),instructions=Box("Instructions"),ttsPath=Box("TTS設定ファイル"),message=Box("テキストを入力"),stem=Box("診断ファイルの共通stem（-mic.wavを除く）");
    readonly TextBox sensitivity=Box("0–1"),lookahead=Box("0–1000 ms"),taps=Box("128–4096"),delay=Box("20–500 ms"),vadThreshold=Box("0–1"),silence=Box("100–5000 ms");
    readonly CheckBox nearVad=new(){Content="Near-end VAD"},hold=new(){Content="DTD時の係数更新停止（試験的）"},logging=new(){Content="イベントログ"},record=new(){Content="診断録音（次の接続から）"},autoTune=new(){Content="プロファイルのVAD感度を使用"};
    readonly TextBox sttModel=Box("文字起こしモデル（空欄：Gateway既定）");
    readonly TextBlock status=Label("未接続"),metrics=Label(""),dialog=Label(""),setupText=Label("未調整"),profileText=Label("選択したデバイスの調整結果を確認していません．"),replayText=Label(""),coreStatus=Label(""),performance=Label(""),transport=Label("");
    // Only the Core's ReadingText is a permission to speak; other guidance stays neutral.
    readonly TextBlock setupReading=new(){Foreground=Avalonia.Media.Brushes.Red,FontSize=24,FontWeight=Avalonia.Media.FontWeight.Bold,TextWrapping=Avalonia.Media.TextWrapping.Wrap,Margin=new Thickness(2),IsVisible=false};
    readonly TextBlock setupDetail=Label("");
    readonly CheckBox skipProfile=new(){Content="次のAEC会話接続で保存済み調整結果を使用しない（診断用）"};
    readonly Button connect=Btn("会話に接続"),disconnect=Btn("会話を切断"),setup=Btn("音声自動調整"),refresh=Btn("デバイス更新"),retry=Btn("段階を再試行"),saveTrace=Btn("診断録音を保存"),apply=Btn("実行中に反映"),replay=Btn("WAV再現試験"),saveSettings=Btn("ローカル設定を保存"),stopReply=Btn("応答停止"),send=Btn("送信"),mute=Btn("ミュート"),pause=Btn("表示停止"),testMic=Btn("マイクテスト"),testSpeaker=Btn("スピーカーテスト"),saveDiagnostic=Btn("調整診断を保存");
    readonly ComboBox seconds=new(){ItemsSource=new[]{"0.5","1","2","5","10"},SelectedIndex=2};
    readonly WaveView[] waves={new(0,"#70DBA4"),new(1,"#73BDF1"),new(2,"#F6CC73"),new(3,"#ECA4CC")};readonly FlagsView flags=new();
    readonly TabControl tabs=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    readonly string directory=Path.GetFullPath(Environment.GetEnvironmentVariable("VOICEENGINE_TESTER_PROFILE_DIR")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VoiceEngine","aec"));
    RealtimeEngine? engine;DesktopAudio? audio;AudioMonitor? monitor;RealtimeSettings config=new();string lastProfile="",lastProfileDevice="";bool working,paused,closing,closeRequested,closeInProgress;
    readonly CancellationTokenSource closeCancellation=new();
    SessionKind session;
    bool Offline=>session is SessionKind.Preview or SessionKind.Mic or SessionKind.Speaker or SessionKind.Setup;
    SessionAccess Access=>new(session,PreviewReady,working,volumeWriteRunning,localCommandPending,closeRequested,PendingSetup!=null,previewDeviceChanged);
    readonly Process process=Process.GetCurrentProcess();
    public TesterWindow()
    {
        Title="VE App. Tester — v0.4.0";Width=1220;Height=850;MinWidth=760;MinHeight=620;
        var header=Stack(refresh,Label("入力"),input,Label("出力"),output,connect,disconnect);header.Orientation=Orientation.Horizontal;header.Spacing=8;
        tabs.Items.Add(new TabItem{Header="モニター",Content=MonitorPanel()});tabs.Items.Add(new TabItem{Header="接続・パラメータ",Content=Scroll(SettingsPanel())});tabs.Items.Add(new TabItem{Header="音声調整",Content=AudioSetupPanel()});tabs.Items.Add(new TabItem{Header="診断・再現試験",Content=Scroll(Stack(Label("録音は明示的に有効化して接続してください．最後の60秒を保存します．"),saveTrace,skipProfile,Label("この設定は次のAEC会話接続1回だけ有効です．保存ファイルは変更せず，未調整時と同じ半二重保護を維持します．"),coreStatus,eventText,Label("診断WAVの共通stemを入力してください．再現試験はネットワークに接続しません．"),stem,replay,replayText))});
        var root=new Grid{RowDefinitions=new RowDefinitions("Auto,Auto,*,Auto"),Margin=new Thickness(12)};Add(root,header,0);Add(root,status,1);Add(root,tabs,2);Add(root,performance,3);Content=root;
        refresh.Click+=async(_,_)=>await RefreshDevices();connect.Click+=async(_,_)=>await ConnectConversation();disconnect.Click+=async(_,_)=>await Stop();setup.Click+=async(_,_)=>await StartLocal(SessionKind.Setup);testMic.Click+=async(_,_)=>await StartLocal(SessionKind.Mic);testSpeaker.Click+=async(_,_)=>await StartLocal(SessionKind.Speaker);retry.Click+=(_,_)=>{if(!working&&engine?.AudioProcessing.Diagnostic?.Setup?.RetryStage()==true)ShowSetupTop();};
        send.Click+=(_,_)=>{if(engine?.SendText(message.Text??"")==true)message.Text="";};stopReply.Click+=(_,_)=>engine?.Interrupt();mute.Click+=(_,_)=>{if(engine is { } e){e.MicMuted=!e.MicMuted;mute.Content=e.MicMuted?"ミュート解除":"ミュート";}};pause.Click+=(_,_)=>{paused=!paused;pause.Content=paused?"表示再開":"表示停止";};
        apply.Click+=(_,_)=>Safe(()=>{var c=ReadConfig();if(engine==null||Offline)throw new InvalidOperationException("音声対話中のみ変更できます．");engine.AudioProcessing.RequestLiveTuning(new AudioLiveTuning(c.AecNearEndVadSensitivity,c.AecNearEndVadEnabled,c.AecHoldAdaptationOnDoubleTalk,c.AecLogEvents));status.Text="VAD・DTD・ログ設定を次の処理フレームから反映します．その他は再接続時に反映します．";});
        saveSettings.Click+=(_,_)=>Safe(SaveConfig);saveTrace.Click+=async(_,_)=>await RunBusy(()=>{if(engine?.AudioProcessing.TraceEnabled!=true)throw new InvalidOperationException("診断録音が有効ではありません．");engine.AudioProcessing.SaveConversationTrace();return "診断録音の保存処理が終了しました．保存先を確認してください．";});
        saveDiagnostic.Click+=async(_,_)=>await SaveLocalDiagnostic();
        replay.Click+=async(_,_)=>await Replay();timer.Tick+=async(_,_)=>await Tick();Opened+=(_,_)=>{LoadConfig();Refresh();timer.Start();};
        BindAudioControls();
        Closing+=async(_,e)=>{if(closing)return;e.Cancel=true;closeRequested=true;closeCancellation.Cancel();status.Text="終了処理中…";Buttons();await FinishCloseIfReady();};
    }
    static TextBox Box(string hint)=>new(){Watermark=hint,MinWidth=100};static Button Btn(string text)=>new(){Content=text};static TextBlock Label(string text)=>new(){Text=text,TextWrapping=Avalonia.Media.TextWrapping.Wrap,Margin=new Thickness(2)};
    static StackPanel Stack(params Control[] controls){var p=new StackPanel{Spacing=7};foreach(var c in controls)p.Children.Add(c);return p;}
    static ScrollViewer Scroll(Control c)=>new(){Content=c,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};
    static void Add(Grid g,Control c,int row){Grid.SetRow(c,row);g.Children.Add(c);}
    Control MonitorPanel(){var g=new Grid{RowDefinitions=new RowDefinitions("Auto,*,*,*,*,Auto,Auto,100,Auto"),Margin=new Thickness(4)};var bar=Stack(Label("最大表示秒数"),seconds,pause,mute,stopReply);bar.Orientation=Orientation.Horizontal;Add(g,bar,0);for(int i=0;i<4;i++){var r=new Grid{ColumnDefinitions=new ColumnDefinitions("205,*")};r.Children.Add(waveLabels[i]);Grid.SetColumn(waves[i],1);r.Children.Add(waves[i]);Add(g,r,i+1);}var timeline=new Grid{ColumnDefinitions=new ColumnDefinitions("205,*")};timeline.Children.Add(FlagsView.CreateLegend());Grid.SetColumn(flags,1);timeline.Children.Add(flags);Add(g,timeline,5);Add(g,Stack(timeAxis,metrics,transport),6);dialogScroll.Content=dialog;Add(g,dialogScroll,7);var msg=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};msg.Children.Add(message);Grid.SetColumn(send,1);msg.Children.Add(send);Add(g,msg,8);return g;}
    Control SettingsPanel()=>Stack(Label("接続先・認証（APIキーは非表示）"),url,model,key,voice,instructions,sttModel,Label("音声モード"),mode,autoTune,nearVad,hold,logging,record,Label("Near-end VAD感度"),sensitivity,Label("先読み ms（既定200・再接続）"),lookahead,Label("AEC taps（再接続・再調整が必要な場合あり）"),taps,Label("最大遅延 ms（再接続・再調整が必要な場合あり）"),delay,Label("サーバVAD閾値（再接続）"),vadThreshold,Label("サーバVAD無音判定 ms（再接続）"),silence,Label("TTS設定ファイル"),ttsPath,apply,activeTuning,saveSettings,Label("既存のMotionAI設定は変更しません．保存先は settings.local.json です．"));
    void LoadConfig(){try{string path=File.Exists("settings.local.json")?"settings.local.json":"settings.json";if(File.Exists(path)){using var doc=JsonDocument.Parse(File.ReadAllText(path));var root=doc.RootElement;if(root.TryGetProperty("chat",out var c))root=c;config=root.Deserialize<RealtimeSettings>()??new();}}catch{status.Text="設定ファイルを読み込めません．";}url.Text=config.Url;model.Text=config.Model;key.Text=config.ApiKey;voice.Text=config.Voice;instructions.Text=config.Instructions;mode.SelectedItem=config.ClientInternal.AudioMode;autoTune.IsChecked=config.AecAutoTune;nearVad.IsChecked=config.AecNearEndVadEnabled;hold.IsChecked=config.AecHoldAdaptationOnDoubleTalk;logging.IsChecked=config.AecLogEvents;record.IsChecked=config.AecRecordWav;sttModel.Text=config.TranscriptionModel;sensitivity.Text=F(config.AecNearEndVadSensitivity);lookahead.Text=F(config.AecOnsetLookaheadMs);taps.Text=F(config.AecTaps);delay.Text=F(config.AecMaxDelayMs);vadThreshold.Text=F(config.VadThreshold);silence.Text=F(config.SilenceDurationMs);ttsPath.Text=Path.GetFullPath("audio-setup-tts.json");}
    static string F(object x)=>Convert.ToString(x,CultureInfo.InvariantCulture)??"";
    static int Int(TextBox b)=>int.Parse(b.Text??"",CultureInfo.InvariantCulture);static float Float(TextBox b)=>float.Parse(b.Text??"",CultureInfo.InvariantCulture);
    RealtimeSettings ReadConfig(){var c=config.WithAudioMode(config.AudioMode);c.Url=url.Text??"";c.Model=model.Text??"";c.ApiKey=key.Text??"";c.Voice=voice.Text??"";c.Instructions=instructions.Text??"";c.ClientInternal.AudioMode=(string?)mode.SelectedItem??"aecFullDuplex";c.AecAutoTune=autoTune.IsChecked==true;c.AecNearEndVadEnabled=nearVad.IsChecked==true;c.AecHoldAdaptationOnDoubleTalk=hold.IsChecked==true;c.AecLogEvents=logging.IsChecked==true;c.AecRecordWav=record.IsChecked==true;c.TranscriptionModel=sttModel.Text?.Trim()??"";c.AecNearEndVadSensitivity=Float(sensitivity);c.AecOnsetLookaheadMs=Int(lookahead);c.AecTaps=Int(taps);c.AecMaxDelayMs=Int(delay);c.VadThreshold=Float(vadThreshold);c.SilenceDurationMs=Int(silence);if(!float.IsFinite(c.AecNearEndVadSensitivity)||c.AecNearEndVadSensitivity<0||c.AecNearEndVadSensitivity>1||c.AecOnsetLookaheadMs<0||c.AecOnsetLookaheadMs>1000||c.AecOnsetLookaheadMs%10!=0||c.AecTaps<128||c.AecTaps>4096||c.AecMaxDelayMs<20||c.AecMaxDelayMs>500)throw new FormatException("AEC設定の範囲外");return c;}
    void SaveConfig(){var c=ReadConfig();var p=Path.GetFullPath("settings.local.json");var tmp=p+"."+Guid.NewGuid().ToString("N")+".tmp";try{var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write};if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;using(var stream=new FileStream(tmp,options))JsonSerializer.Serialize(stream,c,new JsonSerializerOptions{WriteIndented=true});File.Move(tmp,p,true);status.Text="settings.local.json に保存しました．";}finally{if(File.Exists(tmp))File.Delete(tmp);}}
    void Refresh(){if(engine!=null||working)return;Safe(()=>{var d=DesktopAudio.Devices();var ins=d.Where(x=>x.InputChannels>0).ToArray();var outs=d.Where(x=>x.OutputChannels>0).ToArray();input.ItemsSource=ins;output.ItemsSource=outs;var selected=PulseAudioVolume.SelectInitial(d,OperatingSystem.IsLinux());input.SelectedItem=selected.Input;output.SelectedItem=selected.Output;status.Text=$"デバイス {ins.Length} 入力 / {outs.Length} 出力";});}
    void Safe(Action action){try{action();}catch(Exception ex){status.Text=Error(ex);}}
    static string Error(Exception ex)=>ex is DllNotFoundException?"PortAudioが見つかりません（libportaudio2 / portaudio.dll）．":ex is FormatException?"設定またはデータ形式を確認してください．":ex is InvalidOperationException||ex is IOException?ex.GetType().Name+": "+(ex.Message.Length<250&&!ex.Message.Contains("://")?ex.Message:"処理を完了できません．"):ex.GetType().Name+": 処理を完了できません．";
    async Task RefreshDevices(){
        if(!Access.SwitchDevice)return;
        if(PreviewReady&&!await Stop(keepDiagnostic:true))return;
        if(!Access.Idle)return;
        previewRetryRequired=false;previewDeviceChanged=false;Refresh();
    }
    async Task ConnectConversation(){
        if(!Access.SwitchDevice)return;
        if(PreviewReady&&!await Stop(keepDiagnostic:true))return;
        if(Access.Idle)await Start(SessionKind.Conversation);
    }
    async Task FinishCloseIfReady(){
        if(!closeRequested||closeInProgress||working||volumeWriteRunning||localCommandPending)return;
        closeInProgress=true;timer.Stop();
        try{await Stop();ForgetLocalDiagnostic();}
        catch(Exception ex){status.Text=Error(ex);}
        finally{closing=true;closeCancellation.Dispose();process.Dispose();Close();}
    }
    async Task Start(SessionKind kind){
        if(!Access.Idle||engine!=null)return;
        bool calibration=kind!=SessionKind.Conversation,preview=kind==SessionKind.Preview,deviceStarted=false;
        working=true;Buttons();RealtimeEngine? e=null;DesktopAudio? a=null;
        try{
            if(calibration){
                if(!preview){ClearResultComparison();ForgetLocalDiagnostic();ClearSetupReading();setupText.Text="音声デバイスを開始しています．";}
                ClearSetupWaves();
            }
            // Raw local level/mic/speaker tests do not depend on Realtime or AEC form fields.
            var c=calibration&&kind!=SessionKind.Setup?new RealtimeSettings():ReadConfig();
            if(calibration)c=c.WithAudioMode(RealtimeAudioMode.AecFullDuplex);else c.Endpoint();
            var i=input.SelectedItem as DesktopDevice??throw new InvalidOperationException("入力デバイスを選択してください．");
            var o=output.SelectedItem as DesktopDevice??throw new InvalidOperationException("出力デバイスを選択してください．");
            if(!i.Host.Equals(o.Host,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("入力と出力は同じHost APIのデバイスを選択してください．");
            string tts=ttsPath.Text??"";
            if(OperatingSystem.IsWindows())Directory.CreateDirectory(directory);else {Directory.CreateDirectory(directory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);File.SetUnixFileMode(directory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);}
            var mon=new AudioMonitor();e=new RealtimeEngine(c);e.AudioProcessing.Monitor=mon;if(calibration)e.AudioProcessing.Diagnostic=new AudioDiagnostic();a=new DesktopAudio(e);var localA=a;
            bool bypass=!calibration&&c.AudioMode==RealtimeAudioMode.AecFullDuplex&&skipProfile.IsChecked==true;
            await Task.Run(()=>localA.Start(i.Index,o.Index,directory,bypass));deviceStarted=true;
            closeCancellation.Token.ThrowIfCancellationRequested();
            if(calibration){var diag=e.AudioProcessing.Diagnostic!;if(kind==SessionKind.Setup)diag.BeginSetup(tts,c,true);else if(!preview&&!diag.Start(DiagnosticKind(kind)))throw new InvalidOperationException("診断開始失敗");}
            else {var connectTask=e.ConnectAsync();try{await connectTask.WaitAsync(TimeSpan.FromSeconds(30),closeCancellation.Token);}catch(OperationCanceledException) when(closeRequested){throw;}catch{throw new InvalidOperationException("Realtime接続に失敗しました．URL・モデル・認証・ネットワークを確認してください．");}}
            closeCancellation.Token.ThrowIfCancellationRequested();
            // Publish ownership only after the device and connection have started.
            var profile=a.ProfilePath;
            ClearMonitorView();if(!calibration)ClearSetupWaves();
            engine=e;audio=a;monitor=mon;session=kind;micAutoPlayPending=kind==SessionKind.Mic;
            lastProfile=profile;lastProfileDevice=a.DeviceDescription;RefreshProfileSummary();
            if(bypass)skipProfile.IsChecked=false;
            status.Text=(calibration?"ローカル音声（会話未接続） | ":"会話接続中 | ")+a.DeviceDescription;
            paused=false;pause.Content="表示停止";mute.Content="ミュート";
        }catch(Exception ex){
            string failure=closeRequested?"終了要求により開始を中止しました．":Error(ex);
            try{await ReleaseSession(a,e,false);}catch(Exception cleanup){failure+="\n解放: "+Error(cleanup);}
            engine=null;audio=null;session=SessionKind.None;micAutoPlayPending=false;
            if(calibration&&(preview||!deviceStarted))previewRetryRequired=true;
            status.Text=failure;if(calibration)setupText.Text=failure;
        }finally{working=false;Buttons();}
    }
    static async Task ReleaseSession(DesktopAudio? a,RealtimeEngine? e,bool retainSetup)
    {
        try{
            await Task.Run(()=>{
                try{if(retainSetup)a?.DisposeKeepingFinishedSetup();else a?.Dispose();}
                finally{e?.Dispose();}
            });
        }finally{
            // Dispose requests cancellation; Completion represents the actual transport exit.
            if(e!=null)try{await e.Completion.WaitAsync(TimeSpan.FromSeconds(5));}
            catch(TimeoutException){throw new InvalidOperationException("Realtime通信の終了を確認できませんでした．");}
        }
    }
    async Task<bool> Stop(string? localResult=null,bool keepDiagnostic=false){
        if(working)return false;
        bool wasOffline=Offline;
        var a=audio;var e=engine;var d=e?.AudioProcessing.Diagnostic;
        working=true;Buttons();
        try{
            if(wasOffline){
                if(localResult!=null){ClearSetupReading();setupText.Text=localResult;}
                if(monitor is { } m)UpdateSetupWaves(m);
                setupWaveTime.Text+=" | 停止時の波形";
            }
        }catch(Exception ex){status.Text=Error(ex);}
        audio=null;engine=null;micAutoPlayPending=false;
        try{
            await ReleaseSession(a,e,keepDiagnostic&&d?.Setup is { Busy:false });
            if(wasOffline&&keepDiagnostic)RetainLocalDiagnostic(d);
            if(PendingSetup!=null)tabs.SelectedIndex=2;
            RefreshProfileSummary();
            status.Text=wasOffline?"会話未接続・ローカル音声停止":"会話未接続";
            return true;
        }catch(Exception ex){
            try{d?.CloseSetup();}catch(Exception){}
            if(wasOffline)previewRetryRequired=true;
            status.Text=Error(ex);if(wasOffline)setupText.Text=status.Text;
            return false;
        }finally{session=SessionKind.None;working=false;Buttons();}
    }
    async Task RunBusy(Func<string> action){if(working||closeRequested)return;working=true;Buttons();try{status.Text=await Task.Run(action);}catch(Exception ex){status.Text=Error(ex);}finally{working=false;Buttons();}}
    async Task Replay(){if(!Access.Idle)return;working=true;Buttons();try{var c=ReadConfig();string path=stem.Text?.Trim()??"";if(path.EndsWith("-mic.wav",StringComparison.OrdinalIgnoreCase))path=path[..^8];if(path.Length==0)throw new InvalidOperationException("診断ファイルstemを指定してください．");var m=new AudioMonitor();monitor=m;ClearMonitorView();paused=false;pause.Content="表示停止";string dest=path+"-replay-"+DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")+".wav";replayText.Text=await Task.Run(()=>TraceReplay.Run(path,dest,c,m,closeCancellation.Token));}catch(Exception ex){replayText.Text=Error(ex);}finally{working=false;Buttons();}}
    void Buttons(){
        var access=Access;
        replay.IsEnabled=access.Idle;
        skipProfile.IsEnabled=connect.IsEnabled=refresh.IsEnabled=input.IsEnabled=output.IsEnabled=access.SwitchDevice;
        disconnect.IsEnabled=!working&&!closeRequested&&engine!=null&&!Offline;
        saveTrace.IsEnabled=!working&&!closeRequested&&engine?.AudioProcessing.TraceEnabled==true;
        apply.IsEnabled=!working&&!closeRequested&&engine?.AudioProcessing.Mode==RealtimeAudioMode.AecFullDuplex&&!Offline;
        retry.IsEnabled=!working&&!closeRequested&&engine?.AudioProcessing.Diagnostic?.Setup?.CanRetryStage==true;
        saveDiagnostic.IsEnabled=!working&&!volumeWriteRunning&&!localCommandPending&&!closeRequested&&CanSaveLocalDiagnostic;
        send.IsEnabled=stopReply.IsEnabled=mute.IsEnabled=!working&&!closeRequested&&engine?.Connected==true;
        saveSettings.IsEnabled=!working&&!closeRequested;
        UpdateAudioControlButtons(access);
    }
    void ClearSetupReading(){setupReading.IsVisible=false;setupReading.Text="";setupDetail.Text="";}
    void UpdateSetupView(AudioDiagnostic d)
    {
        if(d.Setup is { } s){
            setupText.Text=$"{s.Heading}\n{s.Instruction}";
            string reading=s.ReadingText;
            setupReading.Text=reading;
            setupReading.IsVisible=!string.IsNullOrEmpty(reading);
            setupDetail.Text=$"{s.Timer}  {s.Progress}\n{s.Meter}\n{s.Report}";
        }else{
            ClearSetupReading();
            setupText.Text=$"{d.Instruction}\n{d.Timer} | {d.Meter}\n{d.Status}";
        }
    }
    async Task Tick(){
        try{await Update();}
        catch(Exception ex){
            string fault="Tester表示: "+Error(ex);status.Text=fault;
            if(Offline)previewRetryRequired=true;
            if(engine!=null&&!working)await StopAfterFault(fault,Offline);
            else if(!working){previewRetryRequired=true;setupText.Text=fault;}
        }
    }
    async Task Update(){
        if(closeRequested){await FinishCloseIfReady();return;}
        Buttons();
        if(audio is { } a&&!string.IsNullOrEmpty(a.Fault)&&!working){
            string fault=a.Fault;bool local=Offline;
            if(local)previewRetryRequired=true;
            await StopAfterFault(fault,local);return;
        }
        if(engine is { } e){
            coreStatus.Text=e.AudioProcessing.Status;
            if(e.AudioProcessing.Mode!=RealtimeAudioMode.AecFullDuplex)metrics.Text="AEC無効モード：4波形モニターはAECモードで有効です．";
            if(!Offline&&!e.Connected&&!working){await StopAfterFault("Realtimeセッション終了",false);return;}
            UpdateDialog($"ユーザ：{e.UserText}\nAI：{e.AssistantText}");
            if(Offline&&session!=SessionKind.Preview&&e.AudioProcessing.Diagnostic is { } d){UpdateSetupView(d);if(!working&&await AdvanceLocalTest(d))return;}
        }
        if(monitor is { } m){
            if(tabs.SelectedIndex==2&&engine!=null)UpdateSetupWaves(m);
            else if(!paused&&(tabs.SelectedIndex==0||tabs.SelectedIndex==3))UpdateMonitor(m);
        }
        UpdatePerformance();
        await ReconcilePreview();
    }
    async Task StopAfterFault(string fault,bool local){
        if(await Stop(local?fault:null))status.Text=fault;
        else status.Text=fault+"\n"+status.Text;
    }
}
