using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;
using System.Diagnostics;
using System.Text.Json;

static void Need(bool ok,string message){if(!ok)throw new Exception(message);}
static double Db(double a,double b)=>10*Math.Log10((a+1e-12)/(b+1e-12));
static float Noise(Random r)=>(float)(r.NextDouble()*2-1);
static byte[] Encode(float[] x,int offset,int count){var pcm=new byte[count*2];for(int i=0;i<count;i++){int v=(int)Math.Round(Math.Clamp(x[offset+i],-1,32767f/32768)*32768);pcm[2*i]=(byte)(v&255);pcm[2*i+1]=(byte)((v>>8)&255);}return pcm;}
static float Decode(byte[] pcm,int i)=>unchecked((short)(pcm[2*i]|pcm[2*i+1]<<8))/32768f;
const int frame=AcousticEchoCanceller.FrameSamples, rate=AcousticEchoCanceller.SampleRate;
// Replay a trace captured by the adapters, without a microphone, speaker or Gateway.
if((args.Length==2&&args[0]=="--replay")||(args.Length==3&&args[0]=="--replay-setup")){
    static byte[] ReadTrace(string path){using var r=new BinaryReader(File.OpenRead(path));
        string Tag()=>new string(r.ReadChars(4));
        Need(Tag()=="RIFF","not RIFF");r.ReadInt32();Need(Tag()=="WAVE"&&Tag()=="fmt ","not trace WAV");
        Need(r.ReadInt32()==16&&r.ReadInt16()==1&&r.ReadInt16()==1&&r.ReadInt32()==24000,"expected mono PCM16/24kHz");
        Need(r.ReadInt32()==48000&&r.ReadInt16()==2&&r.ReadInt16()==16&&Tag()=="data","invalid WAV format");
        int n=r.ReadInt32();Need(n>0&&n<=24000*60*2&&n%2==0,"invalid trace length");var bytes=r.ReadBytes(n);Need(bytes.Length==n,"truncated WAV");return bytes;}
    var referencePcm=ReadTrace(args[1]+"-ref.wav");var micPcm=ReadTrace(args[1]+"-mic.wav");Need(referencePcm.Length==micPcm.Length,"trace length mismatch");
    RealtimeAudioProcessor replay;
    if(args[0]=="--replay-setup"){
        var saved=JsonSerializer.Deserialize<AecProfile>(File.ReadAllText(args[2]))??throw new Exception("Invalid setup profile");
        Need(saved.SetupVersion==1,"setup3 profile required");
        var replayDir=Path.Combine(Path.GetTempPath(),"motionai-replay-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(replayDir);
        try{File.Copy(args[2],RealtimeAudioProcessor.SetupProfilePath(replayDir,"replay"));replay=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,saved.Taps,saved.MaxDelaySamples/24,onsetLookaheadMs:saved.SetupLookaheadMs);replay.LoadAudioSetup(replayDir,"replay");Need(!replay.ProfileLoadFailed,"profile failed to load");}finally{Directory.Delete(replayDir,true);}
    }else replay=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex);
    string frameFile=args[1]+"-frames.csv";
    string[][]? frameRows=File.Exists(frameFile)?File.ReadAllLines(frameFile).Skip(1).Select(line=>line.Split(',')).ToArray():null;
    if(frameRows!=null)Need(frameRows.Length==micPcm.Length/(frame*2),"trace frame metadata mismatch");
    var resetTimes=new HashSet<long>();string eventFile=args[1]+"-events.jsonl";
    if(File.Exists(eventFile))foreach(string line in File.ReadLines(eventFile)){using var j=JsonDocument.Parse(line);var root=j.RootElement;if(root.GetProperty("name").GetString()=="capture_reset")resetTimes.Add(root.GetProperty("timestamp_samples").GetInt64());}
    byte[]? recordedOutput=File.Exists(args[1]+"-out.wav")?ReadTrace(args[1]+"-out.wav"):null;
    if(recordedOutput!=null)Need(recordedOutput.Length==micPcm.Length,"trace final output length mismatch");
    long previous=long.MinValue, differentSamples=0;double replayError=0;
    double totalIn=0,totalOut=0;int playbackTail=0;var renderFrame=new float[frame];var pcmFrame=new byte[frame*2];double a=0,b=0;int valid=0;
    for(int offset=0;offset+frame*2<=micPcm.Length;offset+=frame*2){for(int j=0;j<frame;j++)renderFrame[j]=Decode(referencePcm,offset/2+j);Array.Copy(micPcm,offset,pcmFrame,0,pcmFrame.Length);
        int index=offset/(frame*2);long time=frameRows==null?offset/2:long.Parse(frameRows[index][0],System.Globalization.CultureInfo.InvariantCulture);
        replay.WriteRender(renderFrame,frame,time,previous==long.MinValue||time!=previous+frame);replay.BeginCapture(time);previous=time;
        if(resetTimes.Contains(time))replay.RequestCaptureReset();
        // Only an approximation of queued playback: trace has no DAC queue metadata.
        if(renderFrame.Any(x=>Math.Abs(x)>.001f))playbackTail=30;else playbackTail=Math.Max(0,playbackTail-1);
        replay.ProcessCapture(pcmFrame,frameRows!=null?bool.Parse(frameRows[index][1]):playbackTail>0);
        for(int j=0;j<frame;j++){float x=Decode(micPcm,offset/2+j),y=Decode(pcmFrame,j);totalIn+=x*x;totalOut+=y*y;if(recordedOutput!=null){float saved=Decode(recordedOutput,offset/2+j);if(saved!=y)differentSamples++;replayError+=(saved-y)*(saved-y);}}
        if(replay.Diagnostics.ErleValid){valid++;for(int j=0;j<frame;j++){float x=Decode(micPcm,offset/2+j);a+=x*x;}b+=replay.LastAecOutputPower*frame;}}
    Console.WriteLine(replay.Status);Console.WriteLine($"Whole trace in/out {Db(totalIn,totalOut):F1} dB (includes gain and silence; not ERLE)");Console.WriteLine($"Replay: {valid} estimated far-only frames; {(valid>0?Db(a,b).ToString("F1")+" dB pre-send AEC":"ERLE unavailable")}");
    if(recordedOutput!=null)Console.WriteLine($"Recorded/replay final PCM: {differentSamples}/{micPcm.Length/2} samples differ; RMS error {Math.Sqrt(replayError/(micPcm.Length/2)):G6} (approximate replay, not exact parity)");return;
}
var rng=new Random(13579);
// Test an unknown 73.5 ms bulk delay, three acoustic paths and unrelated near speech.
var aec=new AcousticEchoCanceller();
Need(aec.Taps==1024&&aec.ReferenceHistorySamples==7200+1024+240-1,"default AEC dimensions");
var history=new float[aec.ReferenceHistorySamples];var mic=new float[frame];var clean=new float[frame];
int lag=1764, nFrames=420, prefix=history.Length;
var far=new float[prefix+nFrames*frame];var near=new float[far.Length];
for(int i=0;i<far.Length;i++){far[i]=Noise(rng)*.45f;near[i]=Noise(rng)*.22f;}
// A deterministic speech-like envelope on the independent near-end signal.
for(int i=0;i<near.Length;i++)near[i]*=.55f+.45f*(float)Math.Sin(i*2*Math.PI/3100);
for(int i=prefix+320*frame;i<far.Length;i++)far[i]=0;
double echoIn=0,echoOut=0,nearPower=0,nearError=0,nearCross=0,nearOut=0,afterIn=0,afterOut=0;
int doubleTalkFrames=0,lockedFrames=0;double worst=0;
for(int f=0;f<nFrames;f++){
    int t=prefix+f*frame;
    Array.Copy(far,t-(history.Length-frame),history,0,history.Length);
    for(int i=0;i<frame;i++){
        int j=t+i;float echo=.62f*far[j-lag]-.21f*far[j-lag-91]+.13f*far[j-lag-487];
        mic[i]=echo+(f>=180&&f<270||f>=350?near[j]:0);
    }
    aec.Process(history,mic,clean);var d=aec.Diagnostics;worst=Math.Max(worst,d.ProcessingMs);
    if(d.DelayLocked)lockedFrames++;
    for(int i=0;i<frame;i++){
        float y=clean[i];Need(float.IsFinite(y)&&Math.Abs(y)<=1,"invalid output");
        if(f>=120&&f<180){echoIn+=mic[i]*mic[i];echoOut+=y*y;}
        if(f>=190&&f<270){float u=near[t+i];nearPower+=u*u;nearError+=(y-u)*(y-u);nearCross+=u*y;nearOut+=y*y;}
        if(f>=290&&f<320){afterIn+=mic[i]*mic[i];afterOut+=y*y;}
        if(f>=365)Need(Math.Abs(y-mic[i])<1e-6,"near-only pass through");
    }
    if(f>=190&&f<270&&d.DoubleTalk)doubleTalkFrames++;
}
Console.WriteLine($"Synthetic ERLE {Db(echoIn,echoOut):F1} dB; after double talk {Db(afterIn,afterOut):F1} dB; near SNR {Db(nearPower,nearError):F1} dB; near gain {nearCross/nearPower:F2}; double talk {doubleTalkFrames}/80; peak {worst:F3} ms");
Need(lockedFrames>360&&Math.Abs(aec.Diagnostics.DelayMs-lag*1000.0/rate)<3,"delay acquisition");
Need(Db(echoIn,echoOut)>15,"far-only cancellation");
Need(Db(afterIn,afterOut)>12,"recovery after double talk");
Need(nearCross/nearPower>.75&&nearCross/nearPower<1.25&&Db(nearPower,nearError)>7&&doubleTalkFrames>40,"double-talk speech preservation");
// A second path jumps by > the FIR window. Confirm reacquisition without a reset call.
var tracking=new AcousticEchoCanceller();var h=new float[tracking.ReferenceHistorySamples];
int newLag=3907;int count=340;var render=new float[h.Length+count*frame];for(int i=0;i<render.Length;i++)render[i]=Noise(rng)*.4f;
double jumpInput=0,jumpOutput=0;
for(int f=0;f<count;f++){int t=h.Length+f*frame;int l=f<150?lag:newLag;Array.Copy(render,t-(h.Length-frame),h,0,h.Length);for(int i=0;i<frame;i++)mic[i]=.55f*render[t+i-l]+.18f*render[t+i-l-190];tracking.Process(h,mic,clean);if(f>=300)for(int i=0;i<frame;i++){jumpInput+=mic[i]*mic[i];jumpOutput+=clean[i]*clean[i];}}
Need(Math.Abs(tracking.Diagnostics.DelayMs-newLag*1000.0/rate)<3&&Db(jumpInput,jumpOutput)>12,"delay change reacquisition");
Console.WriteLine($"Reacquisition: {tracking.Diagnostics.DelayMs:F2} ms; {Db(jumpInput,jumpOutput):F1} dB");
// Test the real PCM/timestamp bridge: fragmented render writes, 20 ms capture chunks,
// non-zero clock origin and callback jitter. No networking or audio devices.
var processor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex);
const long origin=1000000;int bridgeFrames=260, bridgeDelay=1399;var source=new float[(bridgeFrames+4)*frame];var captured=new float[source.Length];
for(int i=0;i<source.Length;i++)source[i]=Noise(rng)*.42f;
for(int i=bridgeDelay;i<source.Length;i++)captured[i]=source[i-bridgeDelay]*.6f;
var chunk=new float[frame];double raw=0,processed=0;
for(int f=0;f<bridgeFrames;f++){
    Array.Copy(source,f*frame,chunk,0,frame);
    processor.WriteRender(chunk,frame,origin+f*frame+(f%3-1)*24,f==0);
    if(f%2==0)continue;
    int first=(f-1)*frame;var pcm=Encode(captured,first,2*frame);
    processor.BeginCapture(origin+first+(f%5-2)*12);processor.ProcessCapture(pcm);
    if(f>200)for(int i=0;i<2*frame;i++){float d=captured[first+i],o=Decode(pcm,i);raw+=d*d;processed+=o*o;}
}
Need(processor.Diagnostics.Frames==bridgeFrames&&processor.Diagnostics.DelayLocked&&Db(raw,processed)>15,"timestamp/PCM bridge");
Console.WriteLine($"PCM bridge ERLE {Db(raw,processed):F1} dB; {processor.Status}");
// Zero reference and cancellation keep the microphone unchanged; no look-ahead.
var empty=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex);empty.BeginCapture(origin);var input=Encode(near,0,2*frame);var clone=(byte[])input.Clone();empty.ProcessCapture(input);Need(input.SequenceEqual(clone),"silence reference transparency");
empty.WriteRender(chunk,frame,origin+2*frame,true);empty.DiscardFutureRender(origin+2*frame);input=(byte[])clone.Clone();empty.ProcessCapture(input);Need(input.SequenceEqual(clone),"future reference cancellation");
// Modes and legacy JSON compatibility.
var settings=new RealtimeSettings();Need(settings.AudioMode==RealtimeAudioMode.AecFullDuplex,"default AEC");
var legacy=JsonSerializer.Deserialize<RealtimeSettings>("{\"HalfDuplex\":true}")!;Need(legacy.AudioMode==RealtimeAudioMode.HalfDuplex,"legacy half duplex");
foreach(var mode in Enum.GetValues<RealtimeAudioMode>()){
    settings.AudioMode=mode;Need(settings.AudioMode==mode,"mode round trip");
    if(mode!=RealtimeAudioMode.AecFullDuplex){var off=new RealtimeAudioProcessor(mode);input=(byte[])clone.Clone();off.ProcessCapture(input);Need(input.SequenceEqual(clone),"AEC bypass");}
}
// Preallocated processing path: measure managed allocation after JIT warmup.
var alloc=new AcousticEchoCanceller();Array.Fill(h,.01f);Array.Clear(mic);for(int i=0;i<20;i++)alloc.Process(h,mic,clean);
long before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<100;i++)alloc.Process(h,mic,clean);long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
Need(bytes==0,"AEC allocated "+bytes+" managed bytes");
// Measure active filter cost and allocations (including delay search), with no CI timing gate.
for(int i=0;i<h.Length;i++)h[i]=Noise(rng)*.4f;for(int i=0;i<frame;i++)mic[i]=h[alloc.MaxDelaySamples+alloc.Taps-1-lag+i]*.6f;
for(int i=0;i<30;i++)alloc.Process(h,mic,clean);
var timer=Stopwatch.StartNew();before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<100;i++)alloc.Process(h,mic,clean);bytes=GC.GetAllocatedBytesForCurrentThread()-before;timer.Stop();
Need(bytes==0,"active AEC allocated "+bytes+" managed bytes");
Console.WriteLine($"Active average {timer.Elapsed.TotalMilliseconds/100:F3} ms/frame, SIMD={System.Numerics.Vector.IsHardwareAccelerated}, allocations={bytes}");
// Calibrated near-end VAD: a weak voiced signal below the old relative-energy
// guard, a louder echo, and a correlated echo-only path perturbation. Compare
// the same input with the additional detector disabled, including allocations.
{
    const int total=180, weakStart=70, weakEnd=120, weakLag=1600;
    var enabled=new AcousticEchoCanceller();var disabled=new AcousticEchoCanceller{NearEndVadEnabled=false};
    var w=new float[enabled.Taps];w[enabled.Taps-1-120]=.1f;
    var profile=new AecProfile{Taps=enabled.Taps,MaxDelaySamples=enabled.MaxDelaySamples,Delay=1480,PeakLag=weakLag,NoisePower=1e-10,VoicePower=1e-4,Weights=w};
    Need(enabled.TryLoadProfile(profile)&&disabled.TryLoadProfile(profile),"near VAD profile");
    var vh=new float[enabled.ReferenceHistorySamples];var vm=new float[frame];var vo=new float[frame];var old=new float[frame];
    var vx=new float[vh.Length+total*frame];var voice=new float[frame];var random=new Random(761);
    for(int i=0;i<vx.Length;i++)vx[i]=Noise(random)*.08f;
    int falseVad=0, falseDouble=0, weakVad=0, weakNew=0, weakOld=0;double nc=0,oc=0,np=0,echoRaw=0,vadEchoOut=0;long vadAlloc=0;
    for(int f=0;f<total;f++){
        int t=vh.Length+f*frame;Array.Copy(vx,t-(vh.Length-frame),vh,0,vh.Length);
        for(int i=0;i<frame;i++){
            int j=t+i;double phase=2*Math.PI*173*j/rate;
            voice[i]=f>=weakStart&&f<weakEnd?(float)(.0018*Math.Sin(phase)+.0006*Math.Sin(2*phase)):0;
            vm[i]=(f>=35&&f<weakStart?.105f:.1f)*vx[j-weakLag]+voice[i];
        }
        long a=GC.GetAllocatedBytesForCurrentThread();enabled.Process(vh,vm,vo,verifiedProfile:true);
        if(f>=30)vadAlloc+=GC.GetAllocatedBytesForCurrentThread()-a;
        disabled.Process(vh,vm,old,verifiedProfile:true);
        if(f>=20&&f<weakStart){if(enabled.LastVadCandidate)falseVad++;if(enabled.Diagnostics.DoubleTalk)falseDouble++;for(int i=0;i<frame;i++){echoRaw+=vm[i]*vm[i];vadEchoOut+=vo[i]*vo[i];}}
        if(f>=weakStart+3&&f<weakEnd){if(enabled.LastVadCandidate)weakVad++;if(enabled.Diagnostics.DoubleTalk)weakNew++;if(disabled.Diagnostics.DoubleTalk)weakOld++;for(int i=0;i<frame;i++){np+=voice[i]*voice[i];nc+=voice[i]*vo[i];oc+=voice[i]*old[i];}}
    }
    Console.WriteLine($"Near VAD: false {falseVad}/{weakStart-20}, false double {falseDouble}; quiet {weakVad} candidates, double {weakNew} vs {weakOld}; voice gain {nc/np:F2} vs {oc/np:F2}; echo ERLE {Db(echoRaw,vadEchoOut):F1} dB; alloc {vadAlloc}");
    Need(falseVad<=2&&falseDouble<=2&&Db(echoRaw,vadEchoOut)>15,"near VAD false echo release");
    Need(weakVad>=30&&weakNew>=30&&weakNew>weakOld&&nc/np>.65&&nc>oc*1.5,"near VAD weak voice preservation");
    Need(vadAlloc==0,"near VAD allocated managed memory");
}
// Current setup profile, verified weak echo, onset recovery and conversation trace.
// Use exact synthetic path coefficients instead of invoking the removed three-stage calibrator.
string dir=Path.Combine(Path.GetTempPath(),"motionai-aec-"+Guid.NewGuid().ToString("N"));
try{
    var weakWeights=new float[1024];weakWeights[1023-120]=.006f*.65f;weakWeights[1023-333]=.006f*.13f;
    var weakProfile=new AecProfile{Taps=1024,MaxDelaySamples=7200,Delay=1480,PeakLag=1600,NoisePower=1e-10,VoicePower=1.2e-5,Weights=weakWeights,SetupVersion=1,SetupVadSensitivity=.70f,SetupLookaheadMs=60};
    AudioProfileStore.Save(RealtimeAudioProcessor.SetupProfilePath(dir,"weak-device"),weakProfile);
    var quiet=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,onsetLookaheadMs:60);
    quiet.LoadAudioSetup(dir,"weak-device",record:true);
    Need(!quiet.ProfileLoadFailed&&quiet.Diagnostics.DelayLocked,"weak echo setup profile");
    var incompatible=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,taps:2048);incompatible.LoadAudioSetup(dir,"weak-device");
    Need(incompatible.ProfileLoadFailed&&!incompatible.Diagnostics.DelayLocked,"incompatible profile must fall back without measurement");
    // Verified profile, then a new segment after silence. Speech-like correlated
    // reference with a different amplitude from the calibration stimulus.
    const int liveFrames=180, liveLag=1600;
    var live=new float[liveFrames*frame];var liveMic=new float[frame];var liveRef=new float[frame];var liveRandom=new Random(980);
    float colored=0;for(int i=0;i<live.Length;i++){colored=.82f*colored+.18f*Noise(liveRandom);live[i]=.7f*colored*(.65f+.35f*(float)Math.Sin(i*.001));}
    double liveIn=0,liveOut=0,userIn=0,userOut=0;int liveDouble=0,userDouble=0;
    for(int f=0;f<liveFrames;f++){
        int t=f*frame;Array.Copy(live,t,liveRef,0,frame);
        quiet.WriteRender(liveRef,frame,origin+4000L*frame+t,f==0);
        for(int i=0;i<frame;i++){int j=t+i;float echo=.006f*((j>=liveLag ? .65f*live[j-liveLag]:0)+(j>=1813 ? .13f*live[j-1813]:0));
            float speech=f>=100&&f<150?Noise(liveRandom)*.012f:0;liveMic[i]=echo+speech;if(f>=100&&f<150)userIn+=speech*speech;}
        quiet.BeginCapture(origin+4000L*frame+t);var pcm=Encode(liveMic,0,frame);quiet.ProcessCapture(pcm);
        if(f>=8&&f<100){if(quiet.Diagnostics.DoubleTalk)liveDouble++;for(int i=0;i<frame;i++)liveIn+=liveMic[i]*liveMic[i];}
        if(f>=14&&f<106)for(int i=0;i<frame;i++){float v=Decode(pcm,i);liveOut+=v*v;}
        if(f>=103&&f<148&&quiet.Diagnostics.DoubleTalk)userDouble++;
        if(f>=109&&f<154)for(int i=0;i<frame;i++){float v=Decode(pcm,i);userOut+=v*v;}
    }
    Console.WriteLine($"Verified TTS-like weak echo: {Db(liveIn,liveOut):F1} dB; false double {liveDouble}; true double {userDouble}; near output/input RMS {Math.Sqrt(userOut/userIn):F2}");
    Need(Db(liveIn,liveOut)>15&&liveDouble<15,"verified profile leaked echo or false double talk");
    Need(userDouble>30&&userOut>userIn*.5,"verified profile suppressed near speech");
    // Known calibrated path: near speech is weaker than the calibration voice,
    // comparable to echo. Recover the first independently accepted candidate, not
    // necessarily the first physical speech frame. Profile
    // loading is silent; verify six-, twenty- and 100-frame ordered lookahead.
    var known=new AcousticEchoCanceller();var coeff=new float[known.Taps];coeff[known.Taps-1-120]=.1f;
    string key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("onset-device")));
    File.WriteAllText(Path.Combine(dir,"profile-"+key+".json"),JsonSerializer.Serialize(new AecProfile{
        Taps=known.Taps,MaxDelaySamples=known.MaxDelaySamples,Delay=1480,PeakLag=1600,NoisePower=1e-10,VoicePower=1e-4,Weights=coeff,SetupVersion=1}));
    foreach(int lookahead in new[]{60,200,1000}){
    int delayFrames=lookahead/10;
    var onset=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,onsetLookaheadMs:lookahead);onset.LoadAudioSetup(dir,"onset-device",useTuning:false);
    Need(onset.CaptureLookaheadMs==lookahead&&!onset.ProfileLoadFailed,"known profile failed to load");
    var onsetRandom=new Random(299);var onsetSource=new float[(100+delayFrames)*frame];var onsetSpeech=new float[onsetSource.Length];
    for(int i=0;i<onsetSource.Length;i++){onsetSource[i]=Noise(onsetRandom)*.06f;if(i>=40*frame&&i<60*frame)onsetSpeech[i]=Noise(onsetRandom)*.005f;}
    double echoOnlyOutput=0;int firstDouble=-1,firstConfirmed=-1;
    var onsetAllowed=new bool[100];var onsetGains=new double[100];
    for(int f=0;f<100+delayFrames;f++){
        int t=f*frame;Array.Copy(onsetSource,t,liveRef,0,frame);onset.WriteRender(liveRef,frame,origin+t,f==0);
        for(int i=0;i<frame;i++){int j=t+i;liveMic[i]=(j>=1600?.1f*onsetSource[j-1600]:0)+onsetSpeech[j];}
        onset.BeginCapture(origin+t);var pcm=Encode(liveMic,0,frame);onset.ProcessCapture(pcm);
        if(onset.Diagnostics.DoubleTalk&&firstDouble<0)firstDouble=f;
        if(onset.LastSendConfirmed&&firstConfirmed<0)firstConfirmed=f;
        if(f<100)onsetAllowed[f]=onset.LastSendAllowed;
        if(f>=14+delayFrames&&f<40+delayFrames)for(int i=0;i<frame;i++){float v=Decode(pcm,i);echoOnlyOutput+=v*v;}
        int sourceFrame=f-delayFrames;
        if(sourceFrame>=40&&sourceFrame<60){
            double speechPower=0,speechCross=0;
            for(int i=0;i<frame;i++){float v=onsetSpeech[sourceFrame*frame+i];speechPower+=v*v;speechCross+=v*Decode(pcm,i);}
            onsetGains[sourceFrame]=speechCross/speechPower;
        }
    }
    int firstAudible=-1,firstRecovered=-1;
    for(int f=40;f<60;f++){
        if(onsetGains[f]<=.5)continue;
        if(firstAudible<0)firstAudible=f;
        if(!onsetAllowed[f]&&f<firstConfirmed&&firstRecovered<0)firstRecovered=f;
    }
    // Current setup profiles use the protected gate (no automatic amplification), unlike
    // the retired adaptive profile. Test actual recovery of blocked near speech.
    // Report physical onset loss separately; a vetoed first frame is not recoverable.
    Console.WriteLine($"Quiet barge-in ({lookahead} ms): first double talk {firstDouble}, first confirmed {firstConfirmed}, recovered {onset.RecoveredOnsetFrames}, first recovered frame {firstRecovered}, first audible frame {firstAudible}, onset loss {(firstAudible<0?-1:(firstAudible-40)*10)} ms, first physical frame gain {onsetGains[40]:F2}, echo-only output power {echoOnlyOutput/(26*frame):G3}");
    Need(firstDouble>=40&&firstDouble<=43,"quiet barge-in DTD not detected promptly");
    Need(firstConfirmed>=40&&firstConfirmed<=46,"quiet barge-in send confirmation too late");
    Need(onset.RecoveredOnsetFrames>0&&firstRecovered>=40&&firstAudible>=40&&firstAudible<firstConfirmed,"quiet barge-in blocked candidate audio not recovered");
    Need(echoOnlyOutput/(26*frame)<1e-6,"silent profile echo-only output leaked");
    // Explicit capture reset discards old lookahead after mute or manual clear.
    onset.RequestCaptureReset();onset.BeginCapture(origin+(100+delayFrames)*frame);var resetPcm=Encode(liveMic,0,frame);onset.ProcessCapture(resetPcm);
    Need(resetPcm.All(v=>v==0),"capture reset retained buffered speech");
    }
    quiet.FlushTrace();
    var wav=Directory.GetFiles(Path.Combine(dir,"traces"),"aec-conversation-*.wav");
    Need(wav.Length==4&&wav.Select(f=>new FileInfo(f).Length).Distinct().Count()==1,"conversation trace not aligned");
}finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
// Offline diagnostic checks: known delay, diagnosticRaw PCM capture, no cue contamination.
{
    var diagnosticDr=new Random(452);var diagnosticRr=new float[48000];var diagnosticMm=new float[48000];
    for(int i=0;i<diagnosticRr.Length;i++)diagnosticRr[i]=(float)(diagnosticDr.NextDouble()-.5)*.2f;
    for(int i=1234;i<diagnosticMm.Length;i++)diagnosticMm[i]=diagnosticRr[i-1234]*.4f;
    var diagnosticEstimate=AudioDiagnostic.Estimate(diagnosticMm,diagnosticRr,0,diagnosticRr.Length);
    Need(Math.Abs(diagnosticEstimate.lag-1234)<=1&&diagnosticEstimate.corr>.99,"diagnostic GCC-PHAT known delay");
    var diagnosticDiag=new AudioDiagnostic();Need(diagnosticDiag.Start("Mic"),"start mic diagnostic");
    var diagnosticRaw=new float[240];var diagnosticRf=new float[240];
    for(int f=0;f<1400&&diagnosticDiag.Busy;f++){Array.Fill(diagnosticRaw,diagnosticDiag.Phase=="Speak"?.05f:.001f);diagnosticDiag.Observe(diagnosticRaw,diagnosticRf,0,f*240L);}
    Need(diagnosticDiag.HasRecording&&diagnosticDiag.Phase=="Done"&&diagnosticDiag.Status.Contains("S/N estimate"),"mic diagnostic completion");
    Need(diagnosticDiag.Play()&&diagnosticDiag.NeedsRender,"diagnostic playback");
    var diagnosticPlayed=new float[240];Need(diagnosticDiag.Read(diagnosticPlayed)>0,"recording playback data");
    Console.WriteLine("AudioDiagnostic PASS");
}
{
    var setupDir=Path.Combine(Path.GetTempPath(),"motionai-setup-test-"+Guid.NewGuid().ToString("N"));
    var setupProcessor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex);
    setupProcessor.LoadAudioSetup(setupDir,"new-device");
    Need(setupProcessor.ProfileLoadFailed&&!setupProcessor.Diagnostics.DelayLocked,"missing setup must never play or start calibration");
    var setupWav=VoicePcmEncoder.Wav(Encode(Enumerable.Repeat(.1f,16000).ToArray(),0,16000));
    var setupDecoded=AudioSetup.DecodeWav(setupWav);Need(setupDecoded.Length==24000&&Math.Abs(setupDecoded[12000]-.1f)<.001f,"setup PCM WAV conversion");
}
{
    var guard=new AecSendGuard();
    for(int i=0;i<100;i++){guard.Step(true,false,true,1e-3,1e-6);Need(guard.Protected&&!guard.Allow&&!guard.Candidate,"echo-only must not leak to Gateway");}
    // DTD alone must not open the gate, including prolonged decorrelation.
    for(int i=0;i<700;i++){
        guard.Step(true,true,false,1e-3,1e-6,independentVoice:false);
        Need(!guard.Allow&&!guard.Candidate&&!guard.Confirmed,"DTD alone must never open the send gate");
    }
    guard.Step(true,true,false,1e-3,1e-6,independentVoice:true);
    Need(guard.Candidate&&!guard.Allow,"first independent hit pending");
    guard.Step(true,false,false,1e-3,1e-6);
    Need(!guard.Allow,"single hit cannot open gate");
    guard.Step(true,true,false,1e-3,1e-6,independentVoice:true);
    Need(guard.Allow&&guard.Confirmed,"intermittent independent speech opens gate");
    guard.Step(true,false,false,1e-3,1e-6);
    Need(guard.Allow&&!guard.Confirmed,"short detector gap preserves speech");
    for(int i=0;i<20;i++)guard.Step(true,false,false,1e-3,1e-6);
    Need(!guard.Allow,"hangover expires");
    guard.Reset();
    for(int i=0;i<2;i++){guard.Step(true,false,false,1e-3,1e-6,strongVoice:true);Need(!guard.Allow,"strong onset pending");}
    guard.Step(true,false,false,1e-3,1e-6,strongVoice:true);
    Need(guard.Allow&&guard.Confirmed,"qualified strong voice opens gate");
    guard.Step(true,false,true,1e-3,1e-6);Need(!guard.Allow,"echo dominant closes gate immediately");
    for(int i=0;i<20;i++)guard.Step(false,false,false,1e-6,1e-6);
    Need(!guard.Protected&&guard.Allow,"quiet reference tail expires");
    guard.Step(false,false,false,1e-3,1e-6);Need(guard.Allow,"near-only speech allowed");
    var protectedFilter=new AcousticEchoCanceller(1024,500);
    var w=new float[1024];w[1023-120]=.5f;
    var saved=new AecProfile{Taps=1024,MaxDelaySamples=12000,Delay=2880,PeakLag=3000,Weights=w,NoisePower=1e-7,VoicePower=1e-3,SetupVersion=1};
    Need(protectedFilter.TryLoadProfile(saved)&&protectedFilter.SetupProfileProtected,"setup profile protection");
    var hh=new float[protectedFilter.ReferenceHistorySamples];var mm=new float[frame];var oo=new float[frame];var random=new Random(9311);
    var rr=new float[hh.Length+100*frame];for(int i=0;i<rr.Length;i++)rr[i]=Noise(random)*.3f;
    for(int i=0;i<100;i++){int at=hh.Length+i*frame;Array.Copy(rr,at-(hh.Length-frame),hh,0,hh.Length);for(int j=0;j<frame;j++)mm[j]=.5f*rr[at+j-3000]+.003f*Noise(random);protectedFilter.Process(hh,mm,oo,false,true);}
    Need(protectedFilter.ExportProfile().Weights.SequenceEqual(w),"setup weights must remain unchanged during chat");
    Console.WriteLine("Runtime echo guard / protected setup profile PASS");
}

