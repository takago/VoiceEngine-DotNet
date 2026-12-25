using global::VoiceEngine.Core.Audio;
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;

namespace VoiceEngine.Core.Realtime;

// The only external dependency is a user-configured speech synthesis endpoint.
// Captured PCM never leaves this object. UI/capture are one owner; Read is a render callback.
public sealed partial class AudioSetup : IDisposable
{
    const int Rate=24000, Frame=240;
    internal const int NormalSpeechSeconds=12, NormalSpeechMaxSeconds=18;
    public const string ConfigName="audio-setup-tts.json";
    public const string SpeechText="今日は音声対話のテストをしています．窓の外には明るい空が広がっています．";
    const string OverlapText="こんにちは，私の声が聞こえますか？";
    const string AfterText="ありがとうございます．今日も楽しくお話ししましょう．";
    static readonly string[] Guides={"これから周囲の音を測定します。画面の合図まで静かにしてください。", "画面に赤い文字が表示されたら、その文章を普段の声で読んでください。", "私の声を再生します。話さずに聞いてください。", "私が話している途中で、赤い文字が表示されたら、その文章を読んでください。", "私の声が終わって赤い文字が表示されたら、その文章を読んでください。"};
    const string TrialText="こんにちは。今日はどんな一日でしたか。窓の外には明るい空が広がっています。季節の移り変わりを感じながら、ゆっくり散歩するのもいいですね。好きな本や音楽についても、いろいろお話しできるとうれしいです。それでは、またお話ししましょう。";
    sealed class TtsConfig { public TtsConfig(){} public string Url {get;set;}=""; public string Model {get;set;}=""; public string Voice {get;set;}=""; public string ApiKey {get;set;}=""; }
    readonly object gate=new(); readonly CancellationTokenSource stop=new();
    readonly string path; readonly int taps,maxDelay; readonly bool nearVad, hold, autoTune, confirmSave; readonly float configuredSensitivity; readonly int configuredLookahead;
    readonly AudioSetupTake[] takes={new(),new(),new(),new(),new()};
    float[][]? prompts; float[] test=Array.Empty<float>(), sound=Array.Empty<float>(); int queued, stage, elapsed, target, quietTail, voiceRun; long lastCapture=long.MinValue, phaseStart;
    enum Phase { Preparing, Completed, Failed, Cancelled, RetryWait, Evaluating, SpeechWait, Speaking, Playing, Guide, Countdown, Measuring }
    Phase phase=Phase.Preparing;
    string message="試験音声を生成しています．\n準備ができたら自動で測定を開始します．", report=""; double rms,noise,voice; bool disposed,retryStage; int measurementRevision;
    Task<float[][]>? loading; Task<AecProfile>? evaluation; AecProfile? pendingProfile;
    public AudioSetup(string configPath,string profilePath,RealtimeSettings settings):this(configPath,profilePath,settings,false){}
    public AudioSetup(string configPath,string profilePath,RealtimeSettings settings,bool confirmSave):this(profilePath,settings,token=>Fetch(configPath,token),confirmSave){}
    // Inject prepared prompts in deterministic offline tests, without contacting TTS.
    internal AudioSetup(string profilePath,RealtimeSettings settings,Func<CancellationToken,Task<float[][]>> fetch,bool confirmSave=false){path=profilePath;this.confirmSave=confirmSave;taps=settings.AecTaps;maxDelay=settings.AecMaxDelayMs;nearVad=settings.AecNearEndVadEnabled;hold=settings.AecHoldAdaptationOnDoubleTalk;autoTune=settings.AecAutoTune;configuredSensitivity=settings.AecNearEndVadSensitivity;configuredLookahead=settings.AecOnsetLookaheadMs;phaseStart=Stopwatch.GetTimestamp();var token=stop.Token;loading=ObserveFault(Task.Run(()=>fetch(token)));}
    internal (int Stage,int Samples,int SpeechStart) MeasurementSnapshot {get{lock(gate){var take=takes[Math.Min(stage,takes.Length-1)];return(stage,take.Count,take.SpeechStart);}}}
    static Task<T> ObserveFault<T>(Task<T> task){_=task.ContinueWith(t=>{_=t.Exception;},CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);return task;}
    public bool Busy {get{lock(gate)return phase!=Phase.Completed&&phase!=Phase.Failed&&phase!=Phase.Cancelled;}}
    public bool Succeeded {get{lock(gate)return phase==Phase.Completed;}}
    public bool HasPendingProfile {get{lock(gate)return !disposed&&pendingProfile!=null;}}
    public string PendingProfileReport {get{lock(gate)return pendingProfile?.SetupReport??"";}}
    // Keep the candidate in memory until the caller explicitly accepts it. A save
    // failure leaves the candidate available for retry and the previous file intact.
    public void ResolveProfile(bool accept){lock(gate){
        if(disposed||pendingProfile==null)throw new InvalidOperationException("確認待ちの調整結果がありません．");
        if(accept)AudioProfileStore.Save(path,pendingProfile);
        report=pendingProfile.SetupReport??"";pendingProfile=null;
        message=accept?"新しい調整結果を保存しました．次回の会話接続から使用します．":"新しい調整結果を使用しません．保存済みの設定は変更していません．";
    }}
    internal void CompleteMeasurement(AecProfile profile){lock(gate){
        if(disposed||stop.IsCancellationRequested)return;
        if(confirmSave)pendingProfile=profile;else AudioProfileStore.Save(path,profile);
        report=profile.SetupReport??"";
        Enter(Phase.Completed,confirmSave?"音声自動調整が完了しました．新しい結果を使用するか選んでください．":"音声の調整が完了しました．閉じて音声対話に接続してください．");
    }}
    public bool CanRetryStage {get{lock(gate)return phase==Phase.Failed&&retryStage;}}
    public bool RetryStage(){lock(gate){if(disposed||!CanRetryStage)return false;takes[stage].Reset();measurementRevision++;lastCapture=long.MinValue;retryStage=false;Enter(Phase.RetryWait,"残響が収まるまで待ってください．",2*Rate);return true;}}
    public bool NeedsRender {get{lock(gate)return Busy&&queued<sound.Length;}}
    string TerminalHeading=>phase==Phase.Completed?"完了":phase==Phase.Cancelled?"中止":"失敗";
    public string Heading {get{lock(gate)return !Busy?TerminalHeading:phase==Phase.Preparing?"試験音声の準備":phase==Phase.Evaluating?"6 / 6 自動評価":$"{stage+1} / 6 "+new[]{"環境ノイズ","通常発話","エコー除去","同時発話","発話直後"}[stage];}}
    public string Instruction {get{lock(gate)return message;}}
    // The UI shows only this text in red, and only while speaking is permitted.
    public string ReadingText {get{lock(gate){
        if(phase==Phase.SpeechWait||phase==Phase.Speaking){
            if(stage==1)return SpeechText;
            if(stage==4)return AfterText;
        }
        if(stage==3&&phase==Phase.Playing&&elapsed>=3*Rate&&elapsed<Math.Min(test.Length-Rate,9*Rate))return OverlapText;
        return "";
    }}}
    public string Report {get{lock(gate)return report;}}
    public string Timer {get{lock(gate)return target>0?Math.Ceiling(Math.Max(0,target-elapsed)/(double)Rate)+" 秒":"";}}
    public string Progress {get{lock(gate){int n=phase==Phase.Completed?20:target>0?(int)Math.Min(20,20.0*elapsed/target):0;return new string('#',n).PadRight(20,'-');}}}
    public string Meter {get{lock(gate){int n=(int)Math.Max(0,Math.Min(20,(Db(rms)+60)/3));return new string('#',n).PadRight(20,'-')+$" {Db(rms):F1} dBFS";}}}
    static double Db(double p)=>10*Math.Log10(Math.Max(1e-12,p));
    static double Power(float[] a,int start,int n){double p=0;for(int i=start;i<start+n;i++)p+=a[i]*a[i];return p/Math.Max(1,n);}
    static async Task<float[][]> Fetch(string file,CancellationToken ct){
        if(!File.Exists(file))throw new InvalidOperationException("TTS設定がありません．audio-setup-tts.json を設定してください．");
        if(new FileInfo(file).Length>16384)throw new InvalidOperationException("TTS設定ファイルが大きすぎます．");
        TtsConfig c;try{c=JsonSerializer.Deserialize<TtsConfig>(File.ReadAllText(file),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new FormatException();}catch(JsonException){throw new InvalidOperationException("TTS設定のJSONを確認してください．");}
        if(!Uri.TryCreate(c.Url,UriKind.Absolute,out var url)||!(url.Scheme=="https"||(url.Scheme=="http"&&url.IsLoopback))||url.UserInfo.Length!=0||url.Fragment.Length!=0||string.IsNullOrWhiteSpace(c.Model))throw new InvalidOperationException("TTSのURLとモデルを設定してください．HTTPSまたはlocalhostのHTTPを使用します．");
        using var handler=new HttpClientHandler{AllowAutoRedirect=false};using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(60)};
        var result=new float[Guides.Length+1][];
        for(int i=0;i<result.Length;i++){
            ct.ThrowIfCancellationRequested();var body=new Dictionary<string,object>{{"model",c.Model},{"input",i<Guides.Length?Guides[i]:TrialText},{"response_format","wav"}};if(!string.IsNullOrWhiteSpace(c.Voice))body["voice"]=c.Voice;
            using var req=new HttpRequestMessage(HttpMethod.Post,url){Content=new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json")};if(!string.IsNullOrEmpty(c.ApiKey))req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",c.ApiKey);
            using var res=await http.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);if(!res.IsSuccessStatusCode)throw new InvalidOperationException($"TTS音声生成に失敗しました（HTTP {(int)res.StatusCode}）．設定を確認してください．");
            using var stream=await res.Content.ReadAsStreamAsync().ConfigureAwait(false);using var data=new MemoryStream();var buf=new byte[16384];int n;while((n=await stream.ReadAsync(buf,0,buf.Length,ct).ConfigureAwait(false))>0){if(data.Length+n>12*1024*1024)throw new InvalidOperationException("TTS応答が大きすぎます．");data.Write(buf,0,n);}result[i]=DecodeWav(data.ToArray(),i==Guides.Length?28:12);
        }return result;
    }
    public static float[] DecodeWav(byte[] bytes,int maxSeconds=28){
        using var s=new MemoryStream(bytes);using var r=new BinaryReader(s);string Tag()=>Encoding.ASCII.GetString(r.ReadBytes(4));
        if(bytes.Length<44||Tag()!="RIFF")throw new InvalidOperationException("TTSのWAV形式に対応していません．PCM16 WAVを指定してください．");r.ReadUInt32();if(Tag()!="WAVE")throw new InvalidOperationException("WAV形式ではありません．");
        int fmt=0,ch=0,hz=0,bits=0,offset=-1,length=0;
        while(s.Position+8<=s.Length){string tag=Tag();uint size=r.ReadUInt32();long next=s.Position+size+(size&1);if(next>s.Length+1||s.Position+size>s.Length)throw new InvalidOperationException("WAVデータが壊れています．");if(tag=="fmt "&&size>=16){fmt=r.ReadUInt16();ch=r.ReadUInt16();hz=r.ReadInt32();r.ReadInt32();r.ReadUInt16();bits=r.ReadUInt16();}else if(tag=="data"){offset=(int)s.Position;length=(int)size;}s.Position=Math.Min(s.Length,next);}
        if(fmt!=1||bits!=16||ch<1||ch>2||hz<8000||hz>96000||offset<0||length%(2*ch)!=0)throw new InvalidOperationException("TTSはPCM16のモノラルまたはステレオWAVで出力してください．");
        int frames=length/(ch*2), count=(int)Math.Min(maxSeconds*Rate,(long)frames*Rate/hz);if(count<Rate/4)throw new InvalidOperationException("TTS音声が短すぎます．");var a=new float[count];
        float Sample(int i){i=Math.Max(0,Math.Min(frames-1,i));int at=offset+i*ch*2;double sum=0;for(int c=0;c<ch;c++){int p=at+c*2;sum+=unchecked((short)(bytes[p]|bytes[p+1]<<8))/32768.0;}return (float)(sum/ch);}
        double peak=0;for(int i=0;i<count;i++){double p=i*(double)hz/Rate;int j=(int)p;float v=(float)(Sample(j)*(1-(p-j))+Sample(j+1)*(p-j));a[i]=v;peak=Math.Max(peak,Math.Abs(v));}if(peak<.005)throw new InvalidOperationException("TTS音声が無音です．");float scale=(float)Math.Min(1,.65/peak);for(int i=0;i<count;i++)a[i]*=scale;return a;
    }
    void Enter(Phase p,string m,int samples=0,float[]? clip=null){phase=p;message=m;elapsed=quietTail=voiceRun=0;target=samples;phaseStart=Stopwatch.GetTimestamp();sound=clip??Array.Empty<float>();queued=0;}
    internal static int StageCapacity(int stage,int testSamples)=>stage==0?3*Rate+Frame:stage==1?NormalSpeechMaxSeconds*Rate+Frame:stage==4?48*Rate:Math.Min(48*Rate,testSamples+8*Rate);
    void Guide(){takes[stage].Reserve(StageCapacity(stage,test.Length));Enter(Phase.Guide,"音声案内を聞いてください．",prompts![stage].Length+2*Rate,prompts[stage]);}
    void Countdown(){Enter(Phase.Countdown,stage==1?"まだ話さないでください．赤い文字が出たら読み始めてください．":"静かにしてください．",3*Rate);}
    void Next(){stage++;if(stage<5)Guide();else{Enter(Phase.Evaluating,"自動評価中です．操作は不要です．");var token=stop.Token;evaluation=ObserveFault(Task.Run(()=>Evaluate(takes,taps,maxDelay,nearVad,hold,noise,voice,autoTune,configuredSensitivity,configuredLookahead,token)));}}
    public int Read(float[] dst){lock(gate){Array.Clear(dst,0,dst.Length);if(!NeedsRender)return 0;int n=Math.Min(dst.Length,sound.Length-queued);Array.Copy(sound,queued,dst,0,n);queued+=n;return n;}}
    void Fail(string why){retryStage=prompts!=null&&stage<5&&phase!=Phase.Preparing&&!stop.IsCancellationRequested;Enter(Phase.Failed,why+" 以前の設定は変更していません．"+(retryStage?" この段階だけ再測定できます．":" 必要に応じて再調整してください．"));}
    public void Tick(){lock(gate){if(!Busy)return;try{
        if(loading!=null&&loading.IsCompleted){var l=loading;loading=null;prompts=l.GetAwaiter().GetResult();test=prompts[5];if(test.Length<6*Rate)throw new InvalidOperationException("試験音声が短すぎます．6秒以上の音声が必要です．");Guide();}
        if(evaluation!=null&&evaluation.IsCompleted){var e=evaluation;evaluation=null;var profile=e.GetAwaiter().GetResult();if(disposed||stop.IsCancellationRequested)return;CompleteMeasurement(profile);return;}
        double seconds=(Stopwatch.GetTimestamp()-phaseStart)/(double)Stopwatch.Frequency;if(seconds>(phase==Phase.Preparing?420:phase==Phase.Evaluating?180:Math.Max(25,target/(double)Rate+15))){stop.Cancel();Fail("処理が時間内に完了しませんでした．マイクまたはTTS接続を確認してください．");}
    }catch(Exception e){Fail(e is InvalidOperationException?e.Message:"音声調整に失敗しました（"+e.GetType().Name+"）．");}}}
    public void Observe(float[] m,float[] history,long start){lock(gate){try{rms=Power(m,0,m.Length);if(!Busy||phase==Phase.Preparing||phase==Phase.Evaluating)return;
        if(lastCapture!=long.MinValue&&Math.Abs(start-lastCapture)>Rate/50&&(phase==Phase.Measuring||phase==Phase.Playing||phase==Phase.Speaking||(stage==4&&phase==Phase.SpeechWait))){Fail("録音時刻が不連続です．音声デバイスを確認してください．");return;}lastCapture=start+m.Length;elapsed+=m.Length;
        bool refQuiet=Power(history,0,history.Length)<1e-8;quietTail=refQuiet?quietTail+m.Length:0;
        if(phase==Phase.RetryWait){if(elapsed>=target&&quietTail>=Rate/2)Guide();return;}
        if(phase==Phase.Guide){if(queued>=sound.Length&&elapsed>=target&&quietTail>=Rate/2)Countdown();return;}
        if(phase==Phase.Countdown){if(elapsed<target)return;if(stage==0)Enter(Phase.Measuring,"静かにしてください．",3*Rate);else if(stage==1)Enter(Phase.SpeechWait,"今から下の赤い文章を読んでください．",12*Rate);else Enter(Phase.Playing,stage==2?"静かにAIの音声を聞いてください．":stage==3?"まだ話さずに待ってください．":"AIの音声が終わるまで待ってください．",test.Length+(stage==4?0:2*Rate),test);return;}
        if(phase==Phase.SpeechWait){if(stage==4)takes[stage].Add(m,history);voiceRun=rms>Math.Max(noise*4,1e-9)?voiceRun+1:0;if(voiceRun>=4){if(stage!=4)takes[stage].Add(m,history);else takes[stage].SpeechStart=takes[stage].Count-4*m.Length;Enter(Phase.Speaking,"普段の声で下の赤い文章を読んでください．時間が残っていれば繰り返してください．",(stage==1?NormalSpeechSeconds:6)*Rate);}else if(elapsed>=target)Fail("声を検出できませんでした．入力マイクを確認してください．");return;}
        var t=takes[stage];t.Add(m,history);
        if(stage==0&&elapsed>=target){noise=Power(t.Mic,0,t.Count);if(t.Clipped>24||noise>.01)Fail("周囲の音が大きすぎるか，マイク入力が過大です．");else Next();}
        else if(stage==1){if(elapsed>=target){var powers=new List<double>();for(int i=0;i+Frame<=t.Count;i+=Frame){double p=Power(t.Mic,i,Frame);if(p>Math.Max(noise*4,1e-9))powers.Add(p);}powers.Sort();if(t.Clipped>24)Fail("マイク入力が大きすぎます．入力音量を下げてください．");else if(powers.Count<100&&target<NormalSpeechMaxSeconds*Rate){target=NormalSpeechMaxSeconds*Rate;message="発話量が不足しています．赤い文章をもう一度読んでください．";}else if(powers.Count<100)Fail("十分な発話が録音できませんでした．普段の声で再調整してください．");else{voice=powers[(int)((powers.Count-1)*.75)];Next();}}}
        else if(phase==Phase.Playing){
            if(stage==3&&elapsed>=3*Rate&&elapsed<Math.Min(test.Length-Rate,9*Rate))message="今から下の赤い文章を読んでください．時間が残っていれば繰り返してください．";else if(stage==3&&elapsed>=Math.Min(test.Length-Rate,9*Rate))message="話すのを止め，静かに待ってください．";
            if(elapsed>=target&&queued>=sound.Length&&quietTail>=Rate/2){if(stage==4){Enter(Phase.SpeechWait,"今から下の赤い文章を読んでください．",12*Rate);}else Next();}
        }else if(stage==4&&phase==Phase.Speaking&&elapsed>=target)Next();
    }catch(InvalidOperationException e){Fail(e.Message);}}}
    public bool CanSaveEchoDiagnostic {get{lock(gate)return !disposed&&!Busy&&takes[2].Count>0&&(evaluation==null||evaluation.IsCompleted);}}
    public void SaveEchoDiagnostic(){
        float[] mic,reference;float[]? output;string details;int revision;
        lock(gate){
            if(!CanSaveEchoDiagnostic)return;
            var take=takes[2];revision=measurementRevision;
            mic=new float[take.Count];reference=new float[take.Count];Array.Copy(take.Mic,mic,take.Count);Array.Copy(take.Ref,reference,take.Count);
            output=take.EvaluationOutput==null?null:(float[])take.EvaluationOutput.Clone();
            details=$"Noise {Db(noise):F2} dBFS\nVoice {Db(voice):F2} dBFS\nMic {Db(Power(mic,0,mic.Length)):F2} dBFS\nRef {Db(Power(reference,0,reference.Length)):F2} dBFS\nSamples {mic.Length}\nEvaluation start {take.EvaluationStart} samples\n"+take.EvaluationReport+"\n"+message+"\n"+report;
        }
        string notice;
        try{
            string dir=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,"setup-traces");Directory.CreateDirectory(dir);
            string stem=Path.Combine(dir,"echo-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
            PcmWaveFile.Write(stem+"-mic.wav",Rate,mic,0,mic.Length);PcmWaveFile.Write(stem+"-ref.wav",Rate,reference,0,reference.Length);
            if(output!=null)PcmWaveFile.Write(stem+"-out.wav",Rate,output,0,output.Length);
            File.WriteAllText(stem+".txt",details);notice="診断データを保存しました．\n"+stem;Console.WriteLine("[AudioSetup] Diagnostic: "+stem+"\n"+details);
        }catch(Exception e){notice="診断データを保存できませんでした（"+e.GetType().Name+"）．";}
        lock(gate){if(!disposed&&revision==measurementRevision)report=notice;}
    }
    public void Dispose(){lock(gate){if(disposed)return;disposed=true;pendingProfile=null;stop.Cancel();var pending=new List<Task>();if(loading!=null)pending.Add(loading);if(evaluation!=null)pending.Add(evaluation);if(pending.Count==0)stop.Dispose();else _=Task.WhenAll(pending).ContinueWith(t=>{_=t.Exception;stop.Dispose();},TaskScheduler.Default);if(phase!=Phase.Completed)Enter(Phase.Cancelled,"調整を中止しました．以前の設定は変更していません．");}}
}
