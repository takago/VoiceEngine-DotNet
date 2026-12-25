using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;
using System.Runtime.InteropServices;

namespace VoiceEngine.Desktop;

/// <summary>PortAudio duplex device. Native callback only copies preallocated PCM; worker owns DSP and network admission.</summary>
public sealed unsafe class DesktopAudio : IDisposable
{
    const int MaxFrames=4096, CaptureSlots=32, PlaySlots=8;
    static readonly object nativeGate=new();
    static bool leased;
    readonly RealtimeEngine chat;
    readonly Pa.Callback callback;
    readonly CapturePacket[] capture=Enumerable.Range(0,CaptureSlots).Select(_=>new CapturePacket()).ToArray();
    readonly PlayPacket[] play=Enumerable.Range(0,PlaySlots).Select(_=>new PlayPacket()).ToArray();
    sealed class CapturePacket {public readonly float[] Mic=new float[MaxFrames],Ref=new float[MaxFrames];public int Count,Generation;public long Adc,Dac;}
    sealed class PlayPacket {public readonly float[] Samples=new float[480];public int Count,Generation;}
    int capRead,capWrite,playRead,playWrite,playOffset,generation;
    long captureDrops,callbackFlags,underrunFrames,callbackCount;
    volatile bool stopping,disposed,callbackFailed,renderExpected;
    volatile string fault="";
    IntPtr stream; Thread? worker; bool ownsNative,started;
    int rate=48000,inChannels=1,outChannels=1,ratio=2;
    public string Fault=>fault;
    public int Rate=>rate;
    public long CaptureDrops=>Interlocked.Read(ref captureDrops);
    public long CallbackFlags=>Interlocked.Read(ref callbackFlags);
    public long UnderrunFrames=>Interlocked.Read(ref underrunFrames);
    public long CallbackCount=>Interlocked.Read(ref callbackCount);
    public int QueuedPlaybackPackets=>Math.Max(0,Volatile.Read(ref playWrite)-Volatile.Read(ref playRead));
    public string ProfilePath {get;private set;}="";
    public string DeviceDescription {get;private set;}="";
    public DesktopAudio(RealtimeEngine engine){chat=engine;callback=OnAudio;}
    public static DesktopDevice[] Devices()
    {
        lock(nativeGate){if(leased)throw new InvalidOperationException("Disconnect audio first");Pa.Check(Pa.Pa_Initialize());try{
            int count=Pa.Pa_GetDeviceCount();Pa.Check(count);int input=Pa.Pa_GetDefaultInputDevice(),output=Pa.Pa_GetDefaultOutputDevice();var list=new List<DesktopDevice>();
            for(int i=0;i<count;i++){var d=Pa.Info(i);list.Add(new DesktopDevice(i,Marshal.PtrToStringUTF8(d.Name)??$"Device {i}",Pa.Host(d.HostApi),d.MaxInput,d.MaxOutput,i==input,i==output));}return list.ToArray();
        }finally{Pa.Pa_Terminate();}}
    }
    public void Start(int input,int output,string directory)=>Start(input,output,directory,false);
    public void Start(int input,int output,string directory,bool skipSavedProfile)
    {
        if(disposed||ownsNative)throw new InvalidOperationException("Create a fresh audio adapter");
        lock(nativeGate){if(leased)throw new InvalidOperationException("Desktop audio already open");Pa.Check(Pa.Pa_Initialize());leased=ownsNative=true;}
        try{
            if(input<0)input=Pa.Pa_GetDefaultInputDevice();if(output<0)output=Pa.Pa_GetDefaultOutputDevice();
            var a=Pa.Info(input);var b=Pa.Info(output);if(a.HostApi!=b.HostApi)throw new IOException("Select input and output from the same PortAudio host API");
            if(a.MaxInput<1||b.MaxOutput<1)throw new IOException("Input/output device unavailable");
            var pa=new Pa.Parameters{Device=input,Channels=1,Format=new CULong(1u),Latency=a.LowInput};var pb=new Pa.Parameters{Device=output,Channels=1,Format=new CULong(1u),Latency=b.LowOutput};
            bool found=false;foreach(int hz in new[]{48000,24000}){foreach(int ic in Enumerable.Range(1,Math.Min(2,a.MaxInput))){foreach(int oc in Enumerable.Range(1,Math.Min(2,b.MaxOutput))){pa.Channels=ic;pb.Channels=oc;if(Pa.Pa_IsFormatSupported(ref pa,ref pb,hz)==0){rate=hz;inChannels=ic;outChannels=oc;found=true;break;}}if(found)break;}if(found)break;}
            if(!found)throw new IOException("No supported duplex 48/24 kHz float configuration (mono/stereo)");ratio=rate/24000;
            string inputName=Marshal.PtrToStringUTF8(a.Name)??"input",outputName=Marshal.PtrToStringUTF8(b.Name)??"output";
            DeviceDescription=$"{Pa.Host(a.HostApi)} | {inputName} -> {outputName} | {rate} Hz / {inChannels}:{outChannels} ch";
            string key=$"PortAudio|{Pa.Host(a.HostApi)}|{inputName}|{outputName}|{rate}|{inChannels}|{outChannels}|callback-clock-v1";
            ProfilePath=RealtimeAudioProcessor.SetupProfilePath(directory,key);
            if(chat.AudioProcessing.Diagnostic is { } diag){diag.SetDevice(inputName,DeviceDescription);diag.SetSetupProfile(ProfilePath);}else chat.LoadAudioSetup(directory,key,skipSavedProfile);
            Pa.Check(Pa.Pa_OpenStream(out stream,ref pa,ref pb,rate,new CULong((uint)(rate/100)),new CULong(0u),callback,IntPtr.Zero));
            Pa.Check(Pa.Pa_StartStream(stream));started=true;
            worker=new Thread(Run){IsBackground=true,Name="VoiceEngine desktop DSP"};worker.Start();
        }catch{Dispose();throw;}
    }
    int OnAudio(float* input,float* output,CULong frameCount,Pa.TimeInfo* time,CULong flags,IntPtr user)
    {
        // PortAudio C callback: no locks, allocations, file or network operations.
        int n=(int)frameCount.Value;Interlocked.Increment(ref callbackCount);
        if(flags.Value!=0)Interlocked.Increment(ref callbackFlags);
        if(output==null||n<1)return 2;
        if(stopping||n>MaxFrames||n%ratio!=0||time==null){for(int i=0;i<n*outChannels;i++)output[i]=0;if(!stopping)callbackFailed=true;return 2;}
        int w=capWrite,r=Volatile.Read(ref capRead);bool room=w-r<CaptureSlots;var packet=room?capture[w%CaptureSlots]:null;
        int gen=Volatile.Read(ref generation);int pr=playRead;int missing=0;
        for(int i=0;i<n;i++){
            float sample=0;bool supplied=false;
            while(pr<Volatile.Read(ref playWrite)){
                var p=play[pr%PlaySlots];if(p.Generation!=gen||playOffset>=p.Count*ratio){playOffset=0;Volatile.Write(ref playRead,++pr);continue;}
                sample=p.Samples[playOffset/ratio];playOffset++;supplied=true;break;
            }
            if(!supplied)missing++;
            for(int c=0;c<outChannels;c++)output[i*outChannels+c]=sample;
            if(packet!=null){float v=0;if(input!=null)for(int c=0;c<inChannels;c++)v+=input[i*inChannels+c];packet.Mic[i]=v/inChannels;packet.Ref[i]=sample;}
        }
        // Release completed slot immediately, including at exact callback boundaries.
        if(pr<Volatile.Read(ref playWrite)&&playOffset>=play[pr%PlaySlots].Count*ratio){playOffset=0;Volatile.Write(ref playRead,++pr);}
        if(renderExpected&&missing>0)Interlocked.Add(ref underrunFrames,missing);
        if(packet!=null){long now=RealtimeAudioProcessor.NowSamples;double adc=time->Adc-time->Current,dac=time->Dac-time->Current;
            packet.Adc=now+(long)(double.IsFinite(adc)&&Math.Abs(adc)<2?adc*24000:-n*24000.0/rate);
            packet.Dac=now+(long)(double.IsFinite(dac)&&Math.Abs(dac)<2?dac*24000:n*24000.0/rate);
            packet.Count=n;packet.Generation=gen;Volatile.Write(ref capWrite,w+1);
        }else Interlocked.Increment(ref captureDrops);
        return 0;
    }
    void Run()
    {
        try{
            var encoder=new VoicePcmEncoder(rate,1,24000);var reference=new float[MaxFrames];var audio=new float[480];var diag=chat.AudioProcessing.Diagnostic;int epoch=chat.Audio.Epoch;long renderEnd=long.MinValue;
            while(!stopping){
                if(callbackFailed)throw new IOException("PortAudio callback: unsupported frame size or missing timing information");
                int active=Pa.Pa_IsStreamActive(stream);Pa.Check(active);
                if(active==0)throw new IOException("PortAudio stream stopped unexpectedly");
                int current=chat.Audio.Epoch;if(current!=epoch){epoch=current;Interlocked.Increment(ref generation);chat.AudioProcessing.DiscardFutureRender(RealtimeAudioProcessor.NowSamples);renderEnd=long.MinValue;}
                // Bound app-side playback buffering to two 20 ms packets.
                int pw=playWrite;if(pw-Volatile.Read(ref playRead)<2){int readEpoch=epoch;int n=diag!=null?diag.Read(audio):chat.Audio.Read(audio,out readEpoch);
                    if(n>0&&(diag!=null||readEpoch==chat.Audio.Epoch)){var p=play[pw%PlaySlots];Array.Copy(audio,p.Samples,n);p.Count=n;p.Generation=Volatile.Read(ref generation);Volatile.Write(ref playWrite,pw+1);if(diag==null)chat.MarkAudioDelivered(n,.12,readEpoch);}}
                renderExpected=diag?.NeedsRender??(chat.Audio.Count>0);
                int cr=capRead;
                if(cr==Volatile.Read(ref capWrite)){diag?.Tick();Thread.Sleep(1);continue;}
                var packet=capture[cr%CaptureSlots];int count=packet.Count/ratio;
                for(int i=0;i<count;i++){float sum=0;for(int j=0;j<ratio;j++)sum+=packet.Ref[i*ratio+j];reference[i]=sum/ratio;}
                if(packet.Generation==Volatile.Read(ref generation)){
                    bool fresh=renderEnd==long.MinValue||Math.Abs(packet.Dac-renderEnd)>480;
                    chat.AudioProcessing.WriteRender(reference,count,packet.Dac,fresh);renderEnd=(fresh?packet.Dac:renderEnd)+count;
                }
                chat.AudioProcessing.BeginCapture(packet.Adc-encoder.PendingSamples);
                encoder.Feed(packet.Mic,0,packet.Count,chat.SendCapturedPcm);
                Volatile.Write(ref capRead,cr+1);diag?.Tick();
            }
        }catch(Exception ex){if(!stopping)fault=ex.GetType().Name+": audio worker failed"+(ex is IOException&&ex.Message.Length<250&&!ex.Message.Contains("://")?" — "+ex.Message:" (check device and connection)");}
    }
    public void Dispose()=>Release(true);
    // Tester can release native audio after calibration while retaining a finished
    // diagnostic for explicit saving. Caller owns CloseSetup() in this case.
    public void DisposeKeepingFinishedSetup()
    {
        if(chat.AudioProcessing.Diagnostic?.Setup is not { Busy:false })throw new InvalidOperationException("Audio setup must be finished");
        Release(false);
    }
    void Release(bool closeSetup)
    {
        if(disposed)return;disposed=true;stopping=true;
        // Worker owns Core; join before disposing the session or closing the native stream.
        if(worker!=null&&Thread.CurrentThread!=worker)worker.Join();
        if(stream!=IntPtr.Zero){if(started)Pa.Pa_AbortStream(stream);Pa.Pa_CloseStream(stream);stream=IntPtr.Zero;}
        if(ownsNative){lock(nativeGate){Pa.Pa_Terminate();leased=ownsNative=false;}}
        if(closeSetup)chat.AudioProcessing.Diagnostic?.CloseSetup();chat.AudioProcessing.FlushTrace();
    }
}