// Calibration evaluator must produce the exact same PCM as the public device bridge.
{
    string temp=Path.Combine(Path.GetTempPath(),"motionai-pipeline-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
    try{
        var weights=new float[1024];weights[1023-120]=.3f;
        var p=new AecProfile{Taps=1024,MaxDelaySamples=7200,Delay=1480,PeakLag=1600,NoisePower=1e-7,VoicePower=.001,Weights=weights,SetupVersion=1,SetupVadSensitivity=.55f,SetupLookaheadMs=300};
        AudioProfileStore.Save(RealtimeAudioProcessor.SetupProfilePath(temp,"parity"),p);
        var live=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,onsetLookaheadMs:p.SetupLookaheadMs);live.LoadAudioSetup(temp,"parity");
        var recorded=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,onsetLookaheadMs:p.SetupLookaheadMs);recorded.LoadAudioSetup(temp,"parity",record:true);
        var recordedPcm=new List<byte>();
        var offline=new AudioSetupReplay(p,true,true);var reference=new float[360*frame];var setupInput=new float[reference.Length];var r=new Random(817);
        for(int i=0;i<reference.Length;i++){reference[i]=i<240*frame?Noise(r)*.2f:0;setupInput[i]=(i>=1600?.3f*reference[i-1600]:0)+(i>=100*frame&&i<160*frame?.05f*(float)Math.Sin(i*.06):0);}
        var rf=new float[frame];
        for(int at=0;at<setupInput.Length;at+=frame){bool playback=at<240*frame;Array.Copy(reference,at,rf,0,frame);live.WriteRender(rf,frame,at);live.BeginCapture(at);var pcm=Encode(setupInput,at,frame);var diagnosticPcm=(byte[])pcm.Clone();live.ProcessCapture(pcm,playback);Need(pcm.SequenceEqual(offline.Feed(setupInput,reference,setupInput.Length,at,playback)),"live/setup PCM parity");
            recorded.WriteRender(rf,frame,at);recorded.BeginCapture(at);recorded.ProcessCapture(diagnosticPcm,playback);
            Need(pcm.SequenceEqual(diagnosticPcm)&&live.LastAecOutputPower==recorded.LastAecOutputPower,"recording changed PCM or pre-send AEC power");recordedPcm.AddRange(diagnosticPcm);}
        Need(!Directory.Exists(Path.Combine(temp,"traces")),"capture auto-saved trace");
        live.SaveConversationTrace();Need(!Directory.Exists(Path.Combine(temp,"traces")),"disabled recording wrote trace");
        recorded.SaveConversationTrace();
        string finalWav=Directory.GetFiles(Path.Combine(temp,"traces"),"*-out.wav").Single();
        Need(File.ReadAllBytes(finalWav).Skip(44).SequenceEqual(recordedPcm),"diagnostic final WAV differs from local PCM");
        var trace=new AecWaveTrace(temp,"ring-test");var signal=new float[frame];var zero=new float[frame];
        for(int f=0;f<6002;f++){Array.Fill(signal,f/32768f);trace.Add(signal,zero,0,zero,zero,f*frame,false,default,0,0,false,true,1,referenceMissing:f%241);}
        trace.Flush();Need(Directory.GetFiles(temp,"*.wav").Length==0,"rolling trace auto-saved");trace.Flush(true);
        string[] wavs=Directory.GetFiles(temp,"*.wav");Need(wavs.Length==4&&wavs.All(x=>new FileInfo(x).Length==44+60L*rate*2),"rolling trace size");
        using var reader=new BinaryReader(File.OpenRead(wavs.Single(x=>x.EndsWith("-mic.wav"))));reader.BaseStream.Position=44;Need(reader.ReadInt16()==2,"ring oldest frame");reader.BaseStream.Position=reader.BaseStream.Length-2;Need(reader.ReadInt16()==6001,"ring newest frame");
        Need(File.ReadLines(Directory.GetFiles(temp,"*-frames.csv").Single()).Count()==6001,"ring frame metadata");
        var rows=File.ReadAllLines(Directory.GetFiles(temp,"*-frames.csv").Single());
        Need(rows[1].Split(',')[10]=="2"&&rows[^1].Split(',')[10]==(6001%241).ToString(System.Globalization.CultureInfo.InvariantCulture),"trace reference missing sample count");
        Console.WriteLine("Audio setup/live PCM parity and opt-in rolling trace PASS");
    }finally{Directory.Delete(temp,true);}
}

