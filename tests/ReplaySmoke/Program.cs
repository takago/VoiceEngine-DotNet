using VoiceEngine.Core.Realtime;
using System.Text.Json;

static RealtimeSettings Settings(string path)
{
    if(path=="-")return new RealtimeSettings();
    using var doc=JsonDocument.Parse(File.ReadAllText(path));var root=doc.RootElement;
    if(root.TryGetProperty("chat",out var chat))root=chat;
    return root.Deserialize<RealtimeSettings>()??throw new FormatException("Invalid settings");
}
static void Need(bool ok,string message){if(!ok)throw new Exception(message);}
static double? Metric(TraceReplayResult r,string name)=>r.Metrics.Single(m=>m.Name==name).Value;
if(args.Length>0&&args[0]=="stress"){
    try{
        if(args.Length is not (4 or 6)||!int.TryParse(args[3],out int look)||look<0||look>1000||look%10!=0)throw new ArgumentException("Usage: stress NAME PREFIX LOOKAHEAD_MS [TAPS nominal|fitted|oracle]");
        int taps=args.Length==6?int.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture):1024;
        var r=TraceReplay.CompareStress(args[1],args[2],new RealtimeSettings{AecOnsetLookaheadMs=look,AecTaps=taps},profileKind:args.Length==6?args[5]:"nominal");
        Console.WriteLine(r.Current.Summary);foreach(var m in r.Current.Metrics)Console.WriteLine(m.Name+": "+m.Display);Console.WriteLine("CSV: "+r.CsvPath);return 0;
    }catch(Exception ex){Console.Error.WriteLine("Stress failed: "+ex.GetType().Name+": "+ex.Message);return 1;}
}
if(args.Length>0){
    try{
        if(args.Length is <4 or >5||args[0] is not ("trace" or "synthetic"))throw new ArgumentException("Usage: trace STEM PREFIX SETTINGS_B [SETTINGS_A] | synthetic - PREFIX SETTINGS_B [SETTINGS_A]; settings '-' = defaults");
        var r=TraceReplay.Compare(args[0]=="synthetic"?null:args[1],args[2],Settings(args[3]),args.Length==5?Settings(args[4]):null);
        Console.WriteLine(r.Current.Summary);foreach(var m in r.Current.Metrics)Console.WriteLine(m.Name+": "+m.Display);Console.WriteLine("CSV: "+r.CsvPath);
        return 0;
    }catch(Exception ex){Console.Error.WriteLine("Replay failed: "+ex.GetType().Name);return 1;}
}
string dir=Path.Combine(Path.GetTempPath(),"voiceengine-replay-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try{
    // Verify scoring independently of DSP behavior: exact delayed copy, known missing onset, silence.
    var near=new float[9*24000];var output=new float[near.Length];const int delay=80*24;
    Array.Fill(near,.1f,3*24000,2*24000);Array.Fill(near,.1f,7*24000,24000);
    Array.Copy(near,3*24000+480,output,3*24000+480+delay,2*24000-480);
    Array.Copy(near,7*24000,output,7*24000+delay,24000);
    Array.Fill(output,.1f,24000+delay,240);
    var score=new TraceReplayResult("",true,true,true,0,0,0,0);TraceReplay.ScoreSynthetic(near,output,80,score);
    Need(Metric(score,"発話保持（合成・相関指標）")==99&&Metric(score,"冒頭欠落（合成・未検出は—）")==20,"known onset and retention");
    Need(Math.Abs(Metric(score,"エコー漏れ（合成・-45 dBFS以上）")!.Value-100.0/280)<1e-9,"known leak frame");
    Need(Metric(score,"近端のみ発話保持（合成・相関指標）")==100,"near-only retention");
    var silent=new TraceReplayResult("",true,true,true,0,0,0,0);TraceReplay.ScoreSynthetic(near,new float[near.Length],80,silent);
    Need(Metric(silent,"発話保持（合成・相関指標）")==0&&Metric(silent,"冒頭欠落（合成・未検出は—）")==null,"no onset detection must be missing");
    // Quiet labelled signal must be evaluated, a wholly lost burst counted separately,
    // and post-speech leakage evaluated even when the first burst is detected.
    var weak=new float[12*240];var weakOut=new float[weak.Length];var labels=new byte[12];
    for(int f=1;f<=2;f++){labels[f]=2;Array.Fill(weak,.001f,f*240,240);}
    labels[3]=4;Array.Fill(weakOut,.01f,4*240,240);
    for(int f=5;f<=6;f++){labels[f]=2;Array.Fill(weak,.001f,f*240,240);}
    Array.Copy(weak,2*240,weakOut,3*240,240);
    var stressScore=new TraceReplayResult("",true,true,true,0,0,0,0);TraceReplay.ScoreStress(weak,weakOut,labels,10,stressScore);
    Need(Metric(stressScore,"発話保持（ストレス・相関指標）")==25&&Metric(stressScore,"割り込み発話数")==2&&Metric(stressScore,"未検出発話数")==1,"quiet labelled bursts and missed onset");
    Need(Metric(stressScore,"最大冒頭欠落（検出発話のみ）")==10&&Metric(stressScore,"発話直後漏れ（-45 dBFS以上）")==100,"stress delay and post speech leakage");
    var c=new RealtimeSettings{AecOnsetLookaheadMs=80};var result=TraceReplay.Compare(null,Path.Combine(dir,"synthetic"),c,c);
    Need(result.Baseline!=null&&File.ReadAllBytes(result.Baseline.OutputPath).SequenceEqual(File.ReadAllBytes(result.Current.OutputPath)),"same synthetic settings must give identical PCM");
    Need(Metric(result.Current,"実効先読み")==80&&Metric(result.Current,"同時発話・評価フレーム")>0&&Metric(result.Current,"エコーのみ・評価フレーム")>0,"synthetic labels and delay");
    Need(File.ReadAllLines(result.CsvPath).Length==result.Current.Metrics.Count+1,"CSV rows");
    bool refused=false;try{TraceReplay.Compare(null,Path.Combine(dir,"synthetic"),c);}catch(IOException){refused=true;}Need(refused,"no overwrite");
    string stem=Path.Combine(dir,"recorded");
    void Wave(string path,short v){using var w=new BinaryWriter(File.Create(path));w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));w.Write(36+480);w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(24000);w.Write(48000);w.Write((short)2);w.Write((short)16);w.Write(System.Text.Encoding.ASCII.GetBytes("data"));w.Write(480);for(int i=0;i<240;i++)w.Write(v);}
    Wave(stem+"-mic.wav",0);Wave(stem+"-ref.wav",0);Wave(stem+"-out.wav",0);
    File.WriteAllText(stem+"-frames.csv","timestamp_samples,playback_active\n1000,False\n");
    File.WriteAllText(stem+"-events.jsonl","{\"name\":\"capture_reset\",\"timestamp_samples\":1000}\n{\"name\":\"capture_reset\",\"timestamp_samples\":1001}\n{\"name\":\"Gateway speech_started\",\"timestamp_samples\":1000}\n");
    var real=TraceReplay.Compare(stem,Path.Combine(dir,"real"),c);
    Need(Metric(real.Current,"capture_reset適用")==1&&Metric(real.Current,"capture_reset未適用")==1&&Metric(real.Current,"その他の未再現イベント")==1,"event matching");
    Need(Metric(real.Current,"録音OUTとの差分RMS")==0&&Metric(real.Current,"録音OUTと不一致")==0,"zero PCM comparison");
    Need(!real.Current.Metrics.Any(m=>m.Name.StartsWith("発話保持")),"unlabelled recording must not infer recall");
    using var cancel=new CancellationTokenSource();cancel.Cancel();bool cancelled=false;try{TraceReplay.Compare(null,Path.Combine(dir,"cancel"),c,c,cancellationToken:cancel.Token);}catch(OperationCanceledException){cancelled=true;}Need(cancelled&&!File.Exists(Path.Combine(dir,"cancel-B.wav")),"cancel before output");
    Console.WriteLine("Replay comparison, labels, events, CSV, no overwrite and cancellation: PASS");return 0;
}finally{Directory.Delete(dir,true);}
