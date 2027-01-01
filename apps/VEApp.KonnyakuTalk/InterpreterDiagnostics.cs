using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using VoiceEngine.Core.Realtime;
using System.Diagnostics;
using System.Text.Json;
using Button = Avalonia.Controls.Button;

using VoiceEngine.ConversationShared;
using VoiceEngine.Speech;
using VoiceEngine.ConversationAndroid;
using static VoiceEngine.ConversationUi.ConversationUi;
using static VoiceEngine.ConversationAndroid.ConversationSettings;
using static VoiceEngine.Speech.SpeechHttp;

namespace VoiceEngine.KonnyakuTalk;
public sealed partial class InterpreterView
{
    readonly Button testJa=new(){Content="日本語を試聴"},testEn=new(){Content="英語を試聴"},testRealtime=new(){Content="接続・翻訳試験"},cancelTest=new(){Content="試験中止"},saveSettings=new(){Content="設定を保存"};
    readonly TextBlock diagnostics=new(){Text="通訳を停止した状態で試験できます．",TextWrapping=TextWrapping.Wrap}, saved=new(){TextWrapping=TextWrapping.Wrap};
    CancellationTokenSource? diagnosticLife;

    bool testing;
    // Older options files may contain obsolete fields; JSON deserialization ignores them.
    sealed class LocalOptions { public bool Native{get;set;}=true; public bool Flip{get;set;}=true; public bool SkipHttpTls{get;set;} public bool NormalizeVolume{get;set;}=true; [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool StreamTts{get;set;} public bool CapturePlayback{get;set;} public int VadSilenceMs{get;set;}=800; public double VadThreshold{get;set;}=0.45; public int JapaneseLevel{get;set;}=1; public int EnglishLevel{get;set;}=1; }
    readonly TextBlock realtimeResult=ResultText(), jaResult=ResultText(), enResult=ResultText();
    TextBlock? activeResult;
    Control SettingsLayout()
    {
        TextButton(testRealtime,"接続・翻訳試験");TextButton(testJa,"日本語を試聴");TextButton(testEn,"英語を試聴");
        var body=Stack(new TextBlock{Text="設定",FontSize=24,FontWeight=FontWeight.SemiBold},Label("通訳を停止して設定・試験を行ってください．変更は保存し，次回接続から適用します．"),
            Section("リアルタイム通信","接続と翻訳の確認",LabeledField("URL（WSS）",url),LabeledField("モデル名",model),LabeledField("APIキー",key),LabeledField("文字起こしモデル",sttModel),testRealtime,ResultBox(realtimeResult)),
            Section("日本語音声合成","日本語の音声合成・再生",ja.Layout(),testJa,ResultBox(jaResult)),
            Section("英語音声合成","英語の音声合成・再生",en.Layout(),testEn,ResultBox(enResult)),
            Section("通訳・表示","翻訳先の言語レベルを手動で設定します．意味・数字・名前は維持するよう指示します．",LabeledField("日本語の言語レベル",jaLevel),LabeledField("英語の言語レベル",enLevel),flip),
            Section("発話検出","無音時間を長くすると文が途中で切れにくくなります．しきい値を下げると小さい声に反応しやすくなります．",vadSilenceLabel,vadSilence,vadSensitivityLabel,vadSensitivity),
            Section("音声処理","Android標準のエコーキャンセル（AEC）を推奨します．再生中の入力保留とストリーミングは試験機能です．音声合成の設定ごとに対応する転送方式を選択してください．",native,capturePlayback,normalizeVolume),
            new Expander{Header="通信セキュリティ",HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,Content=Stack(skipRealtimeTls,skipHttpTls,Label("警告：証明書検証の無効化は信頼できる開発環境に限ってください．"))},
            new Expander{Header="診断情報",HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,Content=Stack(bufferStatus,ResultBox(diagnostics))},
            Label("設定保存ではAPIキーも端末の非公開領域に保存されます．"));
        body.Margin=new Thickness(12);body.Spacing=12;
        diagnostics.PropertyChanged+=(_,e)=>{if(e.Property==TextBlock.TextProperty&&activeResult!=null){activeResult.Text=diagnostics.Text;activeResult.Foreground=Color(diagnostics.Text?.StartsWith("成功：",StringComparison.Ordinal)==true?"#86EFAC":diagnostics.Text?.StartsWith("失敗：",StringComparison.Ordinal)==true?"#FCA5A5":"#DCE5EF");}};
        testJa.Click+=async(_,_)=>await RunInline(jaResult,"日本語音声合成",ct=>TestTts(ja.Read(),"こんにちは．日本語の試聴用音声です．",ct));
        testEn.Click+=async(_,_)=>await RunInline(enResult,"英語音声合成",ct=>TestTts(en.Read(),"Hello. This is an English speech test.",ct));
        testRealtime.Click+=async(_,_)=>await RunInline(realtimeResult,"リアルタイム通信",TestRealtime);
        cancelTest.Click+=(_,_)=>diagnosticLife?.Cancel();
        saveSettings.Click+=(_,_)=>SavePrivateSettings();
        return body;
    }
    async Task RunInline(TextBlock result,string name,Func<CancellationToken,Task<string>> run){
        if(testing||transitioning||engine!=null)return;
        activeResult=result;try{await RunDiagnostic(name,run);}finally{activeResult=null;}
    }
    RealtimeSettings BuildConfig(bool hold)
    {
        var c=(imported??new RealtimeSettings()).WithAudioMode(RealtimeAudioMode.HalfDuplex);
        c.Url=url.Text?.Trim()??"";c.Model=model.Text?.Trim()??"";c.ApiKey=key.Text??"";c.Voice="";c.TranscriptionModel=sttModel.Text?.Trim()??"";c.SkipTlsVerification=skipRealtimeTls.IsChecked==true;c.TranscriptionLanguage="";c.SilenceDurationMs=(int)vadSilence.Value;c.VadThreshold=(float)vadSensitivity.Value;c.TextOnlyOutput=true;c.HoldMicrophoneForTextResponse=hold;c.AecLogEvents=false;c.AecRecordWav=false;c.Instructions=TranslationProtocol.InstructionsFor(jaLevel.SelectedIndex,enLevel.SelectedIndex);c.Endpoint();return c;
    }
    void LoadLocalOptions()
    {
        try{var p=PrivatePath("interpreter-options.json");if(!File.Exists(p))return;var c=JsonSerializer.Deserialize<LocalOptions>(File.ReadAllText(p),JsonOptions);if(c==null)return;native.IsChecked=c.Native;flip.IsChecked=c.Flip;skipHttpTls.IsChecked=c.SkipHttpTls;normalizeVolume.IsChecked=c.NormalizeVolume;if(c.StreamTts){ja.ApplyLegacyDelivery(TtsDelivery.SseWave);en.ApplyLegacyDelivery(TtsDelivery.PcmWaveStream);}capturePlayback.IsChecked=c.CapturePlayback;vadSilence.Value=Math.Clamp(c.VadSilenceMs,250,2000);vadSensitivity.Value=double.IsFinite(c.VadThreshold)?Math.Clamp(c.VadThreshold,0.10,0.90):0.45;jaLevel.SelectedIndex=TranslationProtocol.NormalizeLevel(c.JapaneseLevel);enLevel.SelectedIndex=TranslationProtocol.NormalizeLevel(c.EnglishLevel);}
        catch{saved.Text="設定の読み込みに失敗しました．";}
    }
    void SavePrivateSettings()
    {
        try{var c=BuildConfig(true);var pair=new TtsPair{Ja=ja.Read(),En=en.Read()};
            SaveJson("voiceengine-import.json",c);SaveJson("interpreter-tts.json",pair);SaveJson("interpreter-options.json",new LocalOptions{Native=native.IsChecked==true,Flip=flip.IsChecked==true,SkipHttpTls=skipHttpTls.IsChecked==true,NormalizeVolume=normalizeVolume.IsChecked==true,CapturePlayback=capturePlayback.IsChecked==true,VadSilenceMs=(int)vadSilence.Value,VadThreshold=vadSensitivity.Value,JapaneseLevel=TranslationProtocol.NormalizeLevel(jaLevel.SelectedIndex),EnglishLevel=TranslationProtocol.NormalizeLevel(enLevel.SelectedIndex)});imported=c;saved.Text="端末の非公開領域に保存しました．APIキーも保存されます．";}
        catch(Exception ex){saved.Text="保存失敗："+Explain(ex);}
    }
    void DiagnosticButtons(){bool idle=!transitioning&&engine==null&&!testing;testJa.IsEnabled=testEn.IsEnabled=testRealtime.IsEnabled=saveSettings.IsEnabled=idle;cancelTest.IsEnabled=testing;cancelTest.IsVisible=testing;saveSettings.IsVisible=!testing;url.IsEnabled=model.IsEnabled=key.IsEnabled=sttModel.IsEnabled=flip.IsEnabled=idle;ja.SetEditable(idle);en.SetEditable(idle);skipRealtimeTls.IsEnabled=skipHttpTls.IsEnabled=native.IsEnabled=capturePlayback.IsEnabled=normalizeVolume.IsEnabled=vadSilence.IsEnabled=vadSensitivity.IsEnabled=jaLevel.IsEnabled=enLevel.IsEnabled=idle;}
    async Task RunDiagnostic(string name,Func<CancellationToken,Task<string>> run)
    {
        if(testing||transitioning||engine!=null)return;
        testing=true;using var c=new CancellationTokenSource();diagnosticLife=c;Buttons();diagnostics.Text=name+" 実行中…";var sw=Stopwatch.StartNew();
        try{var result=await run(c.Token);c.Token.ThrowIfCancellationRequested();diagnostics.Text=$"成功： {name} ({sw.Elapsed.TotalSeconds:F1}秒)\n{result}";}
        catch(OperationCanceledException)when(c.IsCancellationRequested){diagnostics.Text=name+" 中止";}
        catch(Exception ex){diagnostics.Text="失敗： "+name+"\n"+Explain(ex);}
        finally{diagnosticLife=null;testing=false;Buttons();}
    }
    Task<string> TestTts(TtsConfig c,string text,CancellationToken token)
        => ConversationAudioTest.TestTts(c,text,skipHttpTls.IsChecked==true,normalizeVolume.IsChecked==true,value=>diagnostics.Text=value,token);
    async Task<string> TestRealtime(CancellationToken token)
    {
        var cfg=BuildConfig(false);using var e=new RealtimeEngine(cfg);diagnostics.Text="WebSocket接続・session.updated 待ち…";await e.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(30),token);
        diagnostics.Text="接続成功．テキスト翻訳応答待ち…";if(!e.SendText("こんにちは",false))throw new DiagnosticFault("接続成功．テキストを送信できませんでした．");var sw=Stopwatch.StartNew();
        while(sw.Elapsed.TotalSeconds<60){token.ThrowIfCancellationRequested();if(!e.Connected)throw new DiagnosticFault("Realtime切断: "+e.Status);if(e.Status=="Realtime error")throw new DiagnosticFault("Realtimeが要求を拒否しました．モデル・設定・Gatewayログを確認してください．");var s=e.ResponseSnapshot;if(s.Completed){var t=TranslationProtocol.Parse(s.Text);if(t.SourceLanguage!="ja"||t.TargetLanguage!="en")throw new DiagnosticFault("接続・応答成功．翻訳先の言語が違います．");return "WebSocket / session.updated / text response 成功\nTLS証明書検証: "+(cfg.SkipTlsVerification?"無効（開発用）":"有効")+"\n原文: "+t.SourceText+"\n翻訳: "+t.Text;}await Task.Delay(100,token);}throw new TimeoutException();
    }
}