// Bounded transport/control telemetry: counters remain independent of history capacity.
{
    var monitor=new AudioMonitor();
    monitor.NoteEvent("Gateway speech_started",100);
    for(int i=0;i<1030;i++)monitor.Transport("queue_append",i*240L,i*240L,480);
    monitor.Transport("websocket_send_completed",300000,240,480);
    monitor.Transport("capture_withheld",300240,480,480);
    monitor.Transport("queue_drop",300480,720,480);
    monitor.Transport("queue_clear",300720,960,480);
    Need(monitor.QueuedChunks==1030&&monitor.SentChunks==1&&monitor.WithheldChunks==1&&monitor.DroppedChunks==1&&monitor.ClearedChunks==1,"transport counter parity");
    var entries=monitor.RecentEvents(1024,true);
    Need(entries.Length==1024&&entries[0].Timestamp==10*240L&&entries[^1].Name=="queue_clear"&&entries[^1].CaptureStart==960,"transport history bounds and capture timestamp");
    Need(monitor.RecentEvents().Single().Name=="Gateway speech_started","transport must not evict control event");
}

// Timing boundaries, overlapping render segments, and old callback rejection.
{
    var clock=new CaptureSampleClock();Need(clock.Begin(10000)==null,"initial capture anchor");
    clock.Advance(frame);Need(clock.Begin(10240+1440)==null&&clock.Next==10240,"capture jitter tolerance");
    Need(clock.Begin(10240+1441).HasValue&&clock.Next==11681&&clock.Reanchors==1,"capture reanchor boundary");
    var ring=new RenderReferenceBuffer();var samples=new float[frame];Array.Fill(samples,.25f);var timingHistory=new float[frame];int old=ring.Epoch;
    ring.Write(samples,frame,1000,true,old);ring.Write(samples,frame,1240,false,old);
    ring.DiscardFuture(1240);ring.Write(samples,frame,1240,false,old);
    Need(ring.Read(1240,timingHistory,out int missing)==frame&&missing==frame&&timingHistory.All(v=>v==0),"stale render callback restored discarded reference");
    Need(ring.Read(1000,timingHistory,out missing)==0&&timingHistory.All(v=>v==.25f),"past render tail lost on discard");
    int fresh=ring.Epoch;ring.Write(samples,frame,1240,true,fresh);
    Need(ring.Read(1240,timingHistory,out missing)==0&&missing==0,"new render generation ignored");
    Array.Fill(samples,.5f);ring.Write(samples,frame,1120,true,fresh);
    Need(ring.Read(1240,timingHistory,out missing)==120&&missing==120&&timingHistory.Take(120).All(v=>v==.5f)&&timingHistory.Skip(120).All(v=>v==0),"overlapping render invalidation");
    ring.Reset();ring.Write(samples,frame,2000,true,fresh);Need(ring.Read(2000,timingHistory,out missing)==frame,"old generation after reset");
    Console.WriteLine("Capture clock / render epoch and overlap PASS");
}
// Lookahead reset does not leak previous speech.
{
    var signal=new float[frame];
    var onset=new OnsetBuffer(20);var candidate=new float[frame];Array.Fill(candidate,.25f);
    Array.Clear(signal);onset.Push(signal,candidate,true,false);Need(signal.All(v=>v==0),"lookahead warmup");
    Array.Clear(signal);onset.Push(signal,candidate,true,true);Need(onset.RecoveredFrames==1,"onset recovery");
    Array.Clear(signal);onset.Push(signal,candidate,false,false);Need(signal.All(v=>v==.25f),"recovered candidate samples missing at exact lookahead offset");
    onset.Reset();Array.Clear(signal);onset.Push(signal,candidate,false,false);Need(signal.All(v=>v==0)&&onset.RecoveredFrames==0,"old onset leaked across reset");
    Console.WriteLine("Onset state PASS");
}
// Concurrent capture / transport / save. Every saved WAV and CSV must describe one snapshot.
{
    string temp=Path.Combine(Path.GetTempPath(),"motionai-trace-concurrent-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
    try{
        var trace=new AecWaveTrace(temp,"concurrent");var zero=new float[frame];var signal=new float[frame];
        trace.Add(zero,zero,0,zero,zero,0,false,default,0,0,false,true,1);
        Parallel.Invoke(()=>{for(int f=1;f<=200;f++){Array.Fill(signal,f/32768f);trace.Add(signal,zero,0,zero,zero,f*frame,false,default,0,0,false,true,1);}},
            ()=>{for(int f=0;f<200;f++)trace.Note("queue_append",f*frame,f*frame,frame);},
            ()=>{for(int f=0;f<5;f++)trace.Flush(true);});
        trace.Flush(true);
        Need(trace.Status.StartsWith("AEC WAV saved:"),"trace snapshot save failed");
        var csvs=Directory.GetFiles(temp,"*-frames.csv");Need(csvs.Length>0,"concurrent snapshots missing");int largest=0;
        foreach(string csv in csvs){var rows=File.ReadAllLines(csv);int snapshotFrames=rows.Length-1;largest=Math.Max(largest,snapshotFrames);string stem=csv.Substring(0,csv.Length-"-frames.csv".Length);
            foreach(string suffix in new[]{"mic","ref","aec","out"})Need(new FileInfo(stem+"-"+suffix+".wav").Length==44+snapshotFrames*frame*2,"inconsistent snapshot length");
            using var reader=new BinaryReader(File.OpenRead(stem+"-mic.wav"));reader.BaseStream.Position=44;
            for(int f=0;f<snapshotFrames;f++){Need(reader.ReadInt16()==f,"snapshot frame data corrupted");reader.BaseStream.Position+=2*(frame-1);}
        }
        Need(largest==201,"final concurrent snapshot lost frames");
        Console.WriteLine("Concurrent trace snapshot PASS");
    }finally{Directory.Delete(temp,true);}
}
// Measurement storage, state transitions, retry and cancellation without a TTS service.
{
    var take=new AudioSetupTake();Need(take.Mic.Length==0&&take.Ref.Length==0,"eager setup allocation");
    take.Reserve(frame);var takeRaw=new float[frame];Array.Fill(takeRaw,.2f);var reference=new float[2*frame];Array.Fill(reference,.1f,frame,frame);
    take.Add(takeRaw,reference);take.Add(takeRaw,reference);Need(take.Count==2*frame&&take.Ref.Take(take.Count).All(x=>x==.1f),"measurement growth and alignment");
    take.SpeechStart=frame;take.Reset();Need(take.Count==0&&take.SpeechStart==-1,"measurement retry reset");
    Need(AudioSetup.StageCapacity(0,28*rate)==3*rate+frame&&AudioSetup.StageCapacity(1,28*rate)==18*rate+frame&&AudioSetup.NormalSpeechSeconds==12,"measurement stage capacity");
    string setupStateDir=Path.Combine(Path.GetTempPath(),"motionai-setup-state-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(setupStateDir);string profile=Path.Combine(setupStateDir,"profile.json");File.WriteAllText(profile,"previous profile");
    try{
        var prompts=Enumerable.Range(0,6).Select(i=>new float[i==5?6*rate:frame]).ToArray();
        using var setup=new AudioSetup(profile,new RealtimeSettings(),_=>Task.FromResult(prompts));
        Need(SpinWait.SpinUntil(()=>{setup.Tick();return setup.Heading.StartsWith("1 / 6");},5000),"setup prepare");
        var setupInputFrame=new float[frame];var quiet=new float[frame];var renderBlock=new float[frame];long time=0;
        void Feed(float v){Array.Fill(setupInputFrame,v);setup.Read(renderBlock);setup.Observe(setupInputFrame,quiet,time);time+=frame;}
        for(int f=0;f<6000&&setup.MeasurementSnapshot.Stage<4&&setup.Busy;f++)Feed(setup.ReadingText.Length>0&&setup.MeasurementSnapshot.Stage==1?.05f:.001f);
        Need(setup.Busy&&setup.MeasurementSnapshot.Stage==4,"setup reached after-playback stage");
        for(int f=0;f<2000&&setup.ReadingText.Length==0&&setup.Busy;f++)Feed(.001f);
        Need(setup.Busy&&setup.ReadingText=="ありがとうございます．今日も楽しくお話ししましょう．","after-playback reading prompt");
        int beforeWait=setup.MeasurementSnapshot.Samples;for(int f=0;f<100;f++)Feed(.001f);
        Need(setup.MeasurementSnapshot.Samples==beforeWait+100*frame,"speech wait must retain time");
        for(int f=0;f<4;f++)Feed(.05f);
        Need(setup.MeasurementSnapshot.SpeechStart==beforeWait+100*frame,"speech start marker");
        time+=rate;Feed(.05f);Need(!setup.Busy&&setup.CanRetryStage,"discontinuity should fail and permit retry");
        Need(setup.RetryStage()&&setup.MeasurementSnapshot.Samples==0&&setup.MeasurementSnapshot.SpeechStart==-1,"stage retry state");
        setup.Dispose();setup.Tick();Need(!setup.Busy&&setup.Heading=="中止"&&File.ReadAllText(profile)=="previous profile","cancellation changed profile");
    }finally{Directory.Delete(setupStateDir,true);}
    Console.WriteLine("AudioSetup bounded storage / stage timing / retry / cancellation PASS");
}
// Independent profile loader: current tuning, invalid profiles, silent fallback and opt-out.
{
    string folder=Path.Combine(Path.GetTempPath(),"motionai-profile-lifecycle-"+Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(folder);
    try{
        var weights=new float[1024];weights[903]=.3f;
        var profile=new AecProfile{Taps=1024,MaxDelaySamples=7200,Delay=1480,PeakLag=1600,NoisePower=1e-7,VoicePower=.001,Weights=weights,SetupVersion=1,SetupVadSensitivity=.55f,SetupLookaheadMs=300};
        string path=RealtimeAudioProcessor.SetupProfilePath(folder,"device");AudioProfileStore.Save(path,profile);
        var applicationDefaults=new RealtimeSettings();
        Need(applicationDefaults.AecOnsetLookaheadMs==200&&applicationDefaults.AecNearEndVadSensitivity==.5f&&applicationDefaults.AecAutoTune,"application AEC defaults");
        var defaultMonitor=new AudioMonitor();
        var defaultProcessor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,onsetLookaheadMs:applicationDefaults.AecOnsetLookaheadMs,nearEndVadSensitivity:applicationDefaults.AecNearEndVadSensitivity){Monitor=defaultMonitor};
        defaultProcessor.LoadAudioSetup(folder,"device",useTuning:applicationDefaults.AecAutoTune);
        Need(defaultProcessor.CaptureLookaheadMs==200,"200 ms default survives old saved tuning");
        defaultProcessor.BeginCapture(0);defaultProcessor.ProcessCapture(new byte[frame*2]);
        Need(defaultMonitor.Snapshot().Frames[^1].Sensitivity==.55f,"device profile sensitivity is applied");
        defaultProcessor.LoadAudioSetup(folder,"missing-device",useTuning:applicationDefaults.AecAutoTune);
        defaultProcessor.BeginCapture(frame);defaultProcessor.ProcessCapture(new byte[frame*2]);
        Need(defaultProcessor.ProfileLoadFailed&&defaultProcessor.CaptureLookaheadMs==0&&defaultMonitor.Snapshot().Frames[^1].Sensitivity==.5f,"missing profile restores configured sensitivity and protection");
        var profileProcessor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,onsetLookaheadMs:80,nearEndVadSensitivity:.4f);
        profileProcessor.LoadAudioSetup(folder,"device");
        Need(profileProcessor.CaptureLookaheadMs==80&&profileProcessor.Diagnostics.DelayLocked&&!profileProcessor.ProfileLoadFailed,"saved profile must not override configured lookahead");
        profileProcessor.LoadAudioSetup(folder,"device",record:true,useTuning:false);
        Need(profileProcessor.CaptureLookaheadMs==80&&!profileProcessor.ProfileLoadFailed,"manual tuning must restore configured value");
        profileProcessor.BeginCapture(0);profileProcessor.ProcessCapture(new byte[frame*2]);profileProcessor.SaveConversationTrace();
        var diagnosticProfile=AudioProfileStore.Read(Directory.GetFiles(Path.Combine(folder,"traces"),"*-profile.json").Single());
        Need(diagnosticProfile!=null&&diagnosticProfile.SetupLookaheadMs==80&&diagnosticProfile.SetupVadSensitivity==.4f,"diagnostic applied tuning");
        var persisted=AudioProfileStore.Read(path);Need(persisted!=null&&persisted.SetupLookaheadMs==300&&persisted.SetupVadSensitivity==.55f,"load-only mutated disk profile");
        File.WriteAllText(path,"invalid json");profileProcessor.LoadAudioSetup(folder,"device");
        Need(profileProcessor.ProfileLoadFailed&&!profileProcessor.Diagnostics.DelayLocked&&!profileProcessor.TraceEnabled,"invalid profile silent fallback");
        AudioProfileStore.Save(path,profile);profileProcessor.LoadAudioSetup(folder,"device");
        Need(!profileProcessor.ProfileLoadFailed&&profileProcessor.CaptureLookaheadMs==80,"restore valid profile after failure");
        profile.SetupVersion=0;AudioProfileStore.Save(path,profile);profileProcessor.LoadAudioSetup(folder,"device");
        Need(profileProcessor.ProfileLoadFailed&&!profileProcessor.Diagnostics.DelayLocked,"retired profile format must fall back without measurement");
        profile.SetupVersion=1;AudioProfileStore.Save(path,profile);profileProcessor.LoadAudioSetup(folder,"device");
        Need(!profileProcessor.ProfileLoadFailed&&profileProcessor.Diagnostics.DelayLocked,"current profile restored");
        // Confirmation uses the same completion path as the measurement worker.
        var previous=File.ReadAllText(path);
        var candidate=AudioProfileStore.WithAppliedTuning(profile,.85f,80);
        var emptyPrompts=new float[6][];
        using(var setup=new AudioSetup(path,new RealtimeSettings(),_=>Task.FromResult(emptyPrompts),true)){
            setup.CompleteMeasurement(candidate);
            Need(!setup.Busy&&setup.HasPendingProfile&&File.ReadAllText(path)==previous,"measurement must not save before acceptance");
            setup.ResolveProfile(false);
            Need(!setup.HasPendingProfile&&File.ReadAllText(path)==previous,"rejected candidate changed profile");
        }
        using(var setup=new AudioSetup(path,new RealtimeSettings(),_=>Task.FromResult(emptyPrompts),true)){
            setup.CompleteMeasurement(candidate);
            setup.ResolveProfile(true);
            Need(!setup.HasPendingProfile&&AudioProfileStore.Read(path)?.SetupLookaheadMs==80,"accepted candidate not saved");
        }
        string accepted=File.ReadAllText(path);
        using(var setup=new AudioSetup(path,new RealtimeSettings(),_=>Task.FromResult(emptyPrompts),true))setup.CompleteMeasurement(profile);
        Need(File.ReadAllText(path)==accepted,"closing pending result changed saved profile");
        string blocked=Path.Combine(folder,"blocked");Directory.CreateDirectory(blocked);
        using(var setup=new AudioSetup(blocked,new RealtimeSettings(),_=>Task.FromResult(emptyPrompts),true)){
            setup.CompleteMeasurement(candidate);bool failed=false;
            try{setup.ResolveProfile(true);}catch(IOException){failed=true;}catch(UnauthorizedAccessException){failed=true;}
            Need(failed&&setup.HasPendingProfile,"save failure lost pending result");
            setup.ResolveProfile(false);
        }
        using(var setup=new AudioSetup(path,new RealtimeSettings(),_=>Task.FromResult(emptyPrompts)))setup.CompleteMeasurement(profile);
        Need(AudioProfileStore.Read(path)?.SetupLookaheadMs==300,"legacy automatic save changed");
        previous=File.ReadAllText(path);
        profileProcessor.LoadAudioSetup(folder,"device",false,true,true);
        Need(profileProcessor.ProfileBypassed&&profileProcessor.ProfileLoadFailed&&File.ReadAllText(path)==previous,"diagnostic bypass altered profile or protection");
        profileProcessor.LoadAudioSetup(folder,"device");
        Need(!profileProcessor.ProfileBypassed&&!profileProcessor.ProfileLoadFailed,"normal load after bypass");
        Need(!Directory.GetFiles(folder,"*.tmp").Any(),"profile temporary file leak");
    }finally{Directory.Delete(folder,true);}
    Console.WriteLine("Profile load / manual tuning / fallback lifecycle PASS");
}
// Ordered Realtime queue without sockets. Oldest audio may be dropped, control order never changes.
{
    var queue=new RealtimeSendQueue();var dropped=new List<int>();
    void Drop(RealtimeSendQueue.Entry entry)=>dropped.Add((int)entry.Event);
    void Add(int id,bool audio)=>queue.Append(new RealtimeSendQueue.Entry(id,audio,id,1),Drop);
    Add(-1,false);for(int i=0;i<RealtimeSendQueue.AudioCapacity;i++)Add(i,true);Add(-2,false);Add(64,true);
    Need(queue.AudioCount==64&&queue.Count==66&&queue.DroppedAudio==1&&dropped.SequenceEqual(new[]{0}),"queue overflow oldest audio");
    var order=new List<int>();while(queue.TryTake(out var entry))order.Add((int)entry.Event);
    Need(order.SequenceEqual(new[]{-1}.Concat(Enumerable.Range(1,63)).Concat(new[]{-2,64}))&&queue.AudioCount==0,"queue order and accounting");
    Add(-1,false);Add(1,true);Add(-2,false);Add(2,true);queue.DropAudio(Drop);
    Need(queue.Count==2&&queue.AudioCount==0&&queue.DroppedAudio==1&&dropped.SequenceEqual(new[]{0,1,2}),"drop audio retains controls");
    queue.Clear();for(int i=0;i<RealtimeSendQueue.ControlCapacity;i++)Add(-i,false);
    bool overflow=false;try{Add(-999,false);}catch(IOException){overflow=true;}
    Need(overflow&&queue.Count==128&&queue.AudioCount==0,"control overflow must be explicit");queue.Clear();Need(!queue.TryTake(out _),"clear all queue entries");
    Console.WriteLine("Realtime ordered send queue PASS");
}
// Saving after a late send acknowledgement must not lose the event just because no PCM arrived.
{
    string folder=Path.Combine(Path.GetTempPath(),"motionai-trace-tail-"+Guid.NewGuid().ToString("N"));
    try{
        var trace=new AecWaveTrace(folder,"tail");var zeros=new float[frame];
        trace.Add(zeros,zeros,0,zeros,zeros,0,false,default,0,0,false,true,1);trace.Flush(true);
        trace.Note("websocket_send_completed",frame,0,frame);trace.Flush(true);trace.Flush(true);
        var events=Directory.GetFiles(folder,"*-events.jsonl");Need(events.Length==2&&events.Any(f=>File.ReadAllText(f).Contains("websocket_send_completed")),"late transport event must be saved once");
    }finally{Directory.Delete(folder,true);}
    Console.WriteLine("Trace late transport event PASS");
}
Console.WriteLine("AecSmoke PASS");
