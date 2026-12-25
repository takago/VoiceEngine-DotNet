using global::VoiceEngine.Core.Audio;
using System;
using System.IO;
using System.Text.Json;
using System.Collections.Generic;

namespace VoiceEngine.Core.Realtime;

// Allocated only on explicit opt-in. Capture writes frames; transport writes events; save snapshots before disk I/O.
// The four channels share a processing timestamp. Final PCM is delayed by lookahead.
internal sealed class AecWaveTrace
{
    const int Rate=AcousticEchoCanceller.SampleRate, Frame=AcousticEchoCanceller.FrameSamples;
    const int Capacity=60*Rate, Slots=Capacity/Frame;
    readonly short[][] channels={new short[Capacity],new short[Capacity],new short[Capacity],new short[Capacity]};
    readonly FrameState[] states=new FrameState[Slots];
    readonly string directory,label;
    int next,count;
    long total,revision,savedRevision;
    AecProfile? profile;
    readonly object dataGate=new(), saveGate=new();
    readonly Queue<TraceEvent> events=new();
    readonly struct TraceEvent
    {
        public readonly long At;public readonly string Name;public readonly long? CaptureStart;public readonly int Samples;
        public TraceEvent(long at,string name,long? start,int samples){At=at;Name=name;CaptureStart=start;Samples=samples;}
    }
    public void Note(string name,long timestamp,long? captureStart=null,int samples=0)
    {
        lock(dataGate){events.Enqueue(new TraceEvent(timestamp,name,captureStart,samples));revision++;while(events.Count>24000)events.Dequeue();}
    }
    volatile string status="AEC WAV recording enabled (last 60 s)";
    public string Status=>status;
    public AecWaveTrace(string directory,string label="capture"){this.directory=directory;this.label=label;}
    public void SetProfile(AecProfile? value){lock(dataGate){profile=value;revision++;}}
    readonly struct FrameState
    {
        public readonly long Timestamp;public readonly int ReferenceMissing;public readonly bool Playback,Far,DoubleTalk,Protected,Allow;
        public readonly double Delay;public readonly float Correlation,Vad,Gain;
        public FrameState(long timestamp,bool playback,AecDiagnostics d,float corr,float vad,bool protect,bool allow,float gain,int referenceMissing){Timestamp=timestamp;ReferenceMissing=referenceMissing;Playback=playback;Far=d.FarEndActive;DoubleTalk=d.DoubleTalk;Delay=d.DelayMs;Correlation=corr;Vad=vad;Protected=protect;Allow=allow;Gain=gain;}
    }
    public void Add(float[] mic,float[] reference,int start,float[] aec,float[] output,long timestamp,bool playback,AecDiagnostics d,float correlation,float vad,bool protect,bool allow,float gain,int referenceMissing=0)
    {
        lock(dataGate){
        int at=next*Frame;
        for(int i=0;i<Frame;i++){channels[0][at+i]=PcmWaveFile.Encode(mic[i]);channels[1][at+i]=PcmWaveFile.Encode(reference[start+i]);channels[2][at+i]=PcmWaveFile.Encode(aec[i]);channels[3][at+i]=PcmWaveFile.Encode(output[i]);}
        states[next]=new FrameState(timestamp,playback,d,correlation,vad,protect,allow,gain,referenceMissing);
        next=(next+1)%Slots;count=Math.Min(Slots,count+1);total++;revision++;
        }
    }
    // Serialise saves, not capture. Copy chronological data under the short data lock;
    // WAV/CSV/JSON writes never hold a lock required by capture or transport.
    public void Flush(bool force=false)
    {
        if(!force)return;
        lock(saveGate){
            try{
                short[][] snapshot;FrameState[] frameSnapshot;TraceEvent[] eventSnapshot;
                AecProfile? profileSnapshot;long snapshotTotal,snapshotRevision;int snapshotCount;
                lock(dataGate){
                    if(count==0||savedRevision==revision)return;
                    snapshotCount=count;snapshotTotal=total;snapshotRevision=revision;int first=(next-count+Slots)%Slots;
                    snapshot=new short[channels.Length][];
                    int sampleCount=count*Frame,offset=first*Frame,head=Math.Min(sampleCount,Capacity-offset);
                    for(int c=0;c<channels.Length;c++){
                        snapshot[c]=new short[sampleCount];
                        Array.Copy(channels[c],offset,snapshot[c],0,head);
                        Array.Copy(channels[c],0,snapshot[c],head,sampleCount-head);
                    }
                    frameSnapshot=new FrameState[count];int frameHead=Math.Min(count,Slots-first);
                    Array.Copy(states,first,frameSnapshot,0,frameHead);
                    Array.Copy(states,0,frameSnapshot,frameHead,count-frameHead);
                    eventSnapshot=events.ToArray();profileSnapshot=profile;
                }
                Directory.CreateDirectory(directory);
                string stem=Path.Combine(directory,"aec-"+label+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
                string[] names={"mic","ref","aec","out"};
                for(int c=0;c<snapshot.Length;c++){int channel=c;PcmWaveFile.Write(stem+"-"+names[c]+".wav",Rate,snapshotCount*Frame,i=>snapshot[channel][i]);}
                using(var writer=new StreamWriter(stem+"-frames.csv")){
                    writer.WriteLine("timestamp_samples,playback_active,far_end,double_talk,delay_ms,correlation,vad,send_protected,send_allowed,input_gain,reference_missing_samples");
                    foreach(var f in frameSnapshot)writer.WriteLine(FormattableString.Invariant($"{f.Timestamp},{f.Playback},{f.Far},{f.DoubleTalk},{f.Delay:R},{f.Correlation:R},{f.Vad:R},{f.Protected},{f.Allow},{f.Gain:R},{f.ReferenceMissing}"));
                }
                using(var writer=new StreamWriter(stem+"-events.jsonl")){
                    long cutoff=frameSnapshot[0].Timestamp;
                    foreach(var e in eventSnapshot)if(e.At>=cutoff||(e.CaptureStart.HasValue&&e.CaptureStart.Value>=cutoff))writer.WriteLine(JsonSerializer.Serialize(new {timestamp_samples=e.At,name=e.Name,capture_start=e.CaptureStart,samples=e.Samples}));
                }
                if(profileSnapshot!=null)File.WriteAllText(stem+"-profile.json",JsonSerializer.Serialize(profileSnapshot));
                File.WriteAllText(stem+"-metadata.json",JsonSerializer.Serialize(new {sample_rate=Rate,frame_samples=Frame,frames=snapshotCount,total_frames=snapshotTotal,lookahead_ms=profileSnapshot?.SetupLookaheadMs,output="local final PCM, not WebSocket acknowledgement",reference="capture-aligned float render quantized to PCM16"}));
                savedRevision=snapshotRevision;status="AEC WAV saved: "+stem;
            }catch(Exception e){status="AEC WAV save failed: "+e.GetType().Name;}
        }
    }
}
