using Android.Media;
using Android.Media.Audiofx;
using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;

namespace VoiceEngine.Mobile;

/// <summary>Foreground-only Android PCM adapter. Native AEC is optional; timestamps are estimates.</summary>
public sealed class AndroidAudio : IDisposable
{
    readonly RealtimeEngine chat;
    readonly bool nativeAec;
    readonly Action<byte[]>? captureSink;
    AudioRecord? capture;
    AudioTrack? render;
    AcousticEchoCanceler? effect;
    AudioManager? manager; Mode previousMode; bool changedMode;
    Thread? captureThread,renderThread;
    volatile bool stopping,disposed;
    volatile string fault="";
    // VOICEENGINE_PLAYBACK_DIAGNOSTICS
    // VOICEENGINE_ANDROID_CHAT_V2
    int rate=48000;
    int toneRequested;
    public void RequestTestTone()=>Interlocked.Exchange(ref toneRequested,1);
    bool selectedSpeaker, legacySpeakerChanged, previousSpeaker;
    volatile string playbackStatus="出力待機中";
    public string PlaybackStatus=>playbackStatus;
    const string LogTag="VoiceEngineAudio";
    void SelectSpeaker()
    {
        if(manager==null)return;
        if(OperatingSystem.IsAndroidVersionAtLeast(31)){
            foreach(var device in manager.AvailableCommunicationDevices){
                if(device.Type!=AudioDeviceType.BuiltinSpeaker)continue;
                selectedSpeaker=manager.SetCommunicationDevice(device);
                global::Android.Util.Log.Info(LogTag,"Communication speaker selected: "+selectedSpeaker);
                break;
            }
        }else{
            previousSpeaker=manager.SpeakerphoneOn;
            manager.SpeakerphoneOn=true;legacySpeakerChanged=true;
        }
    }
    void PublishPlayback(AudioTrack track,long readSamples,long writtenSamples,long queued,float peak,long toneSamples)
    {
        string route=track.RoutedDevice?.Type.ToString()??"unknown";
        playbackStatus=$"出力: {route} | PCM読出 {readSamples/24000.0:F2}s | 書込 {writtenSamples/(double)rate:F2}s | FIFO {chat.Audio.Count} | head {(uint)track.PlaybackHeadPosition} | buffer {track.BufferSizeInFrames} | queued {queued} | speech peak {peak:F3} | test {toneSamples/(double)rate:F2}s";
        global::Android.Util.Log.Info(LogTag,playbackStatus);
    }
    public string Fault=>fault;
    public float MicLevel {get;private set;}
    public string Description {get;private set;}="";
    public AndroidAudio(RealtimeEngine engine,bool useNativeAec):this(engine,useNativeAec,null){}
    public AndroidAudio(RealtimeEngine engine,bool useNativeAec,Action<byte[]>? captureSink){chat=engine;nativeAec=useNativeAec;this.captureSink=captureSink;}
    public void Start()
    {
        if(disposed||capture!=null)throw new InvalidOperationException("Create a fresh Android audio adapter");
        try{
            if(nativeAec){manager=global::Android.App.Application.Context.GetSystemService(global::Android.Content.Context.AudioService) as AudioManager;if(manager==null)throw new IOException("Android AudioManager unavailable");previousMode=manager.Mode;manager.Mode=Mode.InCommunication;changedMode=true;SelectSpeaker();}
            foreach(int hz in new[]{48000,24000}){
                int input=AudioRecord.GetMinBufferSize(hz,ChannelIn.Mono,Encoding.Pcm16bit);int output=AudioTrack.GetMinBufferSize(hz,ChannelOut.Mono,Encoding.Pcm16bit);
                if(input<=0||output<=0)continue;
                var rec=new AudioRecord(nativeAec?AudioSource.VoiceCommunication:AudioSource.Mic,hz,ChannelIn.Mono,Encoding.Pcm16bit,Math.Max(input,hz/5));
                var play=new AudioTrack(nativeAec?global::Android.Media.Stream.VoiceCall:global::Android.Media.Stream.Music,hz,ChannelOut.Mono,Encoding.Pcm16bit,Math.Max(output,hz/5),AudioTrackMode.Stream);
                if(rec.State==State.Initialized&&play.State==AudioTrackState.Initialized){capture=rec;render=play;rate=hz;break;}rec.Release();rec.Dispose();play.Release();play.Dispose();
            }
            if(capture==null||render==null)throw new IOException("AudioRecord / AudioTrack initialization failed");
            if(AcousticEchoCanceler.IsAvailable){effect=AcousticEchoCanceler.Create(capture.AudioSessionId);if(effect!=null){effect.SetEnabled(nativeAec);if(nativeAec&&!effect.Enabled)throw new IOException("Android AEC could not be enabled");}}
            if(nativeAec&&effect?.Enabled!=true)throw new IOException("Android AEC is not available on this device");
            // No independent Pure C# AEC calibration in this candidate. Core still owns half/full duplex admission and transport.
            if(chat.AudioProcessing.Mode==RealtimeAudioMode.AecFullDuplex)throw new InvalidOperationException("Android Pure C# AEC calibration is not yet enabled");
            Description=$"Android {rate} Hz mono | native AEC {(nativeAec?"ON":"not requested")} | {chat.AudioProcessing.Mode}";
            render.SetVolume(1f);render.Play();capture.StartRecording();
            global::Android.Util.Log.Info(LogTag,Description);
            captureThread=new Thread(CaptureLoop){IsBackground=true,Name="VoiceEngine Android capture"};renderThread=new Thread(RenderLoop){IsBackground=true,Name="VoiceEngine Android render"};captureThread.Start();renderThread.Start();
        }catch{Dispose();throw;}
    }
    void CaptureLoop()
    {
        try{var rec=capture!;var raw=new short[rate/50];var samples=new float[raw.Length];var encoder=new VoicePcmEncoder(rate,1,24000);Action<byte[]> send=captureSink??chat.SendCapturedPcm;
            while(!stopping){int n=rec.Read(raw,0,raw.Length);if(n<=0){if(stopping)return;throw new IOException("AudioRecord read failed");}double power=0;for(int i=0;i<n;i++){samples[i]=raw[i]/32768f;power+=samples[i]*samples[i];}MicLevel=(float)Math.Sqrt(power/n);
                if(captureSink==null)chat.AudioProcessing.BeginCapture(RealtimeAudioProcessor.NowSamples-(long)n*24000/rate-encoder.PendingSamples);encoder.Feed(samples,0,n,send);}
        }catch(Exception ex){if(!stopping)fault=ex.GetType().Name+": microphone failed";}
    }
    void RenderLoop()
    {
        // MODE_STREAM may require a full buffer before the playback head advances.
        // Keep the sink fed with 20 ms frames, including silence. Blocking Write
        // provides backpressure; do not stop filling at an arbitrary 40 ms.
        try{
            var track=render!;int ratio=rate/24000,epoch=chat.Audio.Epoch;
            var pcm=new float[480];var data=new short[480*ratio];
            long written=0,totalRead=0,totalWritten=0,toneWritten=0,lastReport=0;
            float peak=0;int toneRemaining=0;const int toneLength=24000;
            while(!stopping){
                int current=chat.Audio.Epoch;
                if(current!=epoch){
                    epoch=current;track.Pause();track.Flush();track.Play();written=0;toneRemaining=0;
                    chat.AudioProcessing.DiscardFutureRender(RealtimeAudioProcessor.NowSamples);
                }
                if(Interlocked.Exchange(ref toneRequested,0)!=0)toneRemaining=toneLength;
                if(!chat.MicMuted)toneRemaining=0;
                long queued=Math.Max(0,written-(uint)track.PlaybackHeadPosition);
                int n=chat.Audio.Read(pcm,out int readEpoch);
                if(readEpoch!=epoch||readEpoch!=chat.Audio.Epoch)continue;
                totalRead+=n;
                for(int i=0;i<n;i++)peak=Math.Max(peak,Math.Abs(pcm[i]));
                Array.Clear(pcm,n,pcm.Length-n);
                bool tone=n==0&&toneRemaining>0&&chat.MicMuted;
                if(tone){
                    for(int i=0;i<pcm.Length&&toneRemaining>0;i++,toneRemaining--){
                        int pos=toneLength-toneRemaining;
                        double env=Math.Min(1.0,Math.Min(pos,toneRemaining)/240.0);
                        pcm[i]=(float)(0.12*env*Math.Sin(2*Math.PI*660*pos/24000.0));
                    }
                }
                for(int i=0;i<pcm.Length;i++){
                    short value=(short)Math.Round(Math.Clamp(pcm[i],-1f,32767f/32768)*32768);
                    for(int j=0;j<ratio;j++)data[i*ratio+j]=value;
                }
                int offset=0;
                while(offset<data.Length&&!stopping&&readEpoch==chat.Audio.Epoch){
                    int actual=track.Write(data,offset,data.Length-offset);
                    if(actual<=0){if(stopping)return;throw new IOException("AudioTrack write failed: "+actual);}
                    offset+=actual;written+=actual;totalWritten+=actual;if(tone)toneWritten+=actual;
                }
                int delivered=Math.Min(n,offset/ratio);
                // Silence and the local diagnostic tone are not server audio.
                if(delivered>0&&readEpoch==chat.Audio.Epoch)
                    chat.MarkAudioDelivered(delivered,Math.Max(.15,(queued+offset)/(double)rate+.08),readEpoch);
                long now=Environment.TickCount64;
                if(now-lastReport>=1000){
                    PublishPlayback(track,totalRead,totalWritten,Math.Max(0,written-(uint)track.PlaybackHeadPosition),peak,toneWritten);
                    lastReport=now;
                }
            }
        }catch(Exception ex){if(!stopping){fault=ex is IOException?ex.Message:ex.GetType().Name+": speaker failed";global::Android.Util.Log.Error(LogTag,fault);}}
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;stopping=true;
        try{capture?.Stop();}catch{}try{render?.Pause();}catch{}
        captureThread?.Join();renderThread?.Join();
        try{effect?.Release();}catch{}effect?.Dispose();try{capture?.Release();}catch{}capture?.Dispose();try{render?.Flush();render?.Release();}catch{}render?.Dispose();
        if(changedMode&&manager!=null){
            try{if(selectedSpeaker&&OperatingSystem.IsAndroidVersionAtLeast(31))manager.ClearCommunicationDevice();else if(legacySpeakerChanged)manager.SpeakerphoneOn=previousSpeaker;}catch{}
            try{manager.Mode=previousMode;}catch{}changedMode=false;
        }
    }
}
