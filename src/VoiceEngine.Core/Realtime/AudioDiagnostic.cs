using global::VoiceEngine.Core.Audio;
using System;
using System.IO;
using System.Text;
using System.Numerics;
using System.Diagnostics;

namespace VoiceEngine.Core.Realtime;

/// <summary>Offline, raw 24 kHz microphone and render-reference measurements. No AEC, gain or network.</summary>
public sealed class AudioDiagnostic
{
    const int Rate=24000, Capacity=Rate*12;
    readonly float[] mic=new float[Capacity], reference=new float[Capacity], wave=new float[48];
    readonly object gate=new();
    float[] sound=Array.Empty<float>();
    int queued, count, elapsed, clipped, missing, captureBreaks;
    double quietEnergy, voiceEnergy, peak, rms, livePeak, nativeLeft, nativeRight, nativeCross;
    int quietCount, voiceCount, nativeCount, channels;
    long started, lastCapture=long.MinValue;
    string phase="Idle", kind="", result="", analysis="", format="", device="";
    bool ready;
    public AudioSetup? Setup {get;private set;}
    string setupProfile="";
    public void SetSetupProfile(string path)=>setupProfile=path;
    public void BeginSetup(string configPath,RealtimeSettings settings)=>BeginSetup(configPath,settings,false);
    public void BeginSetup(string configPath,RealtimeSettings settings,bool confirmSave){lock(gate){if(Busy||Setup!=null||string.IsNullOrEmpty(setupProfile))throw new InvalidOperationException("音声デバイスの準備ができていません．");Setup=new AudioSetup(configPath,setupProfile,settings,confirmSave);}}
    public void CloseSetup(){lock(gate){Setup?.Dispose();Setup=null;}}
    public string Phase {get{lock(gate)return phase;}}
    public bool Busy {get{lock(gate)return phase!="Idle"&&phase!="Done"&&phase!="Failed";}}
    public bool HasRecording {get{lock(gate)return ready&&count>0;}}
    public bool NeedsRender {get{lock(gate)return Setup!=null?Setup.NeedsRender:queued<sound.Length&&(phase=="Speaker"||phase=="Playback");}}
    public string Device {get{lock(gate)return device;}}
    public double Level {get{lock(gate)return Math.Max(0,Math.Min(1,(Db(rms)+60)/60));}}
    public string Meter=>new string('#',(int)(20*Level)).PadRight(20,'-');
    public string Waveform {get{lock(gate){const string levels=".:-=+*#@";var b=new StringBuilder();foreach(float v in wave)b.Append(levels[(int)Math.Min(7,Math.Abs(v)*32)]);return b.ToString();}}}
    public string Timer {get{lock(gate){int target=phase=="Prepare"||phase=="SpeakCountdown"?3*Rate:phase=="Quiet"?2*Rate:phase=="Speak"?5*Rate:phase=="Speaker"?9*Rate:phase=="Playback"?sound.Length+2*Rate:0;return (Math.Max(0,target-elapsed)/(double)Rate).ToString("F1")+" s";}}}
    public string Instruction {get{lock(gate)return phase switch{"Prepare"=>"準備中：静かにしてください．","Quiet"=>"静かにしてください．","SpeakCountdown"=>"話す準備をしてください．","Speak"=>"普段の声で話してください．","Speaker"=>"スピーカー測定中：静かにしてください．","Playback"=>"録音再生中：測定は停止しています．","Done"=>"測定完了","Failed"=>"測定失敗",_=>"マイクまたはスピーカーのテストを選択してください．"};}}
    public string Status {get{lock(gate){string native=channels>=2&&nativeCount>0?$" | L/R {Db(nativeLeft/nativeCount):F1}/{Db(nativeRight/nativeCount):F1} dBFS | L/R corr {nativeCross/Math.Sqrt(Math.Max(1e-20,nativeLeft*nativeRight)):F2}":"";return $"Input: {device} | {format}\nRMS {Db(rms):F1} dBFS | peak {Db(livePeak*livePeak):F1} dBFS{native}\n{result}{analysis}";}}}
    static double Db(double p)=>10*Math.Log10(Math.Max(1e-12,p));
    public void SetDevice(string name,string description){lock(gate){device=name;format=description;}}
    // Unity supplies the actual interleaved data before downmix. StereoKit exposes mono only.
    public void ObserveNative(float[] data,int rate,int ch){lock(gate){channels=ch;format=$"{rate} Hz / {ch} ch -> 24000 Hz mono";if(ch<2||(phase!="Quiet"&&phase!="Speak"&&phase!="Speaker"))return;for(int i=0;i+ch<=data.Length;i+=ch){double a=data[i],b=data[i+1];if(double.IsNaN(a)||double.IsInfinity(a)||double.IsNaN(b)||double.IsInfinity(b))continue;nativeLeft+=a*a;nativeRight+=b*b;nativeCross+=a*b;nativeCount++;}}}
    void Enter(string p){phase=p;elapsed=0;started=Stopwatch.GetTimestamp();}
    public bool Start(string test){lock(gate){if(Setup!=null||Busy)return false;if(test!="Mic"&&test!="Noise"&&test!="Sweep"&&test!="Speech-like")throw new ArgumentException("Unknown diagnostic test");kind=test;count=clipped=missing=captureBreaks=quietCount=voiceCount=nativeCount=0;quietEnergy=voiceEnergy=peak=nativeLeft=nativeRight=nativeCross=0;queued=0;ready=false;result=analysis="";lastCapture=long.MinValue;sound=test=="Mic"?Array.Empty<float>():MakeSignal(test);Enter("Prepare");return true;}}
    public static float[] MakeSignal(string kind){var x=new float[6*Rate];var rng=new Random(761);double low=0,ph=0,form=0;for(int i=0;i<x.Length;i++){double t=i/(double)Rate,v=2*rng.NextDouble()-1;low=.65*low+.35*v;double a=.45*v+.55*low;if(kind=="Sweep"){double local=t%2;double hz=180*Math.Pow(6500.0/180,local/2);ph+=2*Math.PI*hz/Rate;a=.75*Math.Sin(ph)*Math.Min(1,Math.Min(local,2-local)/.04);}else if(kind=="Speech-like"){double hz=115+35*Math.Sin(2*Math.PI*.7*t)+20*Math.Sin(2*Math.PI*1.4*t);ph+=2*Math.PI*hz/Rate;form=.93*form+.07*v;double envelope=.2+.8*Math.Pow(Math.Max(0,Math.Sin(2*Math.PI*2.3*t)),2);a=envelope*(.38*Math.Sin(ph)+.20*Math.Sin(2*ph)+.11*Math.Sin(5*ph)+.18*v+.13*form);}double env=Math.Min(1,Math.Min(i,x.Length-1-i)/(Rate*.15));x[i]=(float)(.18*env*Math.Max(-1,Math.Min(1,a)));}return x;}
    public int Read(float[] dst){lock(gate){if(Setup!=null)return Setup.Read(dst);Array.Clear(dst,0,dst.Length);if(!NeedsRender)return 0;int n=Math.Min(dst.Length,sound.Length-queued);Array.Copy(sound,queued,dst,0,n);queued+=n;return n;}}
    public bool Play(){lock(gate){if(Busy||!HasRecording)return false;sound=new float[count];double scale=Math.Min(1,.18/Math.Max(.001,peak));for(int i=0;i<count;i++)sound[i]=(float)(mic[i]*scale);queued=0;Enter("Playback");return true;}}
    public void Cancel(){lock(gate){queued=sound.Length;Enter("Idle");result="中止しました．";}}
    public void Tick(){lock(gate){if(Setup!=null){Setup.Tick();return;}if(Busy&&(Stopwatch.GetTimestamp()-started)/(double)Stopwatch.Frequency>Math.Max(16,sound.Length/(double)Rate+6)){queued=sound.Length;result="Capture timeout: check microphone permissions / stalled input";Enter("Failed");}}}
    public void Observe(float[] input,float[] history,int absent,long start){lock(gate){if(Setup!=null){Setup.Observe(input,history,start);return;}int n=input.Length;double sum=0,pk=0;for(int i=0;i<n;i++){double v=input[i];sum+=v*v;pk=Math.Max(pk,Math.Abs(v));}rms=sum/n;livePeak=pk;for(int i=0;i<wave.Length;i++)wave[i]=input[i*n/wave.Length];if(!Busy)return;
        if(lastCapture!=long.MinValue&&Math.Abs(start-lastCapture)>Rate/100)captureBreaks++;lastCapture=start+n;elapsed+=n;
        if(phase=="Prepare"){if(elapsed>=3*Rate)Enter(kind=="Mic"?"Quiet":"Speaker");return;}
        if(phase=="SpeakCountdown"){if(elapsed>=3*Rate)Enter("Speak");return;}
        if(phase=="Playback"){if(queued>=sound.Length&&elapsed>=sound.Length+2*Rate)Enter("Done");return;}
        if(phase!="Quiet"&&phase!="Speak"&&phase!="Speaker")return;
        peak=Math.Max(peak,pk);missing+=absent;
        for(int i=0;i<n&&count<Capacity;i++,count++){float v=input[i];mic[count]=v;reference[count]=history[history.Length-n+i];if(Math.Abs(v)>=.98)clipped++;}
        if(phase=="Quiet"){quietEnergy+=sum;quietCount+=n;if(elapsed>=2*Rate)Enter("SpeakCountdown");}
        else if(phase=="Speak"){voiceEnergy+=sum;voiceCount+=n;if(elapsed>=5*Rate)Complete();}
        else if(elapsed>=9*Rate){if(queued<sound.Length){result="Playback did not finish; check output";queued=sound.Length;Enter("Failed");}else Complete();}
    }}
    void Complete(){ready=true;result=$"{kind} | {count/(double)Rate:F2} s | peak {Db(peak*peak):F1} dBFS | clipped {clipped}/{count} | clock breaks {captureBreaks}";
        if(kind=="Mic"){double q=quietEnergy/Math.Max(1,quietCount),v=voiceEnergy/Math.Max(1,voiceCount);result+=$"\nNoise {Db(q):F1} | speech RMS {Db(v):F1} dBFS | S/N estimate {Db(Math.Max(1e-12,v-q))-Db(q):F1} dB";if(v<q*4)result+=" | weak speech / high noise";}
        else {double m=0,r=0;for(int i=0;i<count;i++){m+=mic[i]*mic[i];r+=reference[i]*reference[i];}result+=$"\nMic/ref RMS {Db(m/count):F1}/{Db(r/count):F1} dBFS | ref missing {missing}/{count} (includes silence)\nUse Analyze for offline delay/correlation";}
        Enter("Done");}
    public string Analyze(){
        float[] m,r;string test;int n;
        lock(gate){if(Busy||!HasRecording)return "完了した録音がありません．";n=count;m=new float[n];r=new float[n];Array.Copy(mic,m,n);Array.Copy(reference,r,n);test=kind;}
        // Do not hold the render-callback lock during the offline FFT.
        var report=new StringBuilder();
        report.Append("\nMic spectrum (relative power): "+Spectrum(m,test=="Mic"?2*Rate:Rate));
        if(test!="Mic"){
            report.Append("\nRef spectrum (relative power): "+Spectrum(r,Rate));
            for(int start=Rate;start+2*Rate<=Math.Min(n,6*Rate);start+=Rate){var d=Estimate(m,r,start,2*Rate);report.Append($"\n{start/Rate}s: lag {d.lag*1000.0/Rate:F1} ms | corr {d.corr:F3} | PHAT peak {d.phat:F3}");}
        }
        lock(gate){analysis=report.ToString();return result+analysis;}
    }
    static string Spectrum(float[] x,int start){const int n=4096;var energy=new double[5];var limits=new[]{0,300,1000,3000,6000,12001};int windows=0;
        for(int off=start;off+n<=x.Length&&windows<24;off+=n,windows++){
            var a=new Complex[n];for(int i=0;i<n;i++)a[i]=x[off+i]*(.5-.5*Math.Cos(2*Math.PI*i/(n-1)));EchoPathEstimator.Fft(a,false);
            for(int i=1;i<=n/2;i++){double hz=i*(double)Rate/n;for(int j=0;j<energy.Length;j++)if(hz>=limits[j]&&hz<limits[j+1]){energy[j]+=a[i].Real*a[i].Real+a[i].Imaginary*a[i].Imaginary;break;}}
        }
        double total=0;foreach(double e in energy)total+=e;var b=new StringBuilder();for(int j=0;j<energy.Length;j++){if(j>0)b.Append(" | ");b.Append($"{limits[j]}-{limits[j+1]}Hz {Db(energy[j]/Math.Max(1e-20,total)):F1} dB");}return b.ToString();
    }
    public static (int lag,double corr,double phat) Estimate(float[] m,float[] r,int start,int length)=>EchoPathEstimator.Estimate(m,r,start,length);
    public string Save(string directory){lock(gate){if(Busy||!HasRecording)return "完了した録音がありません．";Directory.CreateDirectory(directory);string stem=Path.Combine(directory,"diagnostic-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+kind.Replace(" ","-"));PcmWaveFile.Write(stem+"-mic.wav",Rate,mic,0,count);PcmWaveFile.Write(stem+"-ref.wav",Rate,reference,0,count);File.WriteAllText(stem+".txt",Status);return stem;}}
}
