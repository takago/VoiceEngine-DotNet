using Avalonia.Controls;
using Avalonia.Layout;
using VoiceEngine.Desktop;
using MotionAI.DotNet.UChat;

namespace VoiceEngine.Tester;

public sealed partial class TesterWindow
{
    readonly Slider sourceVolume=new(){Minimum=0,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true},sinkVolume=new(){Minimum=0,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true};
    readonly TextBlock sourcePercent=Label("—"),sinkPercent=Label("—");
    readonly Button retryPreview=Btn("音声デバイスを再試行"),stopLocal=Btn("テスト中止");
    readonly TextBlock localState=Label("音声調整タブでマイク入力を自動表示します．");
    bool previewRetryRequired,previewDeviceChanged,wasSetupSelected,volumeReadRequested;
    readonly WaveView[] setupWaves={new(0,"#70DBA4"){Height=88},new(1,"#73BDF1"){Height=88}};
    readonly TextBlock[] setupWaveLabels={Label("MIC マイク入力"),Label("REF 再生参照")};
    readonly TextBlock setupWaveTime=Label("音声調整タブで自動表示します．");
    readonly TextBlock sourceVolumeInfo=Label("未取得"),sinkVolumeInfo=Label("未取得"),volumeStatus=Label("");
    readonly Button readVolume=Btn("OS音量を再取得");
    readonly VolumeChangeQueue volumeQueue=new();
    bool volumeWriteRunning,volumeUpdatingDisplay,volumeWriteFailed,localCommandPending;
    Task volumeFlushTask=Task.CompletedTask;
    PulseVolumeState? sourceState,sinkState;
    string localKind="";
    bool micAutoPlayPending;
    AudioDiagnostic? lastLocalDiagnostic;
    AudioSetup? PendingSetup=>lastLocalDiagnostic?.Setup is { HasPendingProfile:true } s?s:null;
    readonly Button acceptProfile=Btn("新しい結果を使用"),keepProfile=Btn("保存済み設定を維持（新しい結果は破棄）");
    StackPanel? decisionPanel;
    ScrollViewer? setupScroll;
    Expander? savedProfileDetails;
    AudioSetup? displayedCandidate;
    void ShowSetupTop(){if(setupScroll!=null)setupScroll.Offset=default;}
    async Task ResolvePendingProfile(bool accept){
        if(working||closeRequested||PendingSetup is not { } s)return;
        working=true;Buttons();
        try{
            await Task.Run(()=>s.ResolveProfile(accept));
            setupText.Text=s.Instruction;
            comparisonState=accept?"採用済み":"不採用";
            setupDetail.Text="";
            ShowSetupTop();
            RefreshProfileSummary();
        }catch(Exception ex){setupText.Text="調整結果を保存できませんでした．再試行または以前の設定を維持できます．\n"+Error(ex);}
        finally{working=false;Buttons();}
    }

