using CheckBox = Avalonia.Controls.CheckBox;
using Button = Avalonia.Controls.Button;
using Orientation = Avalonia.Layout.Orientation;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Slider = Avalonia.Controls.Slider;
using PathIcon = Avalonia.Controls.PathIcon;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MotionAI.DotNet.UChat;
using VoiceEngine.Mobile;
using System.Text.Json;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace VoiceEngine.KonnyakuTalk;

public sealed partial class InterpreterView : UserControl
{
    // INTERPRETER_TLS_OPT_IN_V1
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect=false }) { Timeout=TimeSpan.FromSeconds(60) };
    static readonly HttpClient HttpUnverified = new(new HttpClientHandler {
        AllowAutoRedirect=false,
        ServerCertificateCustomValidationCallback=HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
    }) { Timeout=TimeSpan.FromSeconds(60) };
    static HttpClient HttpFor(bool skip)=>skip?HttpUnverified:Http;
    readonly CheckBox skipRealtimeTls=new(){Content="Realtimeの証明書検証を無視（開発用）",IsChecked=false};
    readonly CheckBox skipHttpTls=new(){Content="TTS・STTの証明書検証を無視（開発用）",IsChecked=false};
    // INTERPRETER_PREVIEW3
    bool sessionSkipHttpTls, sessionNormalize;
    readonly CheckBox normalizeVolume=new(){Content="TTS自動音量補正",IsChecked=true};
    readonly CheckBox capturePlayback=new(){Content="再生中の発話も保留（標準AEC必須・試験的）",IsChecked=false};
    readonly Button settingsButton=new(), diagnosticButton=new();
    readonly TextBlock bufferStatus=new(){FontSize=11,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    // INTERPRETER_PREVIEW4
    InterpreterCaptureBuffer? captureBuffer;
    readonly Slider vadSilence=new(){Minimum=250,Maximum=2000,Value=800,TickFrequency=50,IsSnapToTickEnabled=true};
    readonly Slider vadSensitivity=new(){Minimum=0.10,Maximum=0.90,Value=0.45,TickFrequency=0.05,IsSnapToTickEnabled=true};
    readonly TextBlock vadSilenceLabel=Label("発話終了までの無音時間: 800 ms");
    readonly TextBlock vadSensitivityLabel=Label("発話検出しきい値: 0.45");
    readonly TextBlock statusJp=new(){Text="未接続",FontSize=12,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap};
    bool volumeReady;
    sealed class PanelVolumes { public int Ja{get;set;}=100;public int En{get;set;}=100; }
    void LoadPanelVolumes(){
        try{var path=PrivatePath("interpreter-volumes.json");if(File.Exists(path)&&JsonSerializer.Deserialize<PanelVolumes>(File.ReadAllText(path),JsonOptions) is { } values){ja.VolumePercent=values.Ja;en.VolumePercent=values.En;}}
        catch{saved.Text="音量設定の読み込みに失敗しました．";}
        volumeReady=true;
    }
    void SavePanelVolumes(){
        if(!volumeReady)return;
        try{SaveJson("interpreter-volumes.json",new PanelVolumes{Ja=ja.VolumePercent,En=en.VolumePercent});}
        catch{saved.Text="音量設定を保存できませんでした．";}
    }
    void UpdateVadLabels(){vadSilenceLabel.Text=$"発話終了までの無音時間: {(int)vadSilence.Value} ms";vadSensitivityLabel.Text=$"発話検出しきい値: {vadSensitivity.Value:F2}";}

    readonly TextBox url=Field("wss://…/v1/realtime"), model=Field("Realtime model"), key=Field("API key",true);
    readonly TtsFields ja=new("Irodori-TTS"), en=new("Kokoro TTS");
    readonly CheckBox native=new(){Content="Android標準AEC（利用可能な端末）",IsChecked=true}, extensions=new(){Content="Gateway拡張",IsChecked=true};
    readonly CheckBox flip=new(){Content="英語側を180°回転",IsChecked=true};
    readonly Button start=new(){Content="開始 / Start"}, stop=new(){Content="停止 / Stop"}, clear=new(){Content="履歴消去"};
    readonly TextBlock status=new(){Text="未接続 / Offline",TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    readonly TextBlock statusEn=new(){Text="Offline",TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    readonly StackPanel jpHistory=new(){Spacing=7}, enHistory=new(){Spacing=7};
    readonly ScrollViewer jpScroll=new(), enScroll=new();
    readonly Border enPanel;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(80)};
    UChatSettings? imported;
    UChatEngine? engine; AndroidAudio? audio; CancellationTokenSource? lifetime;
    bool transitioning, speaking; string handled="", notice="";
    TtsConfig? jpConfig,enConfig;
    static TextBox Field(string hint,bool secret=false)=>new(){Watermark=hint,PasswordChar=secret?'●':'\0'};
    static IBrush Color(string s)=>SolidColorBrush.Parse(s);
    static TextBlock Label(string text)=>new(){Text=text,FontSize=13,TextWrapping=TextWrapping.Wrap};
    static StackPanel Stack(params Control[] controls){var p=new StackPanel{Spacing=8};foreach(var c in controls)p.Children.Add(c);return p;}
    static StackPanel Row(params Control[] controls){var p=Stack(controls);p.Orientation=Orientation.Horizontal;p.HorizontalAlignment=HorizontalAlignment.Center;return p;}
    Border Panel(string title,ScrollViewer scroll,StackPanel history,string bg,TtsFields tts,TextBlock? secondary=null)
    {
        scroll.Content=history;scroll.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        var g=new Grid{RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=8};
        var header=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*"),ColumnSpacing=8};
        header.Children.Add(new TextBlock{Text=title,FontSize=19,FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        var volumeControl=tts.VolumeLayout(SavePanelVolumes);Grid.SetColumn(volumeControl,1);header.Children.Add(volumeControl);
        g.Children.Add(header);Grid.SetRow(scroll,1);g.Children.Add(scroll);
        if(secondary!=null){Grid.SetRow(secondary,2);g.Children.Add(secondary);}
        return new Border{Background=Color(bg),CornerRadius=new CornerRadius(16),Padding=new Thickness(12),Child=g};
    }
    static void IconButton(Button button,string path,string title)
    {
        button.Content=new PathIcon{Data=Geometry.Parse(path),Width=20,Height=20};
        button.Width=44;button.Height=44;button.Padding=new Thickness(10);
        button.HorizontalContentAlignment=HorizontalAlignment.Center;button.VerticalContentAlignment=VerticalAlignment.Center;
        Avalonia.Controls.ToolTip.SetTip(button,title);
        Avalonia.Automation.AutomationProperties.SetName(button,title);
    }
    public InterpreterView()
    {
        FontFamily=new FontFamily("avares://KonnyakuTalk/Assets/Fonts#Noto Sans CJK JP");
        enPanel=Panel("English",enScroll,enHistory,"#20344A",en,statusEn);
        var jpPanel=Panel("日本語",jpScroll,jpHistory,"#203D37",ja,statusJp);
        var body=new Grid{RowDefinitions=new RowDefinitions("*,*"),RowSpacing=5,Margin=new Thickness(5)};
        body.Children.Add(enPanel);Grid.SetRow(jpPanel,1);body.Children.Add(jpPanel);
        IconButton(start,"M 5,3 L 20,12 L 5,21 Z","開始 / Start");
        IconButton(stop,"M 5,5 H 19 V 19 H 5 Z","停止 / Stop");
        IconButton(settingsButton,"M 9,2 H 15 L 16,6 L 20,7 L 22,12 L 20,17 L 16,18 L 15,22 H 9 L 8,18 L 4,17 L 2,12 L 4,7 L 8,6 Z M 12,8 A 4,4 0 1 0 12,16 A 4,4 0 1 0 12,8 Z","接続・音量設定 / Settings");
        IconButton(diagnosticButton,"M 2,11 H 6 L 9,3 L 13,20 L 16,11 H 22 V 13 H 17 L 13,24 L 9,9 L 7,13 H 2 Z","診断 / Diagnostics");
        IconButton(clear,"M 4,5 H 20 V 7 H 4 Z M 9,2 H 15 V 4 H 9 Z M 6,8 H 18 L 17,21 H 7 Z","履歴消去 / Clear history");
        status.FontSize=12;status.MaxHeight=44;
        var toolbar=Row(start,stop,settingsButton,diagnosticButton,clear);toolbar.Spacing=3;

        var settings=Stack(Label("Realtime接続"),url,model,key,extensions,native,capturePlayback,flip,Label("発話区切り / VAD"),vadSilenceLabel,vadSilence,vadSensitivityLabel,vadSensitivity,Label("無音時間を長くすると文が途中で切れにくくなります．しきい値を下げると小さい声にも反応しやすくなります．変更は次回接続時に適用されます．"),Label("TLS証明書検証"),skipRealtimeTls,skipHttpTls,Label("警告：ONにすると接続先の本人性を確認しません．信頼できる開発環境でのみ利用してください．"),Label("TTS自動音量補正"),normalizeVolume,streamTts,Label("Irodori SSE / Kokoro WAV逐次受信．未対応ならOFFに戻してください．変更は次回接続時．"),Label("日本語音声 / Irodori-TTS"),ja.Layout(),Label("英語音声 / Kokoro TTS"),en.Layout(),Label("HTTPSのホストURLまたは /v1 は /v1/audio/speech に自動補完します．MP3とPCM16 WAVに対応．"),Label("設定保存ではAPIキーも端末の非公開領域に保存されます．"),saveSettings,saved);settings.Margin=new Thickness(12);
        var settingsPage=new ScrollViewer{Content=settings,IsVisible=false};
        var diagnosticPage=DiagnosticLayout();diagnosticPage.IsVisible=false;
        var pages=new Grid();pages.Children.Add(body);pages.Children.Add(settingsPage);pages.Children.Add(diagnosticPage);
        void ShowPage(int page){body.IsVisible=page==0;settingsPage.IsVisible=page==1;diagnosticPage.IsVisible=page==2;}
        settingsButton.Click+=(_,_)=>ShowPage(settingsPage.IsVisible?0:1);
        diagnosticButton.Click+=(_,_)=>ShowPage(diagnosticPage.IsVisible?0:2);
        start.Click+=(_,_)=>ShowPage(0);
        // INTERPRETER_BOTTOM_TOOLBAR_V1
        var bottom=Stack(status,toolbar);bottom.Spacing=1;bottom.Margin=new Thickness(4,2,4,4);
        var main=new Grid{RowDefinitions=new RowDefinitions("*,Auto")};main.Children.Add(pages);Grid.SetRow(bottom,1);main.Children.Add(bottom);Content=main;
        void Rotate()=>enPanel.RenderTransform=flip.IsChecked==true?new RotateTransform(180):null;
        Rotate();flip.IsCheckedChanged+=(_,_)=>Rotate();
        start.Click+=async(_,_)=>await Start();stop.Click+=async(_,_)=>{diagnosticLife?.Cancel();await Stop();};clear.Click+=(_,_)=>{jpHistory.Children.Clear();enHistory.Children.Clear();};
        timer.Tick+=(_,_)=>Tick();AttachedToVisualTree+=(_,_)=>timer.Start();DetachedFromVisualTree+=(_,_)=>{timer.Stop();Suspend();};
        LoadSettings();LoadLocalOptions();LoadPanelVolumes();Rotate();
        vadSilence.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)UpdateVadLabels();};
        vadSensitivity.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)UpdateVadLabels();};
        UpdateVadLabels();Buttons();
    }
    static string PrivatePath(string name)=>System.IO.Path.Combine(global::Android.App.Application.Context.FilesDir!.AbsolutePath,name);
    void LoadSettings()
    {
        try{var p=PrivatePath("voiceengine-import.json");if(File.Exists(p)){imported=JsonSerializer.Deserialize<UChatSettings>(File.ReadAllText(p));if(imported!=null){url.Text=imported.Url;model.Text=imported.Model;key.Text=imported.ApiKey;extensions.IsChecked=imported.GatewayExtensions;skipRealtimeTls.IsChecked=imported.SkipTlsVerification;}}}
        catch{notice="Realtime設定の読み込み失敗";}
        try{var p=PrivatePath("interpreter-tts.json");if(File.Exists(p)){var c=JsonSerializer.Deserialize<TtsPair>(File.ReadAllText(p),JsonOptions);if(c?.Ja!=null)ja.Set(c.Ja);if(c?.En!=null)en.Set(c.En);}}
        catch{notice="TTS設定の読み込み失敗";}
        if(notice.Length>0)status.Text=notice;
    }
    void Buttons(){start.IsEnabled=!transitioning&&engine==null&&!testing;stop.IsEnabled=transitioning||engine!=null||testing;DiagnosticButtons();}
    async Task Start()
    {
        if(transitioning||engine!=null||testing)return;
        if(MainActivity.Current?.EnsureMicrophone()!=true){status.Text="マイクを許可して再度開始してください．";return;}
        transitioning=true;Buttons();var cts=new CancellationTokenSource();lifetime=cts;UChatEngine? e=null;AndroidAudio? a=null;
        try{
            jpConfig=ja.Read();enConfig=en.Read();sessionSkipHttpTls=skipHttpTls.IsChecked==true;sessionNormalize=normalizeVolume.IsChecked==true;sessionStreamTts=streamTts.IsChecked==true;
            var cfg=BuildConfig(true);
            e=new UChatEngine(cfg);
            bool useNative=native.IsChecked==true;
            var input=new InterpreterCaptureBuffer(useNative&&capturePlayback.IsChecked==true);
            var connectedEngine=e;
            a=new AndroidAudio(e,useNative,pcm=>{if(connectedEngine.Connected)input.Feed(pcm,connectedEngine.TrySendRawPcm);});
            status.Text="接続中…";
            await Task.Run(a.Start);cts.Token.ThrowIfCancellationRequested();await e.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(30),cts.Token);cts.Token.ThrowIfCancellationRequested();
            engine=e;audio=a;captureBuffer=input;bufferStatus.Text="入力保留 0.0秒 / 破棄 0.0秒";handled="";notice="";e=null;a=null;status.Text="発話してください / Speak";
        }catch(Exception ex){status.Text=ex is OperationCanceledException?"中止しました．":"開始失敗: "+Explain(ex);try{if(a!=null)await Task.Run(a.Dispose);}finally{e?.Dispose();if(ReferenceEquals(lifetime,cts))lifetime=null;cts.Dispose();}}
        finally{transitioning=false;Buttons();}
    }
    async Task Stop(string? reason=null)
    {
        lifetime?.Cancel();if(transitioning)return;
        transitioning=true;Buttons();var e=engine;var a=audio;var c= lifetime;engine=null;audio=null;lifetime=null;captureBuffer=null;speaking=false;statusEn.Text="Offline";statusJp.Text="未接続";
        try{await Task.Run(()=>{try{a?.Dispose();}finally{e?.Dispose();}});}finally{c?.Dispose();transitioning=false;status.Text=reason??"停止 / Offline";Buttons();}
    }
    internal void Suspend(){diagnosticLife?.Cancel();_ = Stop();}
    void Tick()
    {
        if(engine is not { } e)return;
        if(!e.Connected||!string.IsNullOrEmpty(audio?.Fault)){_ = Stop(audio?.Fault is {Length:>0} f?f:e.Status);return;}
        if(captureBuffer is { } input){var state=input.State;bufferStatus.Text=$"入力保留 {state.Frames*0.02:F1}秒 / 破棄累計 {state.Dropped*0.02:F1}秒（無音を含む）";}
        if(speaking)return;
        var snap=e.ResponseSnapshot;
        var id=snap.Epoch+":"+snap.ResponseId;
        if(snap.Completed&&snap.ResponseId.Length>0&&id!=handled){handled=id;_ = Speak(e,snap.Text);return;}
        if(e.MicMuted&&!e.Busy&&!e.PlaybackActive){e.MicMuted=false;notice="翻訳応答が完了しませんでした．";}
        status.Text=e.Busy?"翻訳中 / Translating":notice.Length>0?notice:"話してください / Ready";
        statusJp.Text=e.Busy?"翻訳中":"話してください";statusEn.Text=e.Busy?"Translating":"Ready";
    }
    // INTERPRETER_PREVIEW5
    readonly CheckBox streamTts=new(){Content="TTSストリーミング（試験的）",IsChecked=false};
    bool sessionStreamTts;
    void Bubble(StackPanel p,ScrollViewer scroll,TranslationProtocol.Translation t,bool translated)
    {
        if(p.Children.Count>0&&p.Children[p.Children.Count-1] is Border previous&&previous.Tag is bool prev){
            previous.Background=Color(prev?"#45586D":"#34474C");previous.BorderThickness=new Thickness(0);
        }
        bool showTranslation=translated;
        string Display()=>showTranslation?t.Text:t.SourceText;
        string Language()=>showTranslation?t.TargetLanguage:t.SourceLanguage;
        var label=new TextBlock{FontSize=11,Foreground=Color("#CBD5E1"),VerticalAlignment=VerticalAlignment.Center};
        var text=new TextBlock{IsHitTestVisible=false,TextWrapping=TextWrapping.Wrap,FontSize=21,Foreground=Brushes.White};
        void Refresh(){label.Text=(showTranslation?"翻訳 / Translation":"原文 / Original")+" · "+Language().ToUpperInvariant();text.Text=Display();}
        Refresh();
        var replay=new Button();IconButton(replay,"M 2,9 H 6 L 11,5 V 19 L 6,15 H 2 Z M 14,8 L 16,10 L 16,14 L 14,16 L 13,15 L 15,13 L 15,11 L 13,9 Z","再試聴 / Replay");
        var copy=new Button();IconButton(copy,"M 8,7 H 21 V 22 H 8 Z M 3,2 H 16 V 5 H 5 V 17 H 3 Z","コピー / Copy");
        var swap=new Button();IconButton(swap,"M 3,6 H 17 L 14,3 L 16,1 L 22,7 L 16,13 L 14,11 L 17,8 H 3 Z M 21,16 H 7 L 10,13 L 8,11 L 2,17 L 8,23 L 10,21 L 7,18 H 21 Z","原文と翻訳の切替 / Switch language");
        foreach(var b in new[]{replay,copy,swap}){b.Width=34;b.Height=34;b.Padding=new Thickness(6);}
        async Task Copy(){try{var clipboard=TopLevel.GetTopLevel(this)?.Clipboard;if(clipboard==null)throw new InvalidOperationException();await clipboard.SetTextAsync(Display());label.Text="コピー済み / Copied · "+Language().ToUpperInvariant();}catch{label.Text="コピー失敗 / Copy failed";}}
        var touch=new Border{Background=Brushes.Transparent,Child=text};
        Avalonia.Input.Gestures.SetIsHoldingEnabled(touch,true);
        touch.Tapped+=(_,args)=>{showTranslation=!showTranslation;Refresh();args.Handled=true;};
        touch.Holding+=async(_,args)=>{if(args.HoldingState==Avalonia.Input.HoldingState.Started){args.Handled=true;await Copy();}};
        swap.Click+=(_,_)=>{showTranslation=!showTranslation;Refresh();};
        copy.Click+=async(_,_)=>await Copy();
        replay.Click+=async(_,_)=>await ReplayCard(Language(),Display());
        var tools=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto,Auto,Auto"),ColumnSpacing=2};tools.Children.Add(label);
        Grid.SetColumn(swap,1);tools.Children.Add(swap);Grid.SetColumn(replay,2);tools.Children.Add(replay);Grid.SetColumn(copy,3);tools.Children.Add(copy);
        p.Children.Add(new Border{Tag=translated,Background=Color(translated?"#536B85":"#405A60"),BorderBrush=Color("#8297A7"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(10),Child=Stack(tools,touch)});
        while(p.Children.Count>24)p.Children.RemoveAt(0);Dispatcher.UIThread.Post(()=>scroll.ScrollToEnd(),DispatcherPriority.Background);
    }
    async Task ReplayCard(string language,string text)
    {
        if(transitioning||testing||speaking){status.Text="処理終了後に再試聴してください / Please wait";return;}
        if(engine is not { } e){await RunDiagnostic("カード再試聴",ct=>TestTts(language=="ja"?ja.Read():en.Read(),text,ct));status.Text=diagnostics.Text.Split('\n')[0];return;}
        var snap=e.ResponseSnapshot;
        if(!e.Connected||e.Busy||e.PlaybackActive||(snap.Completed&&snap.ResponseId.Length>0&&snap.Epoch+":"+snap.ResponseId!=handled)){status.Text="処理終了後に再試聴してください / Please wait";return;}
        await PlayTurn(e,language,text);
    }
    async Task Speak(UChatEngine e,string raw)
    {
        try{
            var t=TranslationProtocol.Parse(raw);bool japanese=t.SourceLanguage=="ja";
            Bubble(japanese?jpHistory:enHistory,japanese?jpScroll:enScroll,t,false);
            Bubble(japanese?enHistory:jpHistory,japanese?enScroll:jpScroll,t,true);
            await PlayTurn(e,t.TargetLanguage,t.Text);
        }catch(Exception ex){if(ReferenceEquals(engine,e)){e.MicMuted=false;notice="翻訳失敗: "+Explain(ex);diagnostics.Text=notice;}}
    }
    async Task PlayTurn(UChatEngine e,string language,string text)
    {
        speaking=true;var token=lifetime!.Token;var input=captureBuffer;e.MicMuted=true;notice="";
        try{
            status.Text="音声合成中 / Synthesizing";statusJp.Text="音声合成中";statusEn.Text="Synthesizing";
            bool japanese=language=="ja";var config=japanese?jpConfig!:enConfig!;config.VolumePercent=japanese?ja.VolumePercent:en.VolumePercent;
            bool began=false;
            async Task Enqueue(byte[] pcm){
                token.ThrowIfCancellationRequested();if(!ReferenceEquals(engine,e)||!e.Connected)throw new OperationCanceledException(token);
                if(pcm.Length/2>e.Audio.CapacitySamples)throw new IOException("Translation exceeds playback buffer");
                var until=DateTime.UtcNow.AddSeconds(130);
                while(e.Audio.Count>48000||e.Audio.Count+pcm.Length/2>e.Audio.CapacitySamples){await Task.Delay(40,token);if(!e.Connected||DateTime.UtcNow>until)throw new IOException("Playback queue timeout");}
                if(!began){began=true;input?.SetPlaying(true);status.Text=input?.CaptureWhilePlaying==true?"音声再生中 / Speaking":"音声再生中・お待ちください / Please wait";statusJp.Text=input?.CaptureWhilePlaying==true?"音声再生中":"お待ちください";statusEn.Text=input?.CaptureWhilePlaying==true?"Speaking":"Please wait";}
                e.Audio.Append(pcm);
            }
            string info;
            if(sessionStreamTts)info=await StreamSpeech(config,text,japanese,sessionSkipHttpTls,sessionNormalize,Enqueue,token);
            else {var result=await SynthesizeDetailed(config,text,sessionSkipHttpTls,sessionNormalize,token);await Enqueue(result.Pcm);info=result.Info;}
            diagnostics.Text=(japanese?"Irodori":"Kokoro")+"\n"+info;
            var deadline=DateTime.UtcNow.AddSeconds(e.Audio.Count/24000.0+15);
            do{await Task.Delay(100,token);if(!e.Connected||DateTime.UtcNow>deadline)throw new IOException("Playback timeout");}while(e.Audio.Count>0||e.PlaybackActive);
            await Task.Delay(350,token);
        }catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception ex){if(ReferenceEquals(engine,e)){e.Audio.Clear();notice="TTS失敗: "+Explain(ex);diagnostics.Text=notice;await Task.Delay(350);}}
        finally{input?.SetPlaying(false);if(ReferenceEquals(engine,e)){e.MicMuted=false;speaking=false;}}
    }
    sealed record TtsResult(byte[] Pcm,string Info);
    static async Task<TtsResult> SynthesizeDetailed(TtsConfig config,string text,bool skipTls,bool normalize,CancellationToken ct)
    {
        using var req=new HttpRequestMessage(HttpMethod.Post,config.Url){Content=JsonContent.Create(new{model=config.Model,voice=config.Voice,input=text,response_format="mp3"})};
        if(config.ApiKey.Length>0)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",config.ApiKey);
        using var res=await HttpFor(skipTls).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);res.EnsureSuccessStatusCode();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var stream=await res.Content.ReadAsStreamAsync(timeout.Token);using var data=new MemoryStream();byte[] buffer=new byte[16384];int n;
        while((n=await stream.ReadAsync(buffer.AsMemory(),timeout.Token))>0){if(data.Length+n>32*1024*1024)throw new IOException("TTS audio too large");data.Write(buffer,0,n);}
        var bytes=data.ToArray();var media=res.Content.Headers.ContentType?.MediaType??"不明";var summary=$"HTTP {(int)res.StatusCode} / {media} / {bytes.Length:N0} bytes\nTLS証明書検証: {(skipTls?"無効（開発用）":"有効")}";
        if(media.StartsWith("text/html",StringComparison.OrdinalIgnoreCase)||media.StartsWith("application/json",StringComparison.OrdinalIgnoreCase))throw new DiagnosticFault(summary+"\n音声ではないHTTP応答です．TTS URL（/v1/audio/speech）・プロキシ・API設定を確認してください．");
        // INTERPRETER_MP3_V1
        try{
            var decoded=await Task.Run(()=>TtsAudioDecoder.Decode(bytes,ct),ct);var level=await Task.Run(()=>TtsLevel.Apply(decoded.Pcm,config.VolumePercent,normalize),ct);var pcm=level.Pcm;
            string source=decoded.SampleRate>0?$" / {decoded.SampleRate} Hz / {decoded.Channels} ch":"";
            return new TtsResult(pcm,summary+$"\n受信形式: {decoded.Format}{source}\nPCM 24kHz / {pcm.Length/48000.0:F2}秒\n音量 {config.VolumePercent}% / 自動補正 {(normalize?"ON":"OFF")} / gain {level.Gain:F2}x\nRMS {level.BeforeRms:F3} → {level.AfterRms:F3} / Peak {level.Peak:F3}");
        }catch(OperationCanceledException){throw;}
        catch(FormatException ex){throw new DiagnosticFault(summary+"\n音声変換失敗: "+ex.Message);}
        catch(Exception ex){throw new DiagnosticFault(summary+"\n音声デコード失敗: "+ex.GetType().Name);}
    }
    static readonly JsonSerializerOptions JsonOptions=new(){PropertyNameCaseInsensitive=true};
    public sealed class TtsPair{public TtsConfig? Ja{get;set;}public TtsConfig? En{get;set;}}
    public sealed class TtsConfig{public string Url{get;set;}="";public string Model{get;set;}="";public string Voice{get;set;}="";public string ApiKey{get;set;}="";public int VolumePercent{get;set;}=100;}
    sealed class TtsFields(string name)
    {
        readonly TextBox url=Field("https://…/v1/audio/speech"),model=Field(name+" model"),voice=Field("Voice / profile"),key=Field("API key",true);
        readonly Slider volume=new(){Minimum=0,Maximum=200,Value=100,TickFrequency=5,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock volumeText=new(){Text="100%",FontSize=12,MinWidth=36,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Right};
        public int VolumePercent {get=>(int)volume.Value;set=>volume.Value=Math.Clamp(value,0,200);}
        public Control Layout()=>Stack(url,model,voice,key);
        public Control VolumeLayout(Action changed){
            var icon=new PathIcon{Data=Geometry.Parse("M 2,9 H 6 L 11,5 V 19 L 6,15 H 2 Z M 14,8 L 16,10 L 16,14 L 14,16 L 13,15 L 15,13 L 15,11 L 13,9 Z"),Width=18,Height=18,VerticalAlignment=VerticalAlignment.Center};
            var grid=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto"),ColumnSpacing=4,MaxWidth=220,HorizontalAlignment=HorizontalAlignment.Right};
            grid.Children.Add(icon);Grid.SetColumn(volume,1);volume.MinWidth=65;grid.Children.Add(volume);Grid.SetColumn(volumeText,2);grid.Children.Add(volumeText);
            volume.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty){volumeText.Text=$"{VolumePercent}%";changed();}};
            Avalonia.Automation.AutomationProperties.SetName(volume,name+" 音量");return grid;
        }
        public void Set(TtsConfig c){url.Text=c.Url;model.Text=c.Model;voice.Text=c.Voice;key.Text=c.ApiKey;VolumePercent=c.VolumePercent;volumeText.Text=$"{VolumePercent}%";}
        public TtsConfig Read(){var c=new TtsConfig{Url=url.Text?.Trim()??"",Model=model.Text?.Trim()??"",Voice=voice.Text?.Trim()??"",ApiKey=key.Text??"",VolumePercent=(int)volume.Value};if(!Uri.TryCreate(c.Url,UriKind.Absolute,out var u)||u.Scheme!="https"||u.UserInfo.Length!=0||u.Fragment.Length!=0||c.Model.Length==0||c.Voice.Length==0||c.ApiKey.Any(ch=>ch<33||ch>126))throw new FormatException("TTS configuration");
            if(u.AbsolutePath=="/"||u.AbsolutePath.TrimEnd('/')=="/v1")c.Url=new UriBuilder(u){Path="/v1/audio/speech"}.Uri.AbsoluteUri;
            return c;}
    }
}
