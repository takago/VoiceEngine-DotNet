using System;

namespace VoiceEngine.Core.Realtime;

// RealtimeEngine gate owns all accesses. A transport queue is not a physical DAC clock.
internal sealed class PlaybackTimeline
{
    double until;
    public bool Active(int queued,double now)=>queued>0||now<until;
    public string State(int queued,double now)=>queued>0?"Queued / playing":now<until?"Draining (estimated)":"Idle";
    public bool Delivered(int samples,double latency,double now,bool halfDuplexFallback)
    {
        bool starts=now>=until;
        until=Math.Max(until,now+Math.Max(0,latency)+(halfDuplexFallback ? .35 : 0)+samples/24000.0);
        return starts;
    }
    public void Reset()=>until=0;
}
