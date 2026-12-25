using System;

namespace VoiceEngine.Core.Audio;

/// <summary>Timestamped render history in 24 kHz samples. The render callback writes; capture reads an atomic window.</summary>
internal sealed class RenderReferenceBuffer
{
    const int Rate=AcousticEchoCanceller.SampleRate, Size=65536, Mask=Size-1;
    readonly float[] samples=new float[Size];
    readonly long[] stamps=new long[Size];
    readonly object gate=new();
    long next=long.MinValue,segments,reanchors;
    int epoch;
    public int Epoch {get{lock(gate)return epoch;}}
    double maxJumpMs;
    public RenderReferenceBuffer()=>Array.Fill(stamps,long.MinValue);
    public string Summary {get{lock(gate)return $"render segments {segments}, render reanchors {reanchors} | max render jump {maxJumpMs:F1} ms";}}
    public void Reset(){lock(gate){Array.Fill(stamps,long.MinValue);next=long.MinValue;unchecked{epoch++;}}}
    public void ResetMetrics(){lock(gate){segments=reanchors=0;maxJumpMs=0;}}
    void Invalidate(long first,long end){
        // Each timestamp occupies exactly one slot. Short overlaps do not scan 65k entries.
        if(end-first<Size){for(long t=first;t<end;t++){int slot=(int)(t&Mask);if(stamps[slot]==t)stamps[slot]=long.MinValue;}}
        else for(int i=0;i<Size;i++)if(stamps[i]>=first&&stamps[i]<end)stamps[i]=long.MinValue;
    }
    public void Write(float[] input,int count,long estimatedStart,bool newSegment,int? expectedEpoch=null)
    {
        if(input==null||count<0||count>input.Length)throw new ArgumentException("AEC render buffer");
        if(count==0)return;
        lock(gate){
            if(expectedEpoch.HasValue&&expectedEpoch.Value!=epoch)return;
            if(next==long.MinValue||newSegment){
                // A fresh segment can overlap old scheduled samples after an underrun. Retain only the past.
                if(next!=long.MinValue&&estimatedStart<next)Invalidate(estimatedStart,next);
                segments++;next=estimatedStart;
            }else if(Math.Abs(estimatedStart-next)>Rate/10){
                reanchors++;maxJumpMs=Math.Max(maxJumpMs,Math.Abs(estimatedStart-next)*1000.0/Rate);
                if(estimatedStart<next)Invalidate(estimatedStart,next);
                next=estimatedStart;
            }
            for(int i=0;i<count;i++){long t=next+i;int slot=(int)(t&Mask);float v=input[i];samples[slot]=float.IsNaN(v)||float.IsInfinity(v)?0:Math.Max(-1,Math.Min(1,v));stamps[slot]=t;}
            next+=count;
        }
    }
    public void DiscardFuture(long now){lock(gate){for(int i=0;i<Size;i++)if(stamps[i]>=now)stamps[i]=long.MinValue;next=long.MinValue;unchecked{epoch++;}}}
    public int Read(long captureStart,float[] history,out int currentMissing)
    {
        int frame=AcousticEchoCanceller.FrameSamples,offset=history.Length-frame,missing=0,absent=0;
        long start=captureStart-offset;
        lock(gate){for(int i=0;i<history.Length;i++){long t=start+i;int slot=(int)(t&Mask);if(stamps[slot]==t)history[i]=samples[slot];else{history[i]=0;missing++;if(i>=offset)absent++;}}}
        currentMissing=absent;return missing;
    }
}
