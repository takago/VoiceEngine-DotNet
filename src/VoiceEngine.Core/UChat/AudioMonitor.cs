using System;
using System.Threading;

namespace MotionAI.DotNet.UChat;

/// <summary>Optional, bounded in-memory telemetry. No audio is written to disk by this class.</summary>
public sealed class AudioMonitor
{
    public const int BinsPerFrame = 20, FramesPerSecond = 100;
    const int Capacity = 1000, Frame = AcousticEchoCanceller.FrameSamples;
    readonly object gate = new();
    readonly float[,,] bins = new float[4, Capacity * BinsPerFrame, 2];
    readonly AudioMonitorState[] states = new AudioMonitorState[Capacity];
    int next, count;
    long skipped, appended, withheld, sent, dropped, cleared;
    public long SkippedFrames => Interlocked.Read(ref skipped);
    public long QueuedChunks => Interlocked.Read(ref appended);
    public long WithheldChunks => Interlocked.Read(ref withheld);
    public long SentChunks => Interlocked.Read(ref sent);
    public long DroppedChunks => Interlocked.Read(ref dropped);
    public long ClearedChunks => Interlocked.Read(ref cleared);
    internal void Transport(string name)
    {
        switch(name) {
            case "queue_append": Interlocked.Increment(ref appended); break;
            case "capture_withheld": Interlocked.Increment(ref withheld); break;
            case "websocket_send_completed": Interlocked.Increment(ref sent); break;
            case "queue_drop": Interlocked.Increment(ref dropped); break;
            case "queue_clear": Interlocked.Increment(ref cleared); break;
        }
    }
    // The capture thread never waits for the GUI. Display loss does not affect DSP/transport.
    internal void Publish(float[] mic, float[] history, float[] aec, float[] output, AudioMonitorState state)
    {
        if (!Monitor.TryEnter(gate)) { Interlocked.Increment(ref skipped); return; }
        try {
            for(int c=0;c<4;c++) {
                float[] source=c==0?mic:c==1?history:c==2?aec:output;
                int start=c==1?history.Length-Frame:0;
                for(int j=0;j<BinsPerFrame;j++) {
                    float lo=1,hi=-1;
                    int from=start+j*(Frame/BinsPerFrame);
                    for(int k=0;k<Frame/BinsPerFrame;k++){float v=source[from+k];lo=Math.Min(lo,v);hi=Math.Max(hi,v);}
                    int b=next*BinsPerFrame+j; bins[c,b,0]=lo; bins[c,b,1]=hi;
                }
            }
            states[next]=state; next=(next+1)%Capacity; count=Math.Min(count+1,Capacity);
        } finally { Monitor.Exit(gate); }
    }
    public AudioMonitorSnapshot Snapshot(double seconds=2,int columns=600)
    {
        if(double.IsNaN(seconds)||seconds<=0||seconds>10||columns<1||columns>2000) throw new ArgumentOutOfRangeException();
        lock(gate) {
            int frames=Math.Min(count,Math.Max(1,(int)Math.Ceiling(seconds*FramesPerSecond)));
            int n=frames*BinsPerFrame, width=Math.Min(columns,n);
            var envelope=new float[4,width,2]; var history=new AudioMonitorState[frames];
            int first=(next-frames+Capacity)%Capacity;
            for(int i=0;i<frames;i++)history[i]=states[(first+i)%Capacity];
            for(int c=0;c<4;c++) for(int j=0;j<width;j++) {
                float lo=1,hi=-1; int a=j*n/width,b=(j+1)*n/width;
                for(int k=a;k<b;k++){int q=(first*BinsPerFrame+k)%(Capacity*BinsPerFrame);lo=Math.Min(lo,bins[c,q,0]);hi=Math.Max(hi,bins[c,q,1]);}
                envelope[c,j,0]=lo; envelope[c,j,1]=hi;
            }
            return new AudioMonitorSnapshot(envelope,history,SkippedFrames,QueuedChunks,WithheldChunks,SentChunks,DroppedChunks,ClearedChunks);
        }
    }
}

public readonly struct AudioMonitorState
{
    public long Timestamp {get;}
    public AecDiagnostics Aec {get;}
    public bool Playback {get;}
    public bool VadCandidate {get;}
    public bool EchoDominant {get;}
    public bool SendProtected {get;}
    public bool SendAllowed {get;}
    public bool SendConfirmed {get;}
    public bool ProfileVerified {get;}
    public bool SetupMode {get;}
    public float VadConfidence {get;}
    public float Correlation {get;}
    public float Coherence {get;}
    public float Gain {get;}
    public float Sensitivity {get;}
    public double FrameMs {get;}
    public int ReferenceMissing {get;}
    public int LookaheadMs {get;}
    public AudioMonitorState(long timestamp,AecDiagnostics aec,bool playback,bool vadCandidate,bool echoDominant,bool sendProtected,bool sendAllowed,bool sendConfirmed,bool profileVerified,bool setupMode,float vadConfidence,float correlation,float coherence,float gain,float sensitivity,double frameMs,int referenceMissing,int lookaheadMs)
    {Timestamp=timestamp;Aec=aec;Playback=playback;VadCandidate=vadCandidate;EchoDominant=echoDominant;SendProtected=sendProtected;SendAllowed=sendAllowed;SendConfirmed=sendConfirmed;ProfileVerified=profileVerified;SetupMode=setupMode;VadConfidence=vadConfidence;Correlation=correlation;Coherence=coherence;Gain=gain;Sensitivity=sensitivity;FrameMs=frameMs;ReferenceMissing=referenceMissing;LookaheadMs=lookaheadMs;}
}
public sealed class AudioMonitorSnapshot
{
    public float[,,] Envelope {get;}
    public AudioMonitorState[] Frames {get;}
    public long Skipped, Queued, Withheld, Sent, Dropped, Cleared;
    internal AudioMonitorSnapshot(float[,,] envelope,AudioMonitorState[] frames,long skipped,long queued,long withheld,long sent,long dropped,long cleared)
    {Envelope=envelope;Frames=frames;Skipped=skipped;Queued=queued;Withheld=withheld;Sent=sent;Dropped=dropped;Cleared=cleared;}
}
public sealed class AudioLiveTuning
{
    public float VadSensitivity {get;}
    public bool VadEnabled {get;}
    public bool HoldOnDoubleTalk {get;}
    public bool LogEvents {get;}
    public AudioLiveTuning(float vadSensitivity,bool vadEnabled,bool holdOnDoubleTalk,bool logEvents)
    {if(!AudioProcessingDefaults.ValidSensitivity(vadSensitivity))throw new ArgumentOutOfRangeException(nameof(vadSensitivity));VadSensitivity=vadSensitivity;VadEnabled=vadEnabled;HoldOnDoubleTalk=holdOnDoubleTalk;LogEvents=logEvents;}
}
