using System;

namespace VoiceEngine.Core.Audio;

/// <summary>Streaming weighted box resampling of mono samples. Retains fractional phase across blocks.
/// Input downmix and output quantization belong to the caller. One callback owner per instance.</summary>
public sealed class WeightedSampleAccumulator
{
    readonly int sourceRate;
    int filled;
    double sum;
    public WeightedSampleAccumulator(int sourceRate){if(sourceRate<=0)throw new ArgumentOutOfRangeException(nameof(sourceRate));this.sourceRate=sourceRate;filled=0;sum=0;}
    public void Reset(){filled=0;sum=0;}
    /// <summary>Consume part of one source sample. remaining is initially the target rate.</summary>
    public bool Consume(double mono,ref int remaining,out double value)
    {
        int n=Math.Min(remaining,sourceRate-filled);sum+=mono*n;filled+=n;remaining-=n;
        if(filled==sourceRate){value=sum/sourceRate;filled=0;sum=0;return true;}
        value=0;return false;
    }
}
