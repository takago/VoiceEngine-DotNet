using CheckBox = Avalonia.Controls.CheckBox;
using Button = Avalonia.Controls.Button;
using ScrollViewer = Avalonia.Controls.ScrollViewer;
using Slider = Avalonia.Controls.Slider;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VoiceEngine.Core.Realtime;
using VoiceEngine.Mobile;
using System.Text.Json;

using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;
using VoiceEngine.ConversationAndroid;
using static VoiceEngine.ConversationUi.ConversationUi;
using static VoiceEngine.LanguagePractice.PracticeCards;
using static VoiceEngine.ConversationAndroid.ConversationSettings;
using static VoiceEngine.Speech.SpeechHttp;
using static VoiceEngine.Speech.TtsClient;
namespace VoiceEngine.LanguagePractice;

public sealed partial class PracticeView : UserControl
{

    readonly CheckBox skipRealtimeTls=new(){Content="リアルタイム通信の証明書検証を無視（開発用）",IsChecked=false};
    readonly CheckBox skipHttpTls=new(){Content="会話生成・音声合成の証明書検証を無視（開発用）",IsChecked=false};

    bool sessionSkipHttpTls, sessionNormalize;
    readonly CheckBox normalizeVolume=new(){Content="音声合成の自動音量補正",IsChecked=true};

    readonly Button settingsButton=new(), microphone=new();


    readonly TextBlock bufferStatus=new(){FontSize=11,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};

    InterpreterCaptureBuffer? captureBuffer;
    readonly Slider vadSilence=new(){Minimum=250,Maximum=2000,Value=800,TickFrequency=50,IsSnapToTickEnabled=true};
    readonly Slider vadSensitivity=new(){Minimum=0.10,Maximum=0.90,Value=0.45,TickFrequency=0.05,IsSnapToTickEnabled=true};
    readonly TextBlock vadSilenceLabel=Label("発話終了までの無音時間: 800 ms");
    readonly TextBlock vadSensitivityLabel=Label("発話検出しきい値: 0.45");
    bool volumeReady;
    HistoryMode jaMode=HistoryMode.Chat, enMode=HistoryMode.Chat;
    readonly Button jaHistoryMode=new(), enHistoryMode=new();
    // Extend the existing preference file; older files default to full-width history.
    void LoadPanelVolumes(){
        try{var path=PrivatePath("interpreter-volumes.json");if(File.Exists(path)&&JsonSerializer.Deserialize<PanelVolumes>(File.ReadAllText(path),JsonOptions) is { } values){ja.VolumePercent=values.Ja;en.VolumePercent=values.En;jaMode=ConversationHistory.RestoreMode(values.JaMode,values.JaChat);enMode=ConversationHistory.RestoreMode(values.EnMode,values.EnChat);}}
        catch{saved.Text="音量設定の読み込みに失敗しました．";}
        RefreshHistoryMode(false);RefreshHistoryMode(true);volumeReady=true;
    }
    void SavePanelVolumes(){
        if(!volumeReady)return;
        try{SaveJson("interpreter-volumes.json",new PanelVolumes{Ja=ja.VolumePercent,En=en.VolumePercent,JaChat=jaMode==HistoryMode.Chat,EnChat=enMode==HistoryMode.Chat,JaMode=jaMode,EnMode=enMode});}
        catch{saved.Text="音量設定を保存できませんでした．";}
    }
    void UpdateVadLabels(){vadSilenceLabel.Text=$"発話終了までの無音時間: {(int)vadSilence.Value} ms";vadSensitivityLabel.Text=$"発話検出しきい値: {vadSensitivity.Value:F2}";}

    readonly TextBox url=Field("wss://…/v1/realtime"), model=Field("モデル名"), key=Field("APIキー",true);
    readonly TtsFields ja=new(), en=new();
    readonly CheckBox native=new(){Content="Android標準のエコーキャンセル（AEC）",IsChecked=true};
    readonly TextBox sttModel=Field("文字起こしモデル（空欄：Gateway既定）");

