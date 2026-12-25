using global::VoiceEngine.Core.Audio;
using System;
using System.Threading;

namespace VoiceEngine.Core.Realtime;

/// <summary>Optional, bounded in-memory telemetry. No audio is written to disk by this class.</summary>
public sealed class AudioMonitor
{
    public const int BinsPerFrame = 20, FramesPerSecond = 100;
    const int Capacity = 1000, Frame = AcousticEchoCanceller.FrameSamples;
    readonly object gate = new();
    readonly float[,,] bins = new float[4, Capacity * BinsPerFrame, 2];
    readonly AudioMonitorState[] states = new AudioMonitorState[Capacity];
    readonly AudioSignalLevel[] latestLevels = new AudioSignalLevel[4];
    readonly object eventGate = new();
    readonly AudioMonitorEvent[] events = new AudioMonitorEvent[256], transportEvents = new AudioMonitorEvent[1024];
    int eventNext, eventCount, transportNext, transportCount;
    long eventSkipped, timelineResets;
    int next, count;
    long skipped, appended, withheld, sent, dropped, cleared;
    public long SkippedFrames => Interlocked.Read(ref skipped);
    public long QueuedChunks => Interlocked.Read(ref appended);
    public long WithheldChunks => Interlocked.Read(ref withheld);
    public long SentChunks => Interlocked.Read(ref sent);
    public long DroppedChunks => Interlocked.Read(ref dropped);
    public long ClearedChunks => Interlocked.Read(ref cleared);
    internal void Transport(string name, long timestamp, long? captureStart, int samples)
    {
        switch(name) {
            case "queue_append": Interlocked.Increment(ref appended); break;
            case "capture_withheld": Interlocked.Increment(ref withheld); break;
            case "websocket_send_completed": Interlocked.Increment(ref sent); break;
            case "queue_drop": Interlocked.Increment(ref dropped); break;
            case "queue_clear": Interlocked.Increment(ref cleared); break;
            default: return;
        }
        NoteEvent(name, timestamp, captureStart, samples, true);
    }
    internal void NoteEvent(string name, long timestamp, long? captureStart = null, int samples = 0, bool transport = false)
    {
        // Independent, bounded event history. Neither capture nor transport waits for the GUI.
        if (!Monitor.TryEnter(eventGate)) { Interlocked.Increment(ref eventSkipped); return; }
        try {
            var entry = new AudioMonitorEvent(name, timestamp, captureStart, samples);
            if (transport) {
                transportEvents[transportNext] = entry;
                transportNext = (transportNext + 1) % transportEvents.Length;
                transportCount = Math.Min(transportCount + 1, transportEvents.Length);
            } else {
                events[eventNext] = entry;
                eventNext = (eventNext + 1) % events.Length;
                eventCount = Math.Min(eventCount + 1, events.Length);
            }
        } finally { Monitor.Exit(eventGate); }
    }
    public AudioMonitorEvent[] RecentEvents(int limit = 12, bool transport = false)
    {
        var buffer=transport?transportEvents:events;
        if (limit < 1 || limit > buffer.Length) throw new ArgumentOutOfRangeException(nameof(limit));
        lock (eventGate) {
            int n = Math.Min(limit, transport?transportCount:eventCount);
            int end=transport?transportNext:eventNext;
            var result = new AudioMonitorEvent[n];
            for (int i = 0; i < n; i++) result[i] = buffer[(end - n + i + buffer.Length) % buffer.Length];
            return result;
        }
    }
    public long SkippedEvents => Interlocked.Read(ref eventSkipped);
    // The capture thread never waits for the GUI. Display loss does not affect DSP/transport.
    internal void Publish(float[] mic, float[] history, float[] aec, float[] output, AudioMonitorState state)
    {
        if (!Monitor.TryEnter(gate)) { Interlocked.Increment(ref skipped); return; }
        try {
            // A backward/overlapping capture reanchor starts a fresh display epoch.
            // Forward jumps retain the old frames and are rendered as missing time.
            if (count > 0 && state.Timestamp < states[(next + Capacity - 1) % Capacity].Timestamp + Frame) {
                count = next = 0;
                timelineResets++;
            }
            for(int c=0;c<4;c++) {
                float[] source=c==0?mic:c==1?history:c==2?aec:output;
                int start=c==1?history.Length-Frame:0;
                double power=0;
                float peak=0;
                for(int j=0;j<BinsPerFrame;j++) {
                    float lo=1,hi=-1;
                    int from=start+j*(Frame/BinsPerFrame);
                    for(int k=0;k<Frame/BinsPerFrame;k++){float v=source[from+k];lo=Math.Min(lo,v);hi=Math.Max(hi,v);power+=(double)v*v;peak=Math.Max(peak,Math.Abs(v));}
                    int b=next*BinsPerFrame+j; bins[c,b,0]=lo; bins[c,b,1]=hi;
                }
                latestLevels[c]=new AudioSignalLevel(power/Frame,peak);
            }
            states[next]=state; next=(next+1)%Capacity; count=Math.Min(count+1,Capacity);
        } finally { Monitor.Exit(gate); }
    }
    public AudioMonitorSnapshot Snapshot(double seconds=2,int columns=600)
    {
        if(double.IsNaN(seconds)||seconds<=0||seconds>10||columns<1||columns>2000) throw new ArgumentOutOfRangeException();
        lock(gate) {
            if (count == 0)
                return new AudioMonitorSnapshot(new float[4,0,2], Array.Empty<AudioMonitorState>(), Array.Empty<bool>(),
                    Array.Empty<AudioSignalLevel>(), 0, 0, 0, timelineResets,
                    SkippedFrames,QueuedChunks,WithheldChunks,SentChunks,DroppedChunks,ClearedChunks);
            // Time span, not frame count: preserve forward gaps from skipped telemetry or device reanchors.
            long end = states[(next + Capacity - 1) % Capacity].Timestamp + Frame;
            int oldest = (next - count + Capacity) % Capacity;
            long start = Math.Max(states[oldest].Timestamp, end - (long)Math.Ceiling(seconds * AcousticEchoCanceller.SampleRate));
            long span = end - start;
            const int binSamples = Frame / BinsPerFrame;
            int width = Math.Min(columns, (int)((span + binSamples - 1) / binSamples));
            var envelope = new float[4,width,2];
            var present = new bool[width];
            int first = oldest, frames = count;
            while (frames > 0 && states[first].Timestamp + Frame <= start) { first = (first+1)%Capacity; frames--; }
            var history = new AudioMonitorState[frames];
            long covered = 0;
            for (int i=0;i<frames;i++) {
                int slot=(first+i)%Capacity;
                var state=states[slot]; history[i]=state;
                covered+=Math.Min(end,state.Timestamp+Frame)-Math.Max(start,state.Timestamp);
                for (int j=0;j<BinsPerFrame;j++) {
                    long a=Math.Max(0,state.Timestamp+j*binSamples-start);
                    long b=Math.Min(span,state.Timestamp+(j+1)*binSamples-start);
                    if(b<=a) continue;
                    // A bin may straddle a display column. Preserve its extrema in both;
                    // missing columns are never rendered as zero-valued audio.
                    int from=(int)(a*width/span), to=(int)((b*width-1)/span);
                    int q=slot*BinsPerFrame+j;
                    for(int col=from;col<=to;col++) {
                        for(int c=0;c<4;c++) {
                            float lo=bins[c,q,0],hi=bins[c,q,1];
                            envelope[c,col,0]=present[col]?Math.Min(envelope[c,col,0],lo):lo;
                            envelope[c,col,1]=present[col]?Math.Max(envelope[c,col,1],hi):hi;
                        }
                        present[col]=true;
                    }
                }
            }
            return new AudioMonitorSnapshot(envelope,history,present,(AudioSignalLevel[])latestLevels.Clone(),
                start,end,span-covered,timelineResets,SkippedFrames,QueuedChunks,WithheldChunks,SentChunks,DroppedChunks,ClearedChunks);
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
    public bool VadEnabled {get;}
    public bool HoldOnDoubleTalk {get;}
    public bool LogEvents {get;}
    public bool CoefficientsProtected {get;}
    public AudioMonitorState(long timestamp,AecDiagnostics aec,bool playback,bool vadCandidate,bool echoDominant,bool sendProtected,bool sendAllowed,bool sendConfirmed,bool profileVerified,bool setupMode,float vadConfidence,float correlation,float coherence,float gain,float sensitivity,double frameMs,int referenceMissing,int lookaheadMs)
        : this(timestamp,aec,playback,vadCandidate,echoDominant,sendProtected,sendAllowed,sendConfirmed,profileVerified,setupMode,vadConfidence,correlation,coherence,gain,sensitivity,frameMs,referenceMissing,lookaheadMs, false, false, false, false) {}
    public AudioMonitorState(long timestamp,AecDiagnostics aec,bool playback,bool vadCandidate,bool echoDominant,bool sendProtected,bool sendAllowed,bool sendConfirmed,bool profileVerified,bool setupMode,float vadConfidence,float correlation,float coherence,float gain,float sensitivity,double frameMs,int referenceMissing,int lookaheadMs,bool vadEnabled,bool holdOnDoubleTalk,bool logEvents,bool coefficientsProtected)
    {Timestamp=timestamp;Aec=aec;Playback=playback;VadCandidate=vadCandidate;EchoDominant=echoDominant;SendProtected=sendProtected;SendAllowed=sendAllowed;SendConfirmed=sendConfirmed;ProfileVerified=profileVerified;SetupMode=setupMode;VadConfidence=vadConfidence;Correlation=correlation;Coherence=coherence;Gain=gain;Sensitivity=sensitivity;FrameMs=frameMs;ReferenceMissing=referenceMissing;LookaheadMs=lookaheadMs;VadEnabled=vadEnabled;HoldOnDoubleTalk=holdOnDoubleTalk;LogEvents=logEvents;CoefficientsProtected=coefficientsProtected;}
}
/// <summary>Latest captured 10 ms frame, not a window average. Silence is floored at -120 dBFS.</summary>
public readonly struct AudioSignalLevel
{
    public double RmsPower {get;}
    public float Peak {get;}
    public double RmsDbfs => 10*Math.Log10(Math.Max(1e-12,RmsPower));
    public double PeakDbfs => 20*Math.Log10(Math.Max(1e-6,Peak));
    internal AudioSignalLevel(double rmsPower,float peak) { RmsPower=rmsPower; Peak=peak; }
}
public readonly struct AudioMonitorEvent
{
    public string Name {get;}
    public long Timestamp {get;}
    public long? CaptureStart {get;}
    public int Samples {get;}
    internal AudioMonitorEvent(string name,long timestamp,long? captureStart,int samples)
    { Name=name; Timestamp=timestamp; CaptureStart=captureStart; Samples=samples; }
}
public sealed class AudioMonitorSnapshot
{
    public float[,,] Envelope {get;}
    public AudioMonitorState[] Frames {get;}
    public bool[] ColumnPresent {get;}
    public AudioSignalLevel[] LatestLevels {get;}
    public long StartTimestamp {get;}
    public long EndTimestamp {get;}
    public long MissingSamples {get;}
    public long TimelineResets {get;}
    public long Skipped, Queued, Withheld, Sent, Dropped, Cleared;
    internal AudioMonitorSnapshot(float[,,] envelope,AudioMonitorState[] frames,bool[] present,AudioSignalLevel[] levels,long start,long end,long missing,long resets,long skipped,long queued,long withheld,long sent,long dropped,long cleared)
    {Envelope=envelope;Frames=frames;ColumnPresent=present;LatestLevels=levels;StartTimestamp=start;EndTimestamp=end;MissingSamples=missing;TimelineResets=resets;Skipped=skipped;Queued=queued;Withheld=withheld;Sent=sent;Dropped=dropped;Cleared=cleared;}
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
