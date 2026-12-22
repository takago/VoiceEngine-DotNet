using System;

namespace MotionAI.DotNet;

// Single capture-thread owner. Preserves the existing asymmetric gain ramp.
internal sealed class InputGainController
{
    public float Applied {get;private set;}=1;
    public void Reset()=>Applied=1;
    public void Apply(float[] output,float desired,bool confirmed)
    {
        Applied=confirmed||desired<Applied?desired:Applied+.5f*(desired-Applied);
        for(int i=0;i<AcousticEchoCanceller.FrameSamples;i++)output[i]=Math.Max(-1,Math.Min(1,output[i]*Applied));
    }
}
