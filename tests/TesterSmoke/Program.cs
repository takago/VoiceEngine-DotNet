using System.Text;
using MotionAI.DotNet.UChat;
static void Require(bool ok,string msg){if(!ok)throw new Exception(msg);}
var monitor=new AudioMonitor();var processor=new UChatAudioProcessor(UChatAudioMode.AecFullDuplex){Monitor=monitor};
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
var plain=new UChatAudioProcessor(UChatAudioMode.AecFullDuplex);
var observed=new UChatAudioProcessor(UChatAudioMode.AecFullDuplex){Monitor=new AudioMonitor()};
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
    Wave(stem+"-mic.wav",500);Wave(stem+"-ref.wav",0);var config=new UChatSettings();var m=new AudioMonitor();TraceReplay.Run(stem,outPath,config,m);Require(TraceReplay.ReadTraceWave(outPath).Length==2400,"replay length");Require(m.Snapshot().Frames.Length==10,"replay monitor");
    bool refused=false;try{TraceReplay.Run(stem,outPath,config);}catch(IOException){refused=true;}Require(refused,"no overwrite");
}finally{Directory.Delete(dir,true);}
Console.WriteLine("Tester monitor, live tuning, offline replay: PASS");