    static Control VolumeRow(Slider slider,TextBlock percent)
    {
        var row=new Grid{ColumnDefinitions=new ColumnDefinitions("*,65")};
        slider.VerticalAlignment=VerticalAlignment.Center;slider.Margin=new Avalonia.Thickness(4,0,8,0);
        percent.VerticalAlignment=VerticalAlignment.Center;
        row.Children.Add(slider);Grid.SetColumn(percent,1);row.Children.Add(percent);
        return row;
    }
    Control AudioControlsPanel()
    {
        var panel=Stack(Label("OS音量（Linux / PulseAudio・PipeWire）"),
            Label("DefaultSource / DefaultSink のOS全体の音量です．スライダーを動かすと自動反映します．録音・再生・自動調整中は変更できません．"),
            readVolume,Label("入力音量（マイク）"),VolumeRow(sourceVolume,sourcePercent),sourceVolumeInfo,
            Label("出力音量（スピーカー）"),VolumeRow(sinkVolume,sinkPercent),sinkVolumeInfo,volumeStatus,
            Label("音量変更後はマイクテストを再実行し，必要に応じて音声自動調整をやり直してください．"));
        panel.IsVisible=OperatingSystem.IsLinux();return panel;
    }
    Control AudioSetupPanel()
    {
        var decisionButtons=new WrapPanel();decisionButtons.Children.Add(acceptProfile);decisionButtons.Children.Add(keepProfile);
        decisionPanel=Stack(Label("新しい測定結果は未保存です．"),decisionButtons);decisionPanel.IsVisible=false;
        var commands=new WrapPanel();
        foreach(var button in new[]{setup,testMic,testSpeaker,stopLocal,retry,retryPreview,saveDiagnostic}){
            button.Margin=new Avalonia.Thickness(0,0,6,4);commands.Children.Add(button);
        }
        var signalPanel=Stack(setupWaveLabels[0],setupWaves[0],setupWaveLabels[1],setupWaves[1],setupWaveTime);
        var volumePanel=AudioControlsPanel();
        var instruments=new Grid{ColumnDefinitions=new ColumnDefinitions(OperatingSystem.IsLinux()?"*,*":"*,0")};
        instruments.Children.Add(signalPanel);Grid.SetColumn(volumePanel,1);volumePanel.Margin=new Avalonia.Thickness(12,0,0,0);instruments.Children.Add(volumePanel);
        savedProfileDetails=new Expander{Header="保存済み調整結果（詳細）",Content=profileText,IsExpanded=false};
        setupScroll=Scroll(Stack(setupText,setupReading,setupDetail,profileStatus,resultSummary,resultTable,savedProfileDetails,
            Label("音量・入出力レベル"),instruments,
            Label("マイクテストは録音後に自動再生します．スピーカーテストは6秒間の試験音を再生します．新しい調整結果は確認後に保存します．")));
        setupScroll.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        var root=new Grid{RowDefinitions=new RowDefinitions("Auto,*")};
        Add(root,Stack(commands,localState,decisionPanel),0);Add(root,setupScroll,1);
        return root;
    }
    void ClearSetupWaves()
    {
        foreach(var w in setupWaves)w.Update(null);
        setupWaveLabels[0].Text="MIC マイク入力";setupWaveLabels[1].Text="REF 再生参照";
        setupWaveTime.Text="音声調整タブで自動表示します．";
    }
    void UpdateSetupWaves(AudioMonitor m)
    {
        var snapshot=m.Snapshot(5,600);
        if(snapshot.Frames.Length==0){if(!offline)setupWaveTime.Text="現在の会話モードでは波形を取得できません．";return;}
        for(int i=0;i<2;i++){
            setupWaves[i].Update(snapshot);
            setupWaveLabels[i].Text=(i==0?"MIC マイク入力":"REF 再生参照（OS音量適用前）")+"  |  "+Level(snapshot.LatestLevels[i]);
        }
        setupWaveTime.Text=$"直近 {(snapshot.EndTimestamp-snapshot.StartTimestamp)/24000.0:F2} 秒（左：過去 / 右：最新） | 欠落 {snapshot.MissingSamples/24.0:F1} ms．REFはスピーカーの実音圧ではありません．";
    }
    void BindAudioControls()
    {
        input.SelectionChanged+=(_,_)=>DeviceSelectionChanged();output.SelectionChanged+=(_,_)=>DeviceSelectionChanged();
        sourceVolume.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)QueueVolume(true);};
        sinkVolume.PropertyChanged+=(_,e)=>{if(e.Property==Slider.ValueProperty)QueueVolume(false);};
        readVolume.Click+=async(_,_)=>await ReadVolumes();
        retryPreview.Click+=(_,_)=>{previewRetryRequired=false;volumeReadRequested=true;Buttons();};
        tabs.SelectionChanged+=(_,_)=>ObserveSetupTab();
        stopLocal.Click+=async(_,_)=>await EndLocal();
        acceptProfile.Click+=async(_,_)=>await ResolvePendingProfile(true);
        keepProfile.Click+=async(_,_)=>await ResolvePendingProfile(false);
    }
    void UpdateVolumePercent(bool source)
    {
        var state=source?sourceState:sinkState;
        (source?sourcePercent:sinkPercent).Text=state==null?"—":$"{(source?sourceVolume:sinkVolume).Value:F0}%";
    }
    // Only offline idle preview permits changes while the device is open.
    bool CanChangeVolume=>PendingSetup==null&&!working&&!closeRequested&&!previewDeviceChanged&&(engine==null||PreviewReady);
    bool PreviewReady=>offline&&localKind=="preview"&&engine?.AudioProcessing.Diagnostic is { } d&&!d.Busy&&d.Setup==null;
    bool UsesPulse(bool source)=>OperatingSystem.IsLinux()&&PulseAudioVolume.IsDefaultDevice((source?input:output).SelectedItem as DesktopDevice,source);
    void InvalidateVolumes(){sourceState=sinkState=null;volumeUpdatingDisplay=true;try{sourceVolume.Value=sinkVolume.Value=0;}finally{volumeUpdatingDisplay=false;}sourcePercent.Text=sinkPercent.Text="—";sourceVolumeInfo.Text=sinkVolumeInfo.Text="未取得";volumeStatus.Text="";Buttons();}
    void DeviceSelectionChanged(){
        lastProfile=lastProfileDevice="";ClearResultComparison();RefreshProfileSummary();
        if(PreviewReady)previewDeviceChanged=true;
        previewRetryRequired=false;volumeReadRequested=true;InvalidateVolumes();
    }
    void RefreshProfileSummary(){
        string saved=string.IsNullOrEmpty(lastProfile)?"未確認：音声デバイス開始後に表示します．":MotionAI.DotNet.AudioProfileStore.Describe(lastProfile);
        savedReport=SetupQuality.SavedReport(saved);
        profileStatus.Text="保存状態："+saved.Split('\n')[0]+(string.IsNullOrEmpty(lastProfileDevice)?"":"\n対象："+lastProfileDevice);
        profileText.Text=saved.Replace(" / ","\n");
        if(savedProfileDetails!=null)savedProfileDetails.IsVisible=saved.StartsWith("保存済み：",StringComparison.Ordinal);
        RenderResultTable();
    }
    void ObserveSetupTab(){
        bool selected=tabs.SelectedIndex==2;
        if(selected&&!wasSetupSelected){previewRetryRequired=false;volumeReadRequested=true;}
        wasSetupSelected=selected;
    }
    void SetVolumeDisplay(bool source,PulseVolumeState value,bool preserveSlider=false)
    {
        if(source)sourceState=value;else sinkState=value;
        if(!preserveSlider){volumeUpdatingDisplay=true;try{(source?sourceVolume:sinkVolume).Value=Math.Clamp(value.Percent,0,100);}finally{volumeUpdatingDisplay=false;}}
        UpdateVolumePercent(source);
        (source?sourceVolumeInfo:sinkVolumeInfo).Text=$"{value.Device}\n現在のOS音量 {string.Join(" / ",value.ChannelPercents)} % | ミュート {(value.Muted?"ON":"OFF")}"+(value.Percent>100?"（スライダー上限100%）":"");
    }
    async Task ReadVolumes()
    {
        if(!CanChangeVolume||volumeWriteRunning)return;
        volumeReadRequested=false;
        bool source=UsesPulse(true),sink=UsesPulse(false);if(!source&&!sink)return;
        working=true;localState.Text="OS音量を取得しています…";Buttons();sourceState=sinkState=null;UpdateVolumePercent(true);UpdateVolumePercent(false);var errors=new List<string>();
        try{
            if(source)try{SetVolumeDisplay(true,await Task.Run(()=>PulseAudioVolume.Read(true)));}catch(Exception ex){sourceVolumeInfo.Text="取得失敗";errors.Add(Error(ex));}
            if(sink)try{SetVolumeDisplay(false,await Task.Run(()=>PulseAudioVolume.Read(false)));}catch(Exception ex){sinkVolumeInfo.Text="取得失敗";errors.Add(Error(ex));}
            volumeStatus.Text=errors.Count==0?"現在のOS音量を取得しました．":string.Join("\n",errors);
        }finally{working=false;Buttons();}
    }
    void QueueVolume(bool source)
    {
        UpdateVolumePercent(source);
        if(volumeUpdatingDisplay||localCommandPending||!CanChangeVolume||!UsesPulse(source)||(source?sourceState:sinkState)==null)return;
        volumeQueue.Enqueue(source,(int)Math.Round((source?sourceVolume:sinkVolume).Value));
        if(!volumeWriteRunning)volumeFlushTask=FlushVolumes();
    }
    // UI-thread owned queue. Debounce drags, serialize OS calls and keep the newest requested value.
    async Task FlushVolumes()
    {
        volumeWriteRunning=true;volumeWriteFailed=false;volumeStatus.Text="OS音量を変更中…";Buttons();
        var errors=new List<string>();
        try{
            while(volumeQueue.HasPending){
                int revision=volumeQueue.Revision;
                await Task.Delay(150);
                if(revision!=volumeQueue.Revision)continue;
                if(!CanChangeVolume){volumeWriteFailed=true;volumeQueue.Clear();volumeStatus.Text="音量変更を中止しました．";break;}
                if(!volumeQueue.TryTake(out bool source,out int percent))break;
                var state=source?sourceState:sinkState;
                if(state==null||!UsesPulse(source)){volumeWriteFailed=true;continue;}
                try{
                    var actual=await Task.Run(()=>PulseAudioVolume.Set(source,state.Device,percent));
                    SetVolumeDisplay(source,actual,volumeQueue.Has(source));
                    volumeStatus.Text=volumeQueue.HasPending?"OS音量を変更中…":errors.Count==0?"OS音量を変更しました．ミュートは変更していません．":string.Join("\n",errors);
                }catch(Exception ex){
                    volumeWriteFailed=true;volumeQueue.Clear(source);
                    if(source)sourceState=null;else sinkState=null;
                    UpdateVolumePercent(source);(source?sourceVolumeInfo:sinkVolumeInfo).Text="状態未確認";
                    errors.Add(Error(ex)+" 音量を再取得してください．");volumeStatus.Text=string.Join("\n",errors);Buttons();
                }
            }
        }finally{volumeWriteRunning=false;Buttons();}
    }
    bool CanUsePreview=>!working&&!volumeWriteRunning&&!localCommandPending&&!closeRequested&&PreviewReady&&!previewDeviceChanged;
    bool CanRequestTest=>PendingSetup==null&&!working&&!localCommandPending&&!closeRequested&&!previewDeviceChanged&&(engine==null||PreviewReady);
    void UpdateAudioControlButtons(bool idle)
    {
        var pending=PendingSetup;
        if(decisionPanel!=null){
            decisionPanel.IsVisible=pending!=null;
            if(!ReferenceEquals(pending,displayedCandidate)){
                displayedCandidate=pending;
                if(pending!=null){
                    setupDetail.Text="";
                    ShowResultComparison(pending.PendingProfileReport);
                    ShowSetupTop();
                }
            }
        }
        acceptProfile.IsEnabled=keepProfile.IsEnabled=pending!=null&&!working&&!closeRequested;
        bool source=CanChangeVolume&&UsesPulse(true),sink=CanChangeVolume&&UsesPulse(false);
        readVolume.IsEnabled=!volumeWriteRunning&&!localCommandPending&&(source||sink);sourceVolume.IsEnabled=source&&!localCommandPending&&sourceState!=null;sinkVolume.IsEnabled=sink&&!localCommandPending&&sinkState!=null;
        retryPreview.IsVisible=previewRetryRequired&&engine==null;
        retryPreview.IsEnabled=idle;
        testMic.IsEnabled=setup.IsEnabled=testSpeaker.IsEnabled=CanRequestTest;
        stopLocal.IsVisible=offline&&localKind!="preview"&&engine!=null;
        stopLocal.IsEnabled=!working&&!closeRequested&&stopLocal.IsVisible;
        stopLocal.Content=engine?.AudioProcessing.Diagnostic?.Setup is { Busy:false }?"音声調整を終了":"テスト中止";
        if(closeRequested)localState.Text="終了処理中…";
        else if(pending!=null)localState.Text="調整結果の確認待ち（未保存）";
        else if(localCommandPending)localState.Text="OS音量の反映後にテストを開始します…";
        else if(working)localState.Text="音声処理の準備・終了または保存中…";
        else if(volumeWriteRunning)localState.Text="OS音量を反映中…";
        else if(previewRetryRequired&&engine==null)localState.Text="音声デバイスを開始できませんでした．再試行できます．";
        else if(previewDeviceChanged)localState.Text="デバイス変更を反映中…";
        else if(PreviewReady)localState.Text="マイク入力を表示中（録音保存・サーバ送信なし）";
        else if(offline&&engine!=null)localState.Text="ローカル音声テスト実行中";
        else if(engine!=null)localState.Text="会話中：会話の波形を表示します．テストは会話終了後に実行できます．";
        else localState.Text="音声デバイス停止中";
    }
    async Task ReconcilePreview()
    {
        ObserveSetupTab();
        if(PendingSetup!=null)return;
        var action=PreviewPolicy.Next(tabs.SelectedIndex==2,working||volumeWriteRunning||localCommandPending||closeRequested,engine!=null,PreviewReady,previewRetryRequired,previewDeviceChanged);
        if(action==PreviewAction.Close){previewDeviceChanged=false;await Stop(keepDiagnostic:true);return;}
        if(action==PreviewAction.Open){await Start(true,"preview");return;}
        if(tabs.SelectedIndex==2&&volumeReadRequested&&CanChangeVolume&&!volumeWriteRunning)await ReadVolumes();
    }
    async Task StartLocal(string kind)
    {
        if(!CanRequestTest)return;
        ShowSetupTop();
        if(volumeWriteRunning){
            localCommandPending=true;Buttons();
            try{await volumeFlushTask;}
            catch(Exception ex){volumeWriteFailed=true;setupText.Text=Error(ex);}
            finally{localCommandPending=false;Buttons();}
            if(closeRequested)return;
            if(volumeWriteFailed){setupText.Text="OS音量の反映に失敗したため，テストを開始しませんでした．音量を確認してください．";return;}
        }
        if(!CanRequestTest)return;
        if(PreviewReady&&engine?.AudioProcessing.Diagnostic is { } d){
            if(kind!="setup"){
                // Reuse the running duplex stream. No PortAudio close/open for each take.
                try{
                    if(!d.Start(kind))throw new InvalidOperationException("テストを開始できません．");
                    ClearResultComparison();ForgetLocalDiagnostic();localKind=kind;micAutoPlayPending=kind=="Mic";
                    ClearSetupReading();setupText.Text="テストを開始しました．";Buttons();
                }catch(Exception ex){setupText.Text=Error(ex);Buttons();}
                return;
            }
            // Calibration needs the latest AEC settings and a separate retained diagnostic.
            if(!await Stop(keepDiagnostic:true))return;
        }
        if(engine==null&&!working)await Start(true,kind);
    }
    async Task StartMicTest()=>await StartLocal("Mic");
    void FinishSimpleTest(string result)
    {
        micAutoPlayPending=false;
        ClearSetupReading();setupText.Text=result;
        localKind="preview";
        if(tabs.SelectedIndex!=2)_=Stop(keepDiagnostic:true);
        else Buttons();
    }
    bool AdvanceLocalTest(AudioDiagnostic d)
    {
        if(d.Setup is { } s){
            // A retryable failure retains the live device so the stage can be retried.
            if(!LocalTestFlow.FinishSetup(s.Busy,s.CanRetryStage))return false;
            _=Stop(s.HasPendingProfile?s.Instruction:s.Instruction+"\n"+s.Report,true);
            return true;
        }
        var action=LocalTestFlow.Next(localKind,d.Phase,micAutoPlayPending);
        if(action==LocalTestAction.Play){
            // Consume before Play(), so returning to Done cannot replay again.
            micAutoPlayPending=false;
            if(d.HasRecording&&d.Play())return false;
            FinishSimpleTest("マイクテスト：録音を再生できませんでした．\n"+d.Status);
            return true;
        }
        if(action!=LocalTestAction.Finish)return false;
        FinishSimpleTest((d.Phase=="Done"?(localKind=="Mic"?"マイクテスト完了（録音・再生終了）":"スピーカーテスト完了（試験音再生終了）"):"テスト失敗")+"\n"+d.Status);
        return true;
    }
    async Task EndLocal()
    {
        if(working||!offline||engine?.AudioProcessing.Diagnostic is not { } d)return;
        if(d.Setup is { Busy:false } s){await Stop("音声調整を終了しました．\n"+s.Instruction+"\n"+s.Report,true);return;}
        await Stop("テストを中止しました．");
    }
    AudioDiagnostic? LocalDiagnostic=>offline&&engine?.AudioProcessing.Diagnostic is { } d&&(localKind!="preview"||d.HasRecording)?d:lastLocalDiagnostic;
    bool CanSaveLocalDiagnostic=>(engine==null||PreviewReady||offline&&localKind=="setup")&&LocalDiagnostic is { } d&&(d.Setup is { } s?s.CanSaveEchoDiagnostic:!d.Busy&&d.HasRecording&&!micAutoPlayPending);
    void ForgetLocalDiagnostic(){var previous=lastLocalDiagnostic;lastLocalDiagnostic=null;previous?.CloseSetup();}
    void RetainLocalDiagnostic(AudioDiagnostic? d){if(d==null||(!d.HasRecording&&d.Setup==null)||ReferenceEquals(d,lastLocalDiagnostic))return;ForgetLocalDiagnostic();lastLocalDiagnostic=d;}
    async Task SaveLocalDiagnostic()
    {
        if(working||!CanSaveLocalDiagnostic||LocalDiagnostic is not { } d)return;
        // Diagnostic.Save holds the capture lock during file writes; stop preview first.
        if(PreviewReady&&ReferenceEquals(d,engine?.AudioProcessing.Diagnostic)&&!await Stop(keepDiagnostic:true))return;
        await RunBusy(()=>{if(d.Setup is { } s)s.SaveEchoDiagnostic();else d.Save(Path.Combine(directory,"traces"));});
        // Saving diagnostics does not replace the currently displayed adoption decision.
    }
}
