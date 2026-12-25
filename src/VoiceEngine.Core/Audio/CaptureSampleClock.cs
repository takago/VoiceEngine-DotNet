using System;
using System.Diagnostics;

namespace VoiceEngine.Core.Audio;

// Device estimates include encoder carry. Monotonic sample timeline is distinct from network playback state.
internal sealed class CaptureSampleClock
{
    const int Rate=AcousticEchoCanceller.SampleRate;
    public static long Now=>(long)(Stopwatch.GetTimestamp()*(double)Rate/Stopwatch.Frequency);
    public long Next {get;private set;}=long.MinValue;
    public long Reanchors {get;private set;}
    public double MaxJumpMs {get;private set;}
    public void Reset()=>Next=long.MinValue;
    public void ResetMetrics(){Reanchors=0;MaxJumpMs=0;}
    public double? Begin(long estimate)
    {
        if(Next==long.MinValue){Next=estimate;return null;}
        if(Math.Abs(estimate-Next)<=Rate*60/1000)return null;
        double jump=(estimate-Next)*1000.0/Rate;Reanchors++;MaxJumpMs=Math.Max(MaxJumpMs,Math.Abs(jump));Next=estimate;return jump;
    }
    public void Advance(int samples)=>Next+=samples;
}