    readonly Button start=new(){Content="開始"}, clear=new(){Content="消去"};
    bool userMuted;
    bool settingsVisible;
    readonly TextBlock status=new(){Text="未接続 / Offline",TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
    readonly StackPanel jpHistory=new(){Spacing=3}, enHistory=new(){Spacing=3};
    readonly Dictionary<long,HistoryView> jpCards=new(), enCards=new();
    readonly ScrollViewer jpScroll=new(), enScroll=new();
    readonly Border enPanel;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(80)};
    RealtimeSettings? imported;
    RealtimeEngine? engine; AndroidAudio? audio; CancellationTokenSource? lifetime;
    bool transitioning, speaking; string notice="";
    TtsConfig? jpConfig,enConfig;
    // The two panels use the same chronological turns; only their presentation differs.
    void RefreshHistoryMode(bool english)
    {
        var mode=english?enMode:jaMode;
        var button=english?enHistoryMode:jaHistoryMode;
        button.Content=english?(mode switch {HistoryMode.Merged=>"Merged",HistoryMode.Chat=>"Chat",_=>"Single"}):(mode switch {HistoryMode.Merged=>"マージ",HistoryMode.Chat=>"左右",_=>"個別"});
        Avalonia.Automation.AutomationProperties.SetName(button,(english?"Change display mode: ":"表示切替：")+button.Content);
        button.Background=Color("#293E50");
        if (english == (visibleLanguage == "en"))
            RefreshPanel(english?enHistory:jpHistory,english?enScroll:jpScroll,english?enCards:jpCards,english,false);
    }
    Border Panel(string title,ScrollViewer scroll,StackPanel history,string bg,TtsFields tts)
    {
        scroll.Content=history;scroll.VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        scroll.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        var g=new Grid{RowDefinitions=new RowDefinitions("Auto,*"),RowSpacing=3};
        bool english=ReferenceEquals(history,enHistory);
        var header=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,Auto,*"),ColumnSpacing=5};
        header.Children.Add(new TextBlock{Text=title,FontSize=17,FontWeight=FontWeight.SemiBold,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
        var mode=english?enHistoryMode:jaHistoryMode;TextButton(mode,english?"Merged":"マージ",36);
        mode.FontSize=12;mode.MinWidth=54;mode.Foreground=Brushes.White;mode.CornerRadius=new CornerRadius(10);
        mode.Click+=(_,_)=>{if(english)enMode=ConversationHistory.NextMode(enMode);else jaMode=ConversationHistory.NextMode(jaMode);RefreshHistoryMode(english);SavePanelVolumes();};
        Grid.SetColumn(mode,1);header.Children.Add(mode);
        var volumeControl=tts.VolumeLayout(SavePanelVolumes,english);Grid.SetColumn(volumeControl,2);header.Children.Add(volumeControl);
        g.Children.Add(header);Grid.SetRow(scroll,1);g.Children.Add(scroll);
        return new Border{Background=Color(bg),CornerRadius=new CornerRadius(16),Padding=new Thickness(5),Child=g};
    }
    public PracticeView()
    {
        FontFamily=new FontFamily("avares://VoiceEngine.LanguagePractice/Assets/Fonts#Noto Sans CJK JP");
        enPanel=Panel("English",enScroll,enHistory,"#20344A",en);
        var jpPanel=Panel("日本語",jpScroll,jpHistory,"#203D37",ja);
        var body=new Grid{RowDefinitions=new RowDefinitions("*,*"),RowSpacing=5,Margin=new Thickness(5)};
        body.Children.Add(enPanel);Grid.SetRow(jpPanel,1);body.Children.Add(jpPanel);
        TextButton(start,"開始",38);TextButton(microphone,"マイク停止",38);TextButton(settingsButton,"設定",38);TextButton(clear,"消去",38);
        microphone.FontSize=13;
        status.FontSize=12;status.MaxHeight=44;
        var toolbar=new Grid{ColumnDefinitions=new ColumnDefinitions("*,1.5*,*,*"),ColumnSpacing=4};
        var actions=new[]{start,microphone,settingsButton,clear};
        for(int i=0;i<actions.Length;i++){Grid.SetColumn(actions[i],i);toolbar.Children.Add(actions[i]);}
        var settings=SettingsLayout();
        TextButton(saveSettings,"設定を保存");TextButton(cancelTest,"試験中止");
        var settingsFooter=Stack(saved,saveSettings,cancelTest);settingsFooter.Spacing=3;settingsFooter.Margin=new Thickness(12,4,12,4);
        var settingsPage=new Grid{RowDefinitions=new RowDefinitions("*,Auto"),IsVisible=false};
        settingsPage.Children.Add(new ScrollViewer{Content=settings});Grid.SetRow(settingsFooter,1);settingsPage.Children.Add(settingsFooter);
        var home=StartLayout();var reviewPage=ReviewLayout();
        var conversationPage=new Grid{RowDefinitions=new RowDefinitions("Auto,*")};
        TextButton(displayButton,"通常表示",34);displayButton.Click+=(_,_)=>CycleDisplay();
        var top=new Grid();top.Children.Add(displayButton);conversationPage.Children.Add(top);Grid.SetRow(body,1);conversationPage.Children.Add(body);
        var pages=new Grid();pages.Children.Add(home);pages.Children.Add(conversationPage);pages.Children.Add(reviewPage);pages.Children.Add(settingsPage);
        updatePages=()=>{bool active=engine!=null||transitioning;home.IsVisible=!settingsVisible&&!active&&review==null;conversationPage.IsVisible=!settingsVisible&&active&&review==null;reviewPage.IsVisible=review!=null;settingsPage.IsVisible=settingsVisible&&review==null;displayButton.Content=DisplayName;settingsButton.Content=settingsVisible?"戻る":"設定";};
        void ShowPage(bool showSettings){settingsVisible=showSettings;updatePages();Buttons();}
        settingsButton.Click+=(_,_)=>ShowPage(!settingsVisible);

        var bottom=Stack(status,toolbar);bottom.Spacing=1;bottom.Margin=new Thickness(4,2,4,4);
        var main=new Grid{RowDefinitions=new RowDefinitions("*,Auto")};main.Children.Add(pages);Grid.SetRow(bottom,1);main.Children.Add(bottom);Content=main;
        applyPracticeLayout=()=>{enPanel.IsVisible=visibleLanguage!="ja";jpPanel.IsVisible=visibleLanguage!="en";Grid.SetRowSpan(enPanel,visibleLanguage=="en"?2:1);Grid.SetRow(jpPanel,visibleLanguage=="ja"?0:1);Grid.SetRowSpan(jpPanel,visibleLanguage=="ja"?2:1);};
        start.Click+=async(_,_)=>{if(review!=null)return;if(transitioning||engine!=null){await Stop(showReview:engine!=null); }else{ShowPage(false);await Start();}};
        microphone.Click+=(_,_)=>ToggleMicrophone();
        clear.Click+=(_,_)=>{if(speaking||transitioning||engine?.Busy==true||engine?.InputPending==true||(engine is {} current&&HasPendingResponse(current)))return;CancelProactive();CancelEnrichment();CancelManualTranslation();CancelCardAssessment();conversationController.Suppress(Now);conversation.Clear();sessionLog.Clear();openAssessments.Clear();RefreshHistory(false);};
        timer.Tick+=(_,_)=>Tick();AttachedToVisualTree+=(_,_)=>timer.Start();DetachedFromVisualTree+=(_,_)=>{timer.Stop();Suspend();};
        LoadSettings();LoadLocalOptions();LoadPanelVolumes();LoadPractice();ShowPractice(ReadPractice());updatePages();
        vadSilence.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)UpdateVadLabels();};
        vadSensitivity.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)UpdateVadLabels();};
        UpdateVadLabels();Buttons();
    }
    void LoadSettings()
    {
        try{var p=PrivatePath("voiceengine-import.json");if(File.Exists(p)){imported=JsonSerializer.Deserialize<RealtimeSettings>(File.ReadAllText(p));if(imported!=null){url.Text=imported.Url;model.Text=imported.Model;key.Text=imported.ApiKey;sttModel.Text=imported.TranscriptionModel;skipRealtimeTls.IsChecked=imported.SkipTlsVerification;}}}
        catch{notice="リアルタイム通信の設定を読み込めませんでした．";}
        try{var p=PrivatePath("interpreter-tts.json");if(File.Exists(p)){var c=JsonSerializer.Deserialize<TtsPair>(File.ReadAllText(p),JsonOptions);if(c?.Ja!=null)ja.Set(c.Ja);if(c?.En!=null)en.Set(c.En);}}
        catch{notice="音声合成の設定を読み込めませんでした．";}
        if(notice.Length>0)status.Text=notice;
    }
    void Buttons(){
        bool connected=engine?.Connected==true;
        start.Content=engine!=null?"終了":transitioning?"停止":"開始";
        start.IsEnabled=!settingsVisible&&!testing&&(!transitioning||lifetime!=null);
        start.Background=Color(transitioning||engine!=null?"#963D42":"#28654F");start.Foreground=Brushes.White;
        microphone.Content=userMuted?"マイク再開":"マイク停止";
        microphone.Background=userMuted?Color("#963D42"):null;microphone.Foreground=userMuted?Brushes.White:null;
        microphone.IsVisible=connected;microphone.IsEnabled=connected&&!transitioning;
        settingsButton.IsEnabled=!testing&&!transitioning&&engine==null;settingsButton.IsVisible=engine==null&&!transitioning&&review==null;
        clear.IsVisible=engine!=null;
        start.IsVisible=!settingsVisible&&review==null;Grid.SetColumnSpan(start,settingsVisible?1:engine!=null?1:settingsButton.IsVisible?3:4);
        Grid.SetColumn(settingsButton,settingsVisible?0:3);Grid.SetColumnSpan(settingsButton,settingsVisible?4:1);
        Grid.SetColumnSpan(microphone,2);Grid.SetColumn(clear,3);
        clear.IsEnabled=!settingsVisible&&!testing&&!transitioning&&!speaking&&engine?.Busy!=true&&engine?.InputPending!=true;
        updatePages?.Invoke();DiagnosticButtons();
    }
    void ToggleMicrophone(){
        if(engine is not {Connected:true} e||captureBuffer is not {} input||transitioning)return;
        userMuted=!userMuted;CancelProactive();conversationController.ResetWait(Now);
        // Serialize the user's gate change with Feed. The automatic TTS hold remains independent.
        input.SetUserMuted(userMuted,()=>{if(userMuted)e.MicMuted=true;else if(!speaking&&!e.Busy&&!e.InputPending&&!e.PlaybackActive&&!HasPendingResponse(e))e.MicMuted=false;});
        if(userMuted){status.Text="マイク停止中 / Muted";}
        Buttons();
    }
    bool HasPendingResponse(RealtimeEngine e)=>e.HasPendingTranscription;
    void ReleaseAutomaticMute(RealtimeEngine e){if(!userMuted)e.MicMuted=false;}

    async Task Start()
    {
        if(transitioning||engine!=null||testing)return;
        if(MainActivity.Current?.EnsureMicrophone()!=true){status.Text="マイクを許可して再度開始してください．";return;}
        CancelCardAssessment();userMuted=false;transitioning=true;var cts=new CancellationTokenSource();lifetime=cts;Buttons();RealtimeEngine? e=null;AndroidAudio? a=null;
        try{
            var practice=ReadPractice();practice.Validate();practiceSession=practice;ShowPractice(practice);ResetCardViews();
            try{SaveJson("practice-options.json",practice);}catch{notice="練習条件を保存できませんでした．";}
            jpConfig=ja.Read();enConfig=en.Read();sessionSkipHttpTls=skipHttpTls.IsChecked==true;sessionNormalize=normalizeVolume.IsChecked==true;
            var cfg=BuildConfig(true);
            e=new RealtimeEngine(cfg);
            bool useNative=native.IsChecked==true;
            var input=new InterpreterCaptureBuffer(false);
            var connectedEngine=e;var activity=new PracticeSpeechActivity();
            a=new AndroidAudio(e,useNative,pcm=>{if(connectedEngine.Connected)lock(activity.Gate){activity.Observe(pcm,Now);input.Feed(pcm,connectedEngine.TrySendRawPcm);}});
            status.Text="接続中…";
            await Task.Run(a.Start);cts.Token.ThrowIfCancellationRequested();await e.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(30),cts.Token);cts.Token.ThrowIfCancellationRequested();
            conversation.Clear();sessionLog.Clear();openAssessments.Clear();sessionStarted=Now;ResetCardViews();engine=e;audio=a;captureBuffer=input;speechActivity=activity;conversationController.Start(Now,practice.AiStartsConversation);bufferStatus.Text="入力保留 0.0秒 / 破棄 0.0秒";notice="";e=null;a=null;status.Text="話してください / Ready";
        }catch(Exception ex){status.Text=ex is OperationCanceledException?"中止しました．":"開始失敗: "+Explain(ex);try{if(a!=null)await Task.Run(a.Dispose);}finally{e?.Dispose();if(ReferenceEquals(lifetime,cts))lifetime=null;practiceSession=null;cts.Dispose();}}
        finally{transitioning=false;Buttons();}
    }
    async Task Stop(string? reason=null,bool showReview=false)
    {
        lifetime?.Cancel();CancelCardAssessment();CancelEnrichment();CancelManualTranslation();CancelProactive();proactiveLife=null;if(transitioning)return;
        var snapshot=showReview&&practiceSession is {} options?new SessionReview(options,sessionLog.Snapshot(),Math.Max(0,Now-sessionStarted),sessionSkipHttpTls):null;
        if(snapshot!=null){review=snapshot;RenderReview(snapshot,"総合評価を準備しています…",pending:true);}
        conversation.FinishRun();RefreshHistory(false);
        transitioning=true;var e=engine;var a=audio;var c= lifetime;engine=null;audio=null;lifetime=null;captureBuffer=null;speechActivity=null;speaking=false;userMuted=false;practiceSession=null;Buttons();
        try{await Task.Run(()=>{try{a?.Dispose();}finally{e?.Dispose();}});}catch(Exception ex){System.Diagnostics.Debug.WriteLine("LanguageTrainer stop: "+ex.GetType().Name);}finally{c?.Dispose();transitioning=false;status.Text=reason??"未接続 / Offline";Buttons();}
        if(snapshot!=null&&ReferenceEquals(review,snapshot))await GenerateReview(snapshot);
    }
    internal void Suspend(){diagnosticLife?.Cancel();CloseReview();_ = Stop();}
    void Tick()
    {
        if(engine is not { } e)return;
        clear.IsEnabled=!settingsVisible&&!transitioning&&!speaking&&!e.Busy&&!e.InputPending&&!HasPendingResponse(e);
        if(!e.Connected||!string.IsNullOrEmpty(audio?.Fault)){_ = Stop(audio?.Fault is {Length:>0} f?f:e.Status);return;}
        if(captureBuffer is { } input){var state=input.State;bufferStatus.Text=$"入力保留 {state.Frames*0.02:F1}秒 / 破棄累計 {state.Dropped*0.02:F1}秒（無音を含む）";}
        if(speaking){conversationController.ResetWait(Now);if(userMuted){status.Text="マイク停止中 / 音声処理中";}return;}
        if(e.TryTakeTranscription(out var transcript)){_ = Speak(e,transcript);return;}
        if(!userMuted&&e.MicMuted&&!e.Busy&&!e.InputPending&&!e.PlaybackActive){e.MicMuted=false;notice="音声認識が完了しませんでした．";}
        if(userMuted){CancelProactive();conversationController.ResetWait(Now);status.Text="マイク停止中 / Muted";return;}
        PollProactive(e);
        if(speaking)return;
        bool processing=e.Busy||e.InputPending;
        status.Text=processing?"音声認識中":proactiveLife!=null?"AIが質問を考えています…（発話できます）":notice.Length>0?notice:"AI対話：話してください";

    }
    void RefreshHistory(bool scrollToEnd)
    {
        // Only the selected practice language is visible. ShowPractice clears both
        // caches and rebuilds the newly selected panel when the language changes.
        if (visibleLanguage == "ja") RefreshPanel(jpHistory,jpScroll,jpCards,false,scrollToEnd);
        else RefreshPanel(enHistory,enScroll,enCards,true,scrollToEnd);
    }
    void RefreshPanel(StackPanel panel,ScrollViewer scroll,Dictionary<long,HistoryView> views,bool english,bool scrollToEnd)
        => PracticeCards.RefreshPanel(panel,scroll,views,english?enMode:jaMode,conversation,english,scrollToEnd,
            item=>item.Turns[0].IsLearner is bool learner?!learner:item.SourceLanguage!=(english?"en":"ja"), (item,translated)=>item.Turns[0].IsLearner==null&&translated, BuildHistoryCard);
    HistoryView BuildHistoryCard(ConversationHistory.Card item,bool english,bool translated,bool showTranslation,(bool Original,bool Translation)? reveals)
        => PracticeCards.BuildHistoryCard(this,item,english,translated,showTranslation,(english?enMode:jaMode)==HistoryMode.Chat,
            show=>(item.Turns[0].IsLearner is bool learner?(learner?(english?"You · ":"自分 · "):"AI · "):"")+item.Language(show).ToUpperInvariant()+" · "+(english?(show?"Trans.":"Orig."):(show?"翻訳":"原文"))+(item.Turns.Count>1?$" · {item.Turns.Count}":""),
            ReplayCard,()=>{if(conversation.Remove(item)){sessionLog.Remove(item.TurnIds);openAssessments.Remove(item.Id);RefreshHistory(false);}},CurrentDisplay,reveals,
            item.Turns.All(t=>t.IsLearner==true)?()=>EvaluateCard(item):null,openAssessments.Contains(item.Id),value=>{if(value)openAssessments.Add(item.Id);else openAssessments.Remove(item.Id);},practiceSession?.Language??visibleLanguage,
            ()=>RetryTranslation(item),()=>item.TurnIds.Any(IsTranslationPending),()=>item.TurnIds.Any(pendingAssessments.Contains));
    async Task ReplayCard(string language,IReadOnlyList<string> parts)
    {
        if(transitioning||testing||speaking){status.Text="処理終了後に再生してください / Please wait";return;}
        if(engine is not { } e){await RunDiagnostic("カード再生",async ct=>{var config=language=="ja"?ja.Read():en.Read();string info="";foreach(var part in parts){ct.ThrowIfCancellationRequested();info=await TestTts(config,part,ct);}return info;});status.Text=diagnostics.Text.Split('\n')[0];return;}
        if(!e.Connected||e.Busy||e.InputPending||e.PlaybackActive||HasPendingResponse(e)){status.Text="処理終了後に再生してください / Please wait";return;}
        CancelProactive();conversationController.ResetWait(Now);await PlayTurn(e,language,parts);
    }
    async Task Speak(RealtimeEngine e,string raw)
    {
        try{
            var t=PracticeProtocol.Learner(raw);
            if(practiceSession is not {} practice)throw new InvalidOperationException("Practice session missing");
            await PracticeTurn(e,t,practice);
        }catch(Exception ex){if(ReferenceEquals(engine,e)){ReleaseAutomaticMute(e);notice="音声認識結果の処理失敗: "+Explain(ex);diagnostics.Text=notice;}}
    }
    async Task PlayTurn(RealtimeEngine e,string language,IReadOnlyList<string> parts)
    {
        speaking=true;Buttons();var token=lifetime!.Token;var input=captureBuffer;e.MicMuted=true;input?.SetPlaying(true,discardPending:true);notice="";
        try{
            status.Text="音声合成中 / Synthesizing";
            bool japanese=language=="ja";var config=japanese?jpConfig!:enConfig!;config.VolumePercent=japanese?ja.VolumePercent:en.VolumePercent;
            bool began=false;
            async Task Enqueue(byte[] pcm){
                token.ThrowIfCancellationRequested();if(!ReferenceEquals(engine,e)||!e.Connected)throw new OperationCanceledException(token);
                if(pcm.Length/2>e.Audio.CapacitySamples)throw new IOException("Translation exceeds playback buffer");
                var until=DateTime.UtcNow.AddSeconds(130);
                while(e.Audio.Count>48000||e.Audio.Count+pcm.Length/2>e.Audio.CapacitySamples){await Task.Delay(40,token);if(!e.Connected||DateTime.UtcNow>until)throw new IOException("Playback queue timeout");}
                if(!began){began=true;input?.SetPlaying(true);status.Text=input?.CaptureWhilePlaying==true?"音声再生中 / Speaking":"音声再生中・お待ちください / Please wait";}
                e.Audio.Append(pcm);
            }
            // Replay a grouped card one original fragment at a time. Keep the input gate
            // held for the whole replay, without creating an oversized TTS request.
            foreach(var text in parts){
                token.ThrowIfCancellationRequested();string info;
                info=await SynthesizeTo(config,text,sessionSkipHttpTls,sessionNormalize,Enqueue,token);
                token.ThrowIfCancellationRequested();if(!ReferenceEquals(engine,e))return;
                diagnostics.Text=(japanese?"日本語音声合成":"英語音声合成")+"\n"+info;
                var deadline=DateTime.UtcNow.AddSeconds(e.Audio.Count/24000.0+15);
                do{await Task.Delay(100,token);if(!e.Connected||DateTime.UtcNow>deadline)throw new IOException("Playback timeout");}while(e.Audio.Count>0||e.PlaybackActive);
            }
            await Task.Delay(350,token);
        }catch(OperationCanceledException)when(token.IsCancellationRequested){}
        catch(Exception ex){if(ReferenceEquals(engine,e)){e.Audio.Clear();notice="音声合成失敗："+Explain(ex);diagnostics.Text=notice;await Task.Delay(350);}}
        finally{if(ReferenceEquals(engine,e)){input?.SetPlaying(false);ReleaseAutomaticMute(e);speaking=false;conversationController.ResetWait(Now);Buttons();}else input?.SetPlaying(false);}
    }

}
