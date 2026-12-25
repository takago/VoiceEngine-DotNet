using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace VoiceEngine.Unity
{
    // Streaming weighted box resampling: no phase reset at capture block boundaries.
    public sealed class VoicePcmEncoder
    {
        public const int Rate=VoiceEngine.Core.Audio.VoicePcmEncoder.Rate,
                         FrameSamples=VoiceEngine.Core.Audio.VoicePcmEncoder.FrameSamples,
                         FrameBytes=VoiceEngine.Core.Audio.VoicePcmEncoder.FrameBytes;
        readonly VoiceEngine.Core.Audio.VoicePcmEncoder inner;
        public VoicePcmEncoder(int sourceRate,int channels):this(sourceRate,channels,Rate){}
        public VoicePcmEncoder(int sourceRate,int channels,int targetRate){inner=new VoiceEngine.Core.Audio.VoicePcmEncoder(sourceRate,channels,targetRate);}
        public int PendingSamples=>inner.PendingSamples;
        public void Feed(float[] data,Action<byte[]> emit)=>inner.Feed(data,emit);
        public static byte[] Wav(byte[] pcm)=>VoiceEngine.Core.Audio.VoicePcmEncoder.Wav(pcm);
    }
    // Snapshot for the main-thread UI. Frame counts refer to 32 ms PCM messages.
    public sealed class VoiceCaptureStats
    {
        public string Device {get; internal set;}
        public int SampleRate {get; internal set;}
        public int Channels {get; internal set;}
        public long CapturedSamples {get; internal set;}
        public float Level {get; internal set;}
        public float Peak {get; internal set;}
        public float Rms {get; internal set;}
        public int WritePosition {get; internal set;}
        public int BufferSamples {get; internal set;}
        public long SentFrames {get; internal set;}
        public int QueuedFrames {get; internal set;}
        public bool NetworkActive {get; internal set;}
    }
    // Single microphone producer, single background socket writer. Never block the Unity
    // thread on network backpressure, or drop/reorder individual PCM frames (VAD input).
    public sealed class VoiceFrameBuffer : IDisposable
    {
        internal const int Capacity=128; // 4.096 s of PCM; bounded, never unbounded latency.
        readonly Queue<byte[]> frames=new Queue<byte[]>();
        readonly SemaphoreSlim available=new SemaphoreSlim(0);
        long sent;
        public long Sent=>Interlocked.Read(ref sent);
        public int Count {get{lock(frames)return frames.Count;}}
        public void Enqueue(byte[] frame)
        {
            if(frame==null||frame.Length!=VoicePcmEncoder.FrameBytes)throw new ArgumentException("Invalid voice frame");
            lock(frames){if(frames.Count>=Capacity)throw new IOException("Voice send queue full ("+Capacity+" frames / 4.096 s; sent "+Sent+" frames). Check network or Engine load; restart microphone.");frames.Enqueue(frame);}
            available.Release();
        }
        public async Task<byte[]> TakeAsync(CancellationToken ct)
        {await available.WaitAsync(ct).ConfigureAwait(false);lock(frames)return frames.Dequeue();}
        public void MarkSent()=>Interlocked.Increment(ref sent);
        public void Dispose()=>available.Dispose();
    }
    // Unity microphone APIs must be called from the Unity main thread (Play Mode).
    public sealed class MicrophoneCapture:IDisposable
    {
        readonly string device; readonly int requestedRate,targetRate;
        AudioClip clip; VoicePcmEncoder encoder; int position,writePosition,safetySamples; bool started;
        float[] fullBlock,partialBlock;
        double lastPoll,lastAdvance; readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
        // Synchronous observer; samples are borrowed and must not be retained.
        public Action<float[],int,int> NativeObserver;
        public float Level {get;private set;}
        float peakEver,rms;long capturedSamples;
        public VoiceCaptureStats Snapshot(VoiceFrameBuffer buffer=null)=>new VoiceCaptureStats{Device=device??"System default",SampleRate=clip.frequency,Channels=clip.channels,CapturedSamples=capturedSamples,Level=Level,Peak=peakEver,Rms=rms,WritePosition=writePosition,BufferSamples=clip.samples,NetworkActive=buffer!=null,SentFrames=buffer?.Sent??0,QueuedFrames=buffer?.Count??0};
        public MicrophoneCapture(string device,int requestedRate,int targetRate=16000){this.device=string.IsNullOrEmpty(device)?null:device;this.requestedRate=requestedRate;this.targetRate=targetRate;}
        public async Task StartAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if(!Application.isPlaying)throw new InvalidOperationException("Enter Play Mode before recording");
            if((Microphone.devices??Array.Empty<string>()).Length==0)throw new InvalidOperationException("No microphone found");
            if(device!=null&&Array.IndexOf(Microphone.devices,device)<0)throw new InvalidOperationException("Selected microphone is no longer available");
            if(Microphone.IsRecording(device))throw new InvalidOperationException("The selected microphone is already recording in Unity. Stop the other microphone operation first.");
            Microphone.GetDeviceCaps(device,out int min,out int max);
            int rate=SelectRate(requestedRate,AudioSettings.outputSampleRate,min,max);
            clip=Microphone.Start(device,true,8,rate);if(clip==null)throw new IOException("Microphone could not start at "+rate+" Hz; try a different capture rate/device and check Unity Audio settings");started=true;
            encoder=new VoicePcmEncoder(clip.frequency,clip.channels,targetRate);
            safetySamples=Math.Max(1,clip.frequency*40/1000); // keep a short distance from the native write head
            double deadline=clock.Elapsed.TotalSeconds+5;
            while(true){ct.ThrowIfCancellationRequested();writePosition=Microphone.GetPosition(device);if(writePosition>=safetySamples&&writePosition<clip.samples)break;if(clock.Elapsed.TotalSeconds>deadline)throw new TimeoutException("Microphone write position did not advance at "+rate+" Hz; check device, Unity Audio, Play Mode pause/focus and permissions");await Task.Delay(20,ct);}
            position=writePosition-safetySamples;
            lastPoll=lastAdvance=clock.Elapsed.TotalSeconds;
        }
        internal static int SelectRate(int requested,int output,int min,int max)
        {
            int rate=requested>0?requested:output>0?output:48000;
            if(min>0)rate=Math.Max(min,rate);if(max>0)rate=Math.Min(max,rate);
            if(rate<8000||rate>192000)throw new ArgumentException("Unsupported microphone sample rate: "+rate);
            return rate;
        }
        internal static int AvailableSamples(int read,int write,int length,int safety)
        {return Math.Max(0,(write-read+length)%length-safety);}
        public void Poll(Action<byte[]> emit,Action<long> beginCapture=null)
        {
            if(!Microphone.IsRecording(device))throw new IOException("Microphone stopped unexpectedly");
            double now=clock.Elapsed.TotalSeconds;double gap=now-lastPoll;
            if(gap>=clip.samples/(double)clip.frequency-.5)throw new IOException("Microphone buffer overrun (Editor paused or stalled for "+gap.ToString("F2")+" s)");lastPoll=now;
            int next=Microphone.GetPosition(device);long captureTime=beginCapture==null?0:VoiceEngine.Core.Realtime.RealtimeAudioProcessor.NowSamples;if(next<0||next>=clip.samples)throw new IOException("Invalid microphone position");
            int advanced=(next-writePosition+clip.samples)%clip.samples;
            if(advanced>(now-lastAdvance+.75)*clip.frequency)throw new IOException("Microphone write position jumped: "+writePosition+" -> "+next+" ("+advanced+" samples in "+(now-lastAdvance).ToString("F2")+" s). Check microphone device / Editor pause.");
            if(advanced>0){writePosition=next;lastAdvance=now;}else if(now-lastAdvance>2)throw new IOException("Microphone write position stopped: "+(device??"System default")+". Check Unity Audio, Play Mode pause/focus and device permissions.");
            int count=AvailableSamples(position,writePosition,clip.samples,safetySamples);
            Level*=(float)Math.Exp(-gap/.25);if(count==0)return;
            // Capture timestamps include the 40 ms safety margin and the encoder carry.
            beginCapture?.Invoke(captureTime-(long)(count+safetySamples)*targetRate/clip.frequency-encoder.PendingSamples);
            capturedSamples+=count;float peak=0;double energy=0;int valid=0;
            while(count>0){int n=Math.Min(count,Math.Min(2048,clip.samples-position));int length=n*clip.channels;float[] block;if(n==2048){if(fullBlock==null||fullBlock.Length!=length)fullBlock=new float[length];block=fullBlock;}else{if(partialBlock==null||partialBlock.Length!=length)partialBlock=new float[length];block=partialBlock;}if(!clip.GetData(block,position))throw new IOException("Could not read microphone samples");foreach(float v in block)if(!float.IsNaN(v)&&!float.IsInfinity(v)){peak=Math.Max(peak,Math.Abs(v));energy+=(double)v*v;valid++;}NativeObserver?.Invoke(block,clip.frequency,clip.channels);encoder.Feed(block,emit);position=(position+n)%clip.samples;count-=n;}
            rms=valid>0?(float)Math.Sqrt(energy/valid):0;peakEver=Math.Max(peakEver,peak);Level=Math.Max(peak,Level);
        }
        public void Dispose(){if(started){started=false;Microphone.End(device);}if(clip!=null){UnityEngine.Object.Destroy(clip);clip=null;}}
    }
}
