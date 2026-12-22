using System.Text;
using MotionAI.DotNet.UChat;
static void Require(bool ok,string msg){if(!ok)throw new Exception(msg);}
var monitor=new AudioMonitor();var processor=new UChatAudioProcessor(UChatAudioMode.AecFullDuplex){Monitor=monitor};
var reference=new float[240];var pcm=new byte[480];for(int i=0;i<240;i++){reference[i]=.1f;short v=(short)(1000*Math.Sin(i*.15));pcm[i*2]=(byte)v;pcm[i*2+1]=(byte)(v>>8);}
processor.RequestLiveTuning(new AudioLiveTuning(.3f,true,true,false));processor.WriteRender(reference,240,0,true);processor.BeginCapture(0);processor.ProcessCapture(pcm);
var snapshot=monitor.Snapshot();Require(snapshot.Frames.Length==1,"monitor frame");Require(Math.Abs(snapshot.Frames[0].Sensitivity-.3)<1e-5,"live tuning");Require(snapshot.Envelope.GetLength(0)==4&&snapshot.Envelope.GetLength(1)==20,"four channels");Require(Math.Abs(snapshot.Envelope[1,0,1]-.1)<1e-5,"reference monitor");
string dir=Path.Combine(Path.GetTempPath(),"voiceengine-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
try{
    string stem=Path.Combine(dir,"test"),outPath=stem+"-replay.wav";
    void Wave(string path,short v){using var w=new BinaryWriter(File.Create(path));w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+4800);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(24000);w.Write(48000);w.Write((short)2);w.Write((short)16);w.Write(Encoding.ASCII.GetBytes("data"));w.Write(4800);for(int i=0;i<2400;i++)w.Write(v);}
    Wave(stem+"-mic.wav",500);Wave(stem+"-ref.wav",0);var config=new UChatSettings();var m=new AudioMonitor();TraceReplay.Run(stem,outPath,config,m);Require(TraceReplay.ReadTraceWave(outPath).Length==2400,"replay length");Require(m.Snapshot().Frames.Length==10,"replay monitor");
    bool refused=false;try{TraceReplay.Run(stem,outPath,config);}catch(IOException){refused=true;}Require(refused,"no overwrite");
}finally{Directory.Delete(dir,true);}
Console.WriteLine("Tester monitor, live tuning, offline replay: PASS");
