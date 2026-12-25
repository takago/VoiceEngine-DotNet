using System.Text;
using VoiceEngine.Desktop;
using VoiceEngine.Tester;
using VoiceEngine.Core.Realtime;
static void Require(bool ok,string msg){if(!ok)throw new Exception(msg);}
const string sampleQuality="ERLE 29.8 dB（雑音補正参考 20.3 dB） / 遅延 68.8 ms / 相関 0.52\nVAD感度 0.55 / 先読み 80 ms / 最終PCMの発話保持 45% / エコー漏れ 0% / 冒頭欠落 170 ms（合成評価）";
string? Grade(string report)=>SetupQuality.Overall(SetupQuality.Rows(report));
Require(Grade(sampleQuality)?.StartsWith("要改善")==true,"poor speech and onset warnings");
Require(Grade(sampleQuality.Replace("29.8","29,8").Replace("45%","45 %"))==Grade(sampleQuality),"culture variants");
Require(Grade("ERLE 30 dB")==null&&Grade(sampleQuality.Replace("45%","145%"))==null,"unknown or invalid report ungraded");
Require(Grade(sampleQuality.Replace("45%","85%").Replace("170 ms","30 ms"))!.Contains("参考指標は良好"),"all good");
var tableRows=SetupQuality.Rows(sampleQuality+"\n同時発話区間の有音 1670 ms（実測，正解ラベルなし）");
Require(tableRows.Length==10&&tableRows[0].Value=="29.8 dB"&&tableRows[0].Grade=="良好"&&tableRows[1].Grade=="要改善"&&tableRows[3].Grade=="要改善","comparison rows match grades");
Require(tableRows[4].Value=="20.3 dB"&&tableRows[5].Value=="68.8 ms"&&tableRows[6].Value=="0.52"&&tableRows[7].Value=="0.55"&&tableRows[8].Value=="80 ms"&&tableRows[9].Value=="1670 ms","supplementary metrics parsed");
Require(tableRows.Skip(4).All(r=>r.Grade==""),"supplementary values never graded");
Require(SetupQuality.Rows("").All(r=>r.Value=="—"&&r.Grade==""),"missing saved result stays unknown");
Require(SetupQuality.Rows(sampleQuality.Replace("45%","145%"))[1].Value=="—","out of range metric not graded");
Require(SetupQuality.SavedReport("未調整：音声自動調整をおすすめします．")==""&&SetupQuality.SavedReport("保存済み：2026-12-23 12:00\n遅延 42 ms / VAD 0.50 / 先読み 0 ms\n"+sampleQuality)==sampleQuality,"saved report separated from tuning metadata");
var monitor=new AudioMonitor();var processor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex){Monitor=monitor};
var reference=new float[240];var pcm=new byte[480];for(int i=0;i<240;i++){reference[i]=.1f;short v=(short)(1000*Math.Sin(i*.15));pcm[i*2]=(byte)v;pcm[i*2+1]=(byte)(v>>8);}
processor.RequestLiveTuning(new AudioLiveTuning(.3f,true,true,false));processor.WriteRender(reference,240,0,true);processor.BeginCapture(0);processor.ProcessCapture(pcm);
var snapshot=monitor.Snapshot();Require(snapshot.Frames.Length==1,"monitor frame");Require(Math.Abs(snapshot.Frames[0].Sensitivity-.3)<1e-5,"live tuning");Require(snapshot.Envelope.GetLength(0)==4&&snapshot.Envelope.GetLength(1)==20,"four channels");Require(Math.Abs(snapshot.Envelope[1,0,1]-.1)<1e-5,"reference monitor");
// Exact RMS / peak for reference, and timestamp-based gaps rather than compressed time.
Require(Math.Abs(snapshot.LatestLevels[1].RmsDbfs+20)<1e-4,"reference RMS");
Require(Math.Abs(snapshot.LatestLevels[1].PeakDbfs+20)<1e-4,"reference peak");
Require(snapshot.StartTimestamp==0&&snapshot.EndTimestamp==240&&snapshot.MissingSamples==0,"initial time axis");
Require(snapshot.ColumnPresent.All(x=>x),"initial presence");
Require(snapshot.Frames[0].VadEnabled&&snapshot.Frames[0].HoldOnDoubleTalk&&!snapshot.Frames[0].LogEvents,"active tuning flags");
processor.RequestLiveTuning(new AudioLiveTuning(.6f,false,false,true));
processor.BeginCapture(2400);processor.ProcessCapture(new byte[480]);
var gap=monitor.Snapshot(2,220);Require(gap.Frames.Length==2&&gap.StartTimestamp==0&&gap.EndTimestamp==2640,"forward gap axis");
Require(gap.MissingSamples==2160&&gap.ColumnPresent.Count(x=>x)==40,"forward gap preserved");
Require(gap.LatestLevels[0].RmsDbfs==-120&&gap.LatestLevels[0].PeakDbfs==-120,"silence floor");
Require(!gap.Frames[^1].VadEnabled&&!gap.Frames[^1].HoldOnDoubleTalk&&gap.Frames[^1].LogEvents&&Math.Abs(gap.Frames[^1].Sensitivity-.6)<1e-5,"changed tuning flags");
var clipped=monitor.Snapshot(.05,100);Require(clipped.StartTimestamp==1440&&clipped.MissingSamples==960&&clipped.Frames.Length==1,"clipped time window");
processor.LogEvent("Gateway speech_started",2500);processor.LogEvent("private test string",2501);
Require(monitor.RecentEvents().Any(e=>e.Name=="Gateway speech_started"&&e.Timestamp==2500)&&monitor.RecentEvents().All(e=>e.Name!="private test string"),"event selection");
processor.BeginCapture(0);processor.ProcessCapture(new byte[480]);
var reset=monitor.Snapshot();Require(reset.TimelineResets==1&&reset.Frames.Length==1&&reset.MissingSamples==0,"backward reanchor starts new timeline");
// Monitoring must not change the actual PCM. Run both bridges on identical input.
var plain=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex);
var observed=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex){Monitor=new AudioMonitor()};
var rng=new Random(557);var render=new float[240];var raw=new byte[480];
for(int f=0;f<1010;f++){
    rng.NextBytes(raw);for(int j=0;j<render.Length;j++)render[j]=(float)(rng.NextDouble()*.2-.1);
    long at=f*240L;plain.WriteRender(render,240,at,f==0);observed.WriteRender(render,240,at,f==0);
    plain.BeginCapture(at);observed.BeginCapture(at);var a=(byte[])raw.Clone();var b=(byte[])raw.Clone();
    plain.ProcessCapture(a);observed.ProcessCapture(b);Require(a.SequenceEqual(b),"monitor changes PCM");
}
var ring=observed.Monitor!.Snapshot(10,600);Require(ring.Frames.Length==1000&&ring.StartTimestamp==2400&&ring.EndTimestamp==242400&&ring.MissingSamples==0,"monitor ring rollover");
string dir=Path.Combine(Path.GetTempPath(),"voiceengine-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try{
    string stem=Path.Combine(dir,"test"),outPath=stem+"-replay.wav";
    void Wave(string path,short v){using var w=new BinaryWriter(File.Create(path));w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+4800);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(24000);w.Write(48000);w.Write((short)2);w.Write((short)16);w.Write(Encoding.ASCII.GetBytes("data"));w.Write(4800);for(int i=0;i<2400;i++)w.Write(v);}
    Wave(stem+"-mic.wav",500);Wave(stem+"-ref.wav",0);var config=new RealtimeSettings();var m=new AudioMonitor();TraceReplay.Run(stem,outPath,config,m);Require(TraceReplay.ReadTraceWave(outPath).Length==2400,"replay length");Require(m.Snapshot().Frames.Length==10,"replay monitor");
    bool refused=false;try{TraceReplay.Run(stem,outPath,config);}catch(IOException){refused=true;}Require(refused,"no overwrite");
}finally{Directory.Delete(dir,true);}
// Default selection and pactl parsing: no audio hardware or OS volume writes.
var devices=new[]{new DesktopDevice(0,"default","ALSA",2,2,true,true),new DesktopDevice(1,"DefaultSource","PulseAudio",2,0,false,false),new DesktopDevice(2,"Default Sink","PulseAudio",0,2,false,false)};
var selected=PulseAudioVolume.SelectInitial(devices,true);Require(selected.Input?.Index==1&&selected.Output?.Index==2,"Pulse default pair preferred");
selected=PulseAudioVolume.SelectInitial(devices,false);Require(selected.Input?.Index==0&&selected.Output?.Index==0,"other OS defaults unchanged");
selected=PulseAudioVolume.SelectInitial(devices.Take(2).ToArray(),true);Require(selected.Input?.Index==0&&selected.Output?.Index==0,"incomplete Pulse pair fallback");
Require(PulseAudioVolume.ParseChannelPercents("Volume: front-left: 25943 / 40% / -24.15 dB, front-right: 65536 / 100% / 0.00 dB").SequenceEqual(new[]{40,100}),"pactl volume parser");
bool invalidVolume=false;try{PulseAudioVolume.ParseChannelPercents("unexpected output");}catch(FormatException){invalidVolume=true;}Require(invalidVolume,"invalid pactl output refused");
// Idle offline level check uses the same pre-AEC MIC/REF monitor, without recording or network.
var previewDiagnostic=new AudioDiagnostic();var previewMonitor=new AudioMonitor();
var previewProcessor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex){Diagnostic=previewDiagnostic,Monitor=previewMonitor};
var previewPcm=new byte[480];var previewRef=Enumerable.Repeat(.125f,240).ToArray();
for(int i=0;i<240;i++){previewPcm[2*i]=0;previewPcm[2*i+1]=16;} // PCM16 +4096 = 0.125
var previewOriginal=(byte[])previewPcm.Clone();
previewProcessor.WriteRender(previewRef,240,0,true);previewProcessor.BeginCapture(0);previewProcessor.ProcessCapture(previewPcm);
var previewSnapshot=previewMonitor.Snapshot(5,600);
Require(previewDiagnostic.Phase=="Idle"&&!previewDiagnostic.HasRecording&&!previewDiagnostic.NeedsRender,"preview must not record or play");
Require(previewSnapshot.Frames.Length==1&&previewSnapshot.Frames[0].SetupMode,"preview diagnostic telemetry");
Require(Math.Abs(previewSnapshot.LatestLevels[0].RmsDbfs-20*Math.Log10(.125))<1e-4&&Math.Abs(previewSnapshot.LatestLevels[1].RmsDbfs-20*Math.Log10(.125))<1e-4,"preview MIC/REF levels");
Require(previewOriginal.SequenceEqual(previewPcm)&&previewDiagnostic.Start("Mic"),"preview leaves PCM untouched and permits recording");
// Reuse the existing offline microphone diagnostic, then play twice and record again.
var diag=new AudioDiagnostic();var micTest=new float[240];var refTest=new float[240];Require(diag.Start("Mic")&&!diag.Play(),"mic start and playback gated");
for(int f=0;f<1400&&diag.Busy;f++){Array.Fill(micTest,diag.Phase=="Speak"?.3f:.001f);diag.Observe(micTest,refTest,0,f*240L);}
Require(diag.HasRecording&&diag.Phase=="Done","offline mic recording complete");
for(int run=0;run<2;run++){
    Require(diag.Play()&&!diag.Start("Mic"),"repeat playback; recording gated while playing");int played=0;
    for(int f=0;f<1000&&diag.Busy;f++){int n=diag.Read(refTest);played+=n;Require(refTest.All(v=>Math.Abs(v)<=.181f),"playback peak safety");diag.Observe(micTest,refTest,0,f*240L);}
    Require(played==7*24000&&diag.Phase=="Done"&&diag.HasRecording,"repeat playback complete");
}
Require(diag.Start("Mic")&&!diag.HasRecording,"new recording clears previous take");
// Finite local tests return to preview after terminal completion.
Require(LocalTestFlow.Next(SessionKind.Preview,"Idle",false)==LocalTestAction.Wait,"preview stays active");
Require(LocalTestFlow.Next(SessionKind.Mic,"Speak",true)==LocalTestAction.Wait,"capture waits");
Require(LocalTestFlow.Next(SessionKind.Mic,"Done",true)==LocalTestAction.Play,"recording completion triggers playback");
Require(LocalTestFlow.Next(SessionKind.Mic,"Playback",false)==LocalTestAction.Wait,"playback not interrupted");
Require(LocalTestFlow.Next(SessionKind.Mic,"Done",false)==LocalTestAction.Finish,"playback completion");
Require(LocalTestFlow.Next(SessionKind.Mic,"Failed",true)==LocalTestAction.Finish,"failed capture never plays");
Require(LocalTestFlow.Next(SessionKind.Speaker,"Done",false)==LocalTestAction.Finish,"speaker test completion");
Require(!LocalTestFlow.FinishSetup(true,false)&&!LocalTestFlow.FinishSetup(false,true)&&LocalTestFlow.FinishSetup(false,false),"setup completion / retry policy");
// Coalesce drag updates independently; new values during a write are not lost.
var volumeQueue=new VolumeChangeQueue();
Require(!volumeQueue.HasPending&&!volumeQueue.TryTake(out _,out _),"volume queue initially empty");
volumeQueue.Enqueue(true,20);volumeQueue.Enqueue(true,35);volumeQueue.Enqueue(false,70);
Require(volumeQueue.Revision==3&&volumeQueue.TryTake(out bool isInput,out int pct)&&isInput&&pct==35,"latest input wins");
volumeQueue.Enqueue(true,42);Require(volumeQueue.Has(true)&&volumeQueue.Has(false),"new drag during write retained");
Require(volumeQueue.TryTake(out isInput,out pct)&&isInput&&pct==42,"latest in-flight input");
Require(volumeQueue.TryTake(out isInput,out pct)&&!isInput&&pct==70&&!volumeQueue.HasPending,"independent output value");
volumeQueue.Enqueue(true,50);volumeQueue.Enqueue(false,60);volumeQueue.Clear(true);Require(!volumeQueue.Has(true)&&volumeQueue.Has(false),"clear only failed channel");
volumeQueue.Clear();Require(!volumeQueue.HasPending,"cancel pending changes");
// Automatic preview ownership: do not open over a conversation or finite test,
// do not close during another operation, and do not spin on a device fault.
Require(PreviewPolicy.Next(true,false,false,false,false,false)==PreviewAction.Open,"enter audio tab opens preview");
Require(PreviewPolicy.Next(false,false,false,false,false,false)==PreviewAction.None,"other tab does not open audio");
Require(PreviewPolicy.Next(true,false,true,true,false,false)==PreviewAction.None,"reuse existing preview");
Require(PreviewPolicy.Next(false,false,true,true,false,false)==PreviewAction.Close,"leave tab closes idle preview");
Require(PreviewPolicy.Next(true,false,true,true,false,true)==PreviewAction.Close,"device change closes old preview");
Require(PreviewPolicy.Next(true,false,true,false,false,false)==PreviewAction.None,"conversation or finite test owns audio");
Require(PreviewPolicy.Next(false,false,true,false,false,false)==PreviewAction.None,"tab switch does not interrupt finite test or conversation");
Require(PreviewPolicy.Next(true,true,false,false,false,false)==PreviewAction.None,"startup/stop/volume/close in progress prevents new open");
Require(PreviewPolicy.Next(false,true,true,true,false,false)==PreviewAction.None,"busy transition prevents concurrent close");
Require(PreviewPolicy.Next(true,false,false,false,true,false)==PreviewAction.None,"fault does not loop reopen");
// Exhaustively check permission combinations, including queued tests and closing.
foreach(SessionKind kind in Enum.GetValues<SessionKind>())
for(int bits=0;bits<64;bits++){
    bool working=(bits&1)!=0,writing=(bits&2)!=0,waiting=(bits&4)!=0,closing=(bits&8)!=0,pending=(bits&16)!=0,changed=(bits&32)!=0;
    bool preview=kind==SessionKind.Preview, idle=kind==SessionKind.None;
    var access=new SessionAccess(kind,preview,working,writing,waiting,closing,pending,changed);
    bool available=!working&&!closing&&!pending;
    Require(access.Idle==(available&&!writing&&!waiting&&idle),"idle permission");
    Require(access.SwitchDevice==(available&&!writing&&!waiting&&(idle||preview&&!changed)),"switch permission");
    Require(access.Test==(available&&!waiting&&!changed&&(idle||preview)),"test permission");
    Require(access.Volume==(available&&!changed&&(idle||preview)),"volume permission");
}
Require(!new SessionAccess(SessionKind.Preview,false,false,false,false,false,false,false).Test,"unready preview cannot test");
Require(LocalTestFlow.Next(SessionKind.Conversation,"Done",true)==LocalTestAction.Wait,"conversation never advances local test");
Console.WriteLine("Tester monitor, live tuning, offline replay, audio controls: PASS");
