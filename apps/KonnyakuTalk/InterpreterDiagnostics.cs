using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MotionAI.DotNet.UChat;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using Button = Avalonia.Controls.Button;
using ScrollViewer = Avalonia.Controls.ScrollViewer;

namespace VoiceEngine.KonnyakuTalk;
public sealed partial class InterpreterView
{
    readonly TextBox sttUrl=Field("https://…/v1/audio/transcriptions"), sttModel=Field("STT model"), sttKey=Field("STT API key",true);
    readonly Button testJa=new(){Content="日本語 TTS 試聴"},testEn=new(){Content="English TTS test"},testStt=new(){Content="STT 5秒録音テスト"},testRealtime=new(){Content="Realtime テキスト翻訳テスト"},cancelTest=new(){Content="テスト中止"},copyStt=new(){Content="Realtimeと同じGatewayを設定"},saveSettings=new(){Content="設定を端末に保存"};
    readonly TextBlock diagnostics=new(){Text="通訳を停止した状態でテストできます．",TextWrapping=TextWrapping.Wrap}, saved=new(){TextWrapping=TextWrapping.Wrap};
    CancellationTokenSource? diagnosticLife;
    // INTERPRETER_TLS_OPT_IN_V1
    // INTERPRETER_PREVIEW3
    // INTERPRETER_PREVIEW4
    bool testing;
    sealed class SttConfig { public string Url{get;set;}=""; public string Model{get;set;}=""; public string ApiKey{get;set;}=""; }
    sealed class LocalOptions { public bool Native{get;set;}=true; public bool Flip{get;set;}=true; public bool SkipHttpTls{get;set;} public bool NormalizeVolume{get;set;}=true; public bool StreamTts{get;set;} public bool CapturePlayback{get;set;} public int VadSilenceMs{get;set;}=800; public double VadThreshold{get;set;}=0.45; public SttConfig Stt{get;set;}=new(); }
    sealed class DiagnosticFault(string message):Exception(message);
    Control DiagnosticLayout()
    {
        var body=Stack(Label("マイク入力の診断（通訳中も更新）"),bufferStatus,Label("各APIの独立テスト（通訳を停止して実行）"),Label("1．音声合成・再生"),testJa,testEn,Label("2．STT（音声認識）"),copyStt,sttUrl,sttModel,sttKey,Label("マイクに5秒間話してください．言語は自動判定です．"),testStt,Label("3．Realtime（接続と日英翻訳）"),testRealtime,Label("固定テキストを送るため，マイクやTTSは使用しません．"),cancelTest,new Border{Background=Color("#293648"),CornerRadius=new CornerRadius(10),Padding=new Thickness(12),Child=diagnostics});
        body.Margin=new Thickness(12);
        testJa.Click+=async(_,_)=>await RunDiagnostic("Irodori-TTS",ct=>TestTts(ja.Read(),"こんにちは．日本語の音声テストです．",ct));
        testEn.Click+=async(_,_)=>await RunDiagnostic("Kokoro TTS",ct=>TestTts(en.Read(),"Hello. This is an English speech test.",ct));
        testStt.Click+=async(_,_)=>{if(MainActivity.Current?.EnsureMicrophone()!=true){diagnostics.Text="マイク権限を許可して再度テストしてください．";return;}await RunDiagnostic("STT",TestStt);};
        testRealtime.Click+=async(_,_)=>await RunDiagnostic("Realtime",TestRealtime);
        cancelTest.Click+=(_,_)=>diagnosticLife?.Cancel();
        copyStt.Click+=(_,_)=>{try{var u=new Uri(url.Text??"");if(u.Scheme!="wss"||!u.AbsolutePath.EndsWith("/realtime",StringComparison.Ordinal))throw new FormatException();sttUrl.Text=new UriBuilder(u){Scheme="https",Path=u.AbsolutePath[..^8]+"audio/transcriptions",Query="",Fragment=""}.Uri.AbsoluteUri;sttKey.Text=key.Text;diagnostics.Text="同じGatewayのURLとキーを設定しました．公開STTモデル名を入力してください．";}catch{diagnostics.Text="RealtimeのWSS URLを確認してください．";}};
        saveSettings.Click+=(_,_)=>SavePrivateSettings();
        return new ScrollViewer{Content=body};
    }
    UChatSettings BuildConfig(bool hold)
    {
        var c=(imported??new UChatSettings()).WithAudioMode(UChatAudioMode.HalfDuplex);
        c.Url=url.Text?.Trim()??"";c.Model=model.Text?.Trim()??"";c.ApiKey=key.Text??"";c.Voice="";c.GatewayExtensions=extensions.IsChecked==true;c.SkipTlsVerification=skipRealtimeTls.IsChecked==true;c.TranscriptionLanguage="";c.SilenceDurationMs=(int)vadSilence.Value;c.VadThreshold=(float)vadSensitivity.Value;c.TextOnlyOutput=true;c.HoldMicrophoneForTextResponse=hold;c.AecLogEvents=false;c.AecRecordWav=false;c.Instructions=TranslationProtocol.Instructions;c.Endpoint();return c;
    }
    SttConfig ReadStt()=>new(){Url=sttUrl.Text?.Trim()??"",Model=sttModel.Text?.Trim()??"",ApiKey=sttKey.Text??""};
    void LoadLocalOptions()
    {
        try{var p=PrivatePath("interpreter-options.json");if(!File.Exists(p))return;var c=JsonSerializer.Deserialize<LocalOptions>(File.ReadAllText(p),JsonOptions);if(c==null)return;native.IsChecked=c.Native;flip.IsChecked=c.Flip;skipHttpTls.IsChecked=c.SkipHttpTls;normalizeVolume.IsChecked=c.NormalizeVolume;streamTts.IsChecked=c.StreamTts;capturePlayback.IsChecked=c.CapturePlayback;vadSilence.Value=Math.Clamp(c.VadSilenceMs,250,2000);vadSensitivity.Value=double.IsFinite(c.VadThreshold)?Math.Clamp(c.VadThreshold,0.10,0.90):0.45;sttUrl.Text=c.Stt.Url;sttModel.Text=c.Stt.Model;sttKey.Text=c.Stt.ApiKey;}
        catch{saved.Text="診断設定の読み込み失敗";}
    }
    static void SaveJson<T>(string filename,T value)
    {
        var path=PrivatePath(filename);var tmp=path+".tmp";
        try{File.WriteAllText(tmp,JsonSerializer.Serialize(value,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true}));File.Move(tmp,path,true);}finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    void SavePrivateSettings()
    {
        try{var c=BuildConfig(true);var pair=new TtsPair{Ja=ja.Read(),En=en.Read()};var stt=ReadStt();if(stt.Url.Length>0||stt.Model.Length>0||stt.ApiKey.Length>0)ValidateStt(stt);
            SaveJson("voiceengine-import.json",c);SaveJson("interpreter-tts.json",pair);SaveJson("interpreter-options.json",new LocalOptions{Native=native.IsChecked==true,Flip=flip.IsChecked==true,SkipHttpTls=skipHttpTls.IsChecked==true,NormalizeVolume=normalizeVolume.IsChecked==true,StreamTts=streamTts.IsChecked==true,CapturePlayback=capturePlayback.IsChecked==true,VadSilenceMs=(int)vadSilence.Value,VadThreshold=vadSensitivity.Value,Stt=stt});imported=c;saved.Text="端末の非公開領域に保存しました．APIキーも保存されます．";}
        catch(Exception ex){saved.Text="保存失敗: "+Explain(ex);}
    }
    void DiagnosticButtons(){bool idle=!transitioning&&engine==null&&!testing;testJa.IsEnabled=testEn.IsEnabled=testStt.IsEnabled=testRealtime.IsEnabled=copyStt.IsEnabled=saveSettings.IsEnabled=idle;cancelTest.IsEnabled=testing;skipRealtimeTls.IsEnabled=skipHttpTls.IsEnabled=native.IsEnabled=capturePlayback.IsEnabled=normalizeVolume.IsEnabled=streamTts.IsEnabled=vadSilence.IsEnabled=vadSensitivity.IsEnabled=idle;}
    async Task RunDiagnostic(string name,Func<CancellationToken,Task<string>> run)
    {
        if(testing||transitioning||engine!=null)return;
        testing=true;using var c=new CancellationTokenSource();diagnosticLife=c;Buttons();diagnostics.Text=name+" 実行中…";var sw=Stopwatch.StartNew();
        try{var result=await run(c.Token);c.Token.ThrowIfCancellationRequested();diagnostics.Text=$"PASS: {name} ({sw.Elapsed.TotalSeconds:F1}秒)\n{result}";}
        catch(OperationCanceledException)when(c.IsCancellationRequested){diagnostics.Text=name+" 中止";}
        catch(Exception ex){diagnostics.Text="FAIL: "+name+"\n"+Explain(ex);}
        finally{diagnosticLife=null;testing=false;Buttons();}
    }
    static bool HasTlsError(Exception ex)
    {
        for(Exception? e=ex;e!=null;e=e.InnerException)
            if(e is System.Security.Authentication.AuthenticationException)return true;
        return false;
    }
    static string Explain(Exception ex)=>ex switch
    {
        DiagnosticFault d=>d.Message,
        HttpRequestException h when h.StatusCode.HasValue=>"HTTP "+(int)h.StatusCode.Value+"（モデル・voice・APIキー・権限を確認）",
        HttpRequestException h when h.HttpRequestError==System.Net.Http.HttpRequestError.SecureConnectionError || HasTlsError(h)=>"TLS接続失敗（証明書・ホスト名・TLS設定を確認）",
        HttpRequestException=>"HTTP接続失敗（URL・ネットワーク・TLS証明書を確認）",
        FormatException f=>"形式または設定エラー: "+f.Message,
        JsonException=>"JSON応答の解析失敗",
        OperationCanceledException=>"通信タイムアウト",
        TimeoutException=>"応答タイムアウト",
        _=>ex.GetType().Name+"（音声デバイスまたは接続を確認）"
    };
    async Task<string> TestTts(TtsConfig c,string text,CancellationToken token)
    {
        diagnostics.Text="TTS HTTPリクエスト中…";var result=await SynthesizeDetailed(c,text,skipHttpTls.IsChecked==true,normalizeVolume.IsChecked==true,token);var pcm=result.Pcm;
        diagnostics.Text=result.Info+"\nスピーカーで試聴中…";
        // Use a temporary WAV and native playback so this test needs neither Realtime nor a microphone.
        var path=System.IO.Path.Combine(global::Android.App.Application.Context.CacheDir!.AbsolutePath,"interpreter-test-"+Guid.NewGuid().ToString("N")+".wav");
        try{await File.WriteAllBytesAsync(path,TranslationProtocol.PcmToWav(pcm,24000),token);using var player=new global::Android.Media.MediaPlayer();player.SetDataSource(path);await Task.Run(player.Prepare,token);token.ThrowIfCancellationRequested();player.Start();var sw=Stopwatch.StartNew();do{await Task.Delay(80,token);if(sw.Elapsed.TotalSeconds>pcm.Length/48000.0+8)throw new DiagnosticFault("Android試聴の再生タイムアウト");}while(player.IsPlaying);}
        finally{try{File.Delete(path);}catch{}}
        return result.Info+"\n試聴再生終了．実際に音が聞こえたか確認してください．";
    }
    static void ValidateStt(SttConfig c){if(!Uri.TryCreate(c.Url,UriKind.Absolute,out var u)||u.Scheme!="https"||u.UserInfo.Length!=0||u.Fragment.Length!=0||c.Model.Length==0||c.ApiKey.Any(ch=>ch<33||ch>126))throw new DiagnosticFault("STTのHTTPS URL・公開モデル名・APIキーを確認してください．");}
    async Task<string> TestStt(CancellationToken token)
    {
        var c=ReadStt();bool skipTls=skipHttpTls.IsChecked==true;ValidateStt(c);diagnostics.Text="録音中（5秒）．日本語または英語で話してください．";
        var pcm=await Task.Run(()=>RecordFiveSeconds(token),token);diagnostics.Text="録音終了．STT HTTPリクエスト中…";
        using var form=new MultipartFormDataContent();form.Add(new StringContent(c.Model),"model");var file=new ByteArrayContent(TranslationProtocol.PcmToWav(pcm,16000));file.Headers.ContentType=new MediaTypeHeaderValue("audio/wav");form.Add(file,"file","test.wav");
        using var req=new HttpRequestMessage(HttpMethod.Post,c.Url){Content=form};if(c.ApiKey.Length>0)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",c.ApiKey);
        using var res=await HttpFor(skipTls).SendAsync(req,token);res.EnsureSuccessStatusCode();using var doc=JsonDocument.Parse(await res.Content.ReadAsStringAsync(token));if(!doc.RootElement.TryGetProperty("text",out var t)||t.ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(t.GetString()))throw new DiagnosticFault("HTTP成功．ただし認識結果が空です．マイク・STTモデルを確認してください．");return $"HTTP {(int)res.StatusCode}\nTLS証明書検証: {(skipTls?"無効（開発用）":"有効")}\n認識結果: {t.GetString()}";
    }
    static byte[] RecordFiveSeconds(CancellationToken ct)
    {
        const int rate=16000;int min=global::Android.Media.AudioRecord.GetMinBufferSize(rate,global::Android.Media.ChannelIn.Mono,global::Android.Media.Encoding.Pcm16bit);if(min<=0)throw new DiagnosticFault("16kHzマイク入力が利用できません．");
        using var rec=new global::Android.Media.AudioRecord(global::Android.Media.AudioSource.Mic,rate,global::Android.Media.ChannelIn.Mono,global::Android.Media.Encoding.Pcm16bit,Math.Max(min,rate/5));if(rec.State!=global::Android.Media.State.Initialized)throw new DiagnosticFault("マイク初期化失敗");
        var data=new short[rate*5];int pos=0;var sw=Stopwatch.StartNew();try{rec.StartRecording();while(pos<data.Length){ct.ThrowIfCancellationRequested();if(sw.Elapsed.TotalSeconds>10)throw new TimeoutException();int n=rec.Read(data,pos,Math.Min(320,data.Length-pos));if(n<=0)throw new DiagnosticFault("マイク読み込み失敗");pos+=n;}}finally{try{rec.Stop();}catch{}rec.Release();}
        var pcm=new byte[data.Length*2];for(int i=0;i<data.Length;i++)System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i*2,2),data[i]);return pcm;
    }
    async Task<string> TestRealtime(CancellationToken token)
    {
        var cfg=BuildConfig(false);using var e=new UChatEngine(cfg);diagnostics.Text="WebSocket接続・session.updated 待ち…";await e.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(30),token);
        diagnostics.Text="接続成功．テキスト翻訳応答待ち…";if(!e.SendText("こんにちは",false))throw new DiagnosticFault("接続成功．テキストを送信できませんでした．");var sw=Stopwatch.StartNew();
        while(sw.Elapsed.TotalSeconds<60){token.ThrowIfCancellationRequested();if(!e.Connected)throw new DiagnosticFault("Realtime切断: "+e.Status);if(e.Status=="Realtime error")throw new DiagnosticFault("Realtimeが要求を拒否しました．モデル・設定・Gatewayログを確認してください．");var s=e.ResponseSnapshot;if(s.Completed){var t=TranslationProtocol.Parse(s.Text);if(t.SourceLanguage!="ja"||t.TargetLanguage!="en")throw new DiagnosticFault("接続・応答成功．翻訳先の言語が違います．");return "WebSocket / session.updated / text response 成功\nTLS証明書検証: "+(cfg.SkipTlsVerification?"無効（開発用）":"有効")+"\n原文: "+t.SourceText+"\n翻訳: "+t.Text;}await Task.Delay(100,token);}throw new TimeoutException();
    }
}
