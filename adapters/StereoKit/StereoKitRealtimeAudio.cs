using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;
using global::StereoKit;

namespace VoiceEngine.StereoKit;

/// <summary>All StereoKit calls must be on its frame thread. The stream ring stays below 100 ms.</summary>
public sealed class StereoKitRealtimeAudio : IDisposable
{
    readonly RealtimeEngine chat;
    readonly VoicePcmEncoder encoder=new(48000,1,24000);
    readonly float[] mic=new float[4096], audio=new float[480], up=new float[960];
    readonly Action<byte[]> send;
    float[] read;
    Sound? stream;
    SoundInst instance;
    int epoch;
    bool started,disposed,startAttempted;
    long renderEnd=long.MinValue;
    // Give the estimated reference clock 40 ms of headroom for frame polling
    // and ADC latency. AEC delay includes this offset (not a measured DAC time).
    const int ReferenceLeadSamples=960;
    public StereoKitRealtimeAudio(RealtimeEngine chat){this.chat=chat;send=chat.SendCapturedPcm;read=mic;epoch=chat.Audio.Epoch;}
    public static string SetupDeviceKey(string device)=>"StereoKit|"+device+"|48000|aec3-head-relative-lead40|setup3";
    static string ProfileDirectory(string? path)=>path??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MotionAI","aec");
    static string ProfilePath(string device,string? path)=>RealtimeAudioProcessor.SetupProfilePath(ProfileDirectory(path),SetupDeviceKey(device));
    public static bool HasSetupFile(string device,string? profilePath=null)=>File.Exists(ProfilePath(device,profilePath));
    public static string DescribeSetup(string device,string? profilePath=null)=>AudioProfileStore.Describe(ProfilePath(device,profilePath));
    public void Start(string device,string? profilePath=null){if(disposed||startAttempted)throw new InvalidOperationException("Create a new audio adapter for each session");startAttempted=true;try{if(Microphone.IsRecording)throw new InvalidOperationException("Microphone already in use");if(!Microphone.Start(device=="default"?null:device))throw new IOException("Microphone start failed");started=true;string profileDirectory=ProfileDirectory(profilePath),deviceKey=SetupDeviceKey(device);if(chat.AudioProcessing.Diagnostic is { } diag){diag.SetDevice(device,"StereoKit 48000 Hz / mono API -> 24000 Hz mono");diag.SetSetupProfile(RealtimeAudioProcessor.SetupProfilePath(profileDirectory,deviceKey));}else chat.LoadAudioSetup(profileDirectory,deviceKey);}catch{Dispose();throw;}}
    public void Tick(Vec3 position)
    {
        if(!started)return;
        if(!Microphone.IsRecording)throw new IOException("Microphone stopped");
        if(epoch!=chat.Audio.Epoch){epoch=chat.Audio.Epoch;renderEnd=long.MinValue;if(stream!=null)instance.Stop();stream=null;chat.AudioProcessing.DiscardFutureRender(RealtimeAudioProcessor.NowSamples-ReferenceLeadSamples);}
        // AEC must train against the same playback path used for TTS. In AEC
        // mode keep the source at the listener, avoiding avatar-distance/pan
        // changes to the room response. Other modes retain spatial playback.
        if(chat.AudioProcessing.Mode==RealtimeAudioMode.AecFullDuplex)position=Input.Head.position;
        var diag=chat.AudioProcessing.Diagnostic;
        for(int i=0;i<5&&(diag!=null?diag.NeedsRender:chat.Audio.Count>0);i++){
            if(stream!=null&&stream.UnreadSamples>=3840)break;
            int readEpoch=epoch;int n=diag!=null?diag.Read(audio):chat.Audio.Read(audio,out readEpoch);if(n==0)break;
            // StereoKit uses 48 kHz. Duplicate samples (2x) for a simple bounded conversion.
            // Keep the existing exact-length stream write for a partial last chunk.
            float[] chunk=n==audio.Length?up:new float[2*n];for(int k=0;k<n;k++){chunk[k*2]=audio[k];chunk[k*2+1]=audio[k];}
            int queued=stream==null?0:(int)stream.UnreadSamples;
            long renderStart=RealtimeAudioProcessor.NowSamples+queued/2-ReferenceLeadSamples;
            bool fresh=stream==null||!instance.IsPlaying||renderEnd==long.MinValue||(queued==0&&Math.Abs(renderStart-renderEnd)>480);
            if(!fresh&&Math.Abs(renderStart-renderEnd)<=2400)renderStart=renderEnd;
            renderEnd=renderStart+n;
            if(stream==null){stream=Sound.CreateStream(.5f);stream.WriteSamples(chunk);instance=stream.Play(position);}
            else{stream.WriteSamples(chunk);if(!instance.IsPlaying)instance=stream.Play(position);}
            chat.AudioProcessing.WriteRender(audio,n,renderStart,fresh);
            if(diag==null)chat.MarkAudioDelivered(n,stream.UnreadSamples/48000.0+.12,readEpoch);
        }
        if(stream!=null&&instance.IsPlaying)instance.Position=position;
        for(int i=0;i<8&&Microphone.Sound.UnreadSamples>0;i++){
            int n=Microphone.Sound.ReadSamples(ref read);if(n<=0)break;
            // The post-read queue depth plus the samples actually read anchors
            // the first sample, rather than assuming the pre-read depth stayed fixed.
            long first=RealtimeAudioProcessor.NowSamples-((long)Microphone.Sound.UnreadSamples+n)/2-encoder.PendingSamples;
            chat.AudioProcessing.BeginCapture(first);encoder.Feed(read,0,n,send);
        }
        diag?.Tick();
    }
    public void Dispose(){if(disposed)return;disposed=true;if(started&&Microphone.IsRecording)Microphone.Stop();started=false;if(stream!=null)instance.Stop();stream=null;chat.AudioProcessing.Diagnostic?.CloseSetup();chat.AudioProcessing.FlushTrace();}
}
