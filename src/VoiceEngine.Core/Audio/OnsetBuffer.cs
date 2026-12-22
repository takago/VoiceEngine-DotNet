using System;

namespace MotionAI.DotNet;

// Fixed lookahead. Recover only candidate residuals, allowing short gaps
// between candidates; the caller selects the permitted recovery signal.
// Never emits extra packets.
internal sealed class OnsetBuffer
{
    const int Frame=AcousticEchoCanceller.FrameSamples;
    readonly int Delay, Slots;
    readonly float[] normal, recover;
    readonly bool[] pending;
    int next,count,run,gap;
    public OnsetBuffer(int ms){Delay=ms/10;Slots=Delay+1;normal=new float[Slots*Frame];recover=new float[Slots*Frame];pending=new bool[Slots];}
    public long RecoveredFrames {get;private set;}
    public void Reset(){next=count=run=gap=0;Array.Clear(pending,0,pending.Length);RecoveredFrames=0;}
    public void Push(float[] output,float[] linear,
        bool candidate,bool confirmed,float gain)
    {
        int offset=next*Frame;
        Array.Copy(output,0,normal,offset,Frame);
        pending[next]=candidate&&!confirmed;
        if(pending[next])for(int i=0;i<Frame;i++)recover[offset+i]=Math.Max(-1,Math.Min(1,linear[i]*gain));
        if(candidate){
            if(confirmed){
                for(int age=1;age<=Math.Min(run,Delay);age++){
                    int slot=(next-age+Slots)%Slots;
                    if(!pending[slot])continue;
                    Array.Copy(recover,slot*Frame,normal,slot*Frame,Frame);pending[slot]=false;RecoveredFrames++;
                }
            }
            run=Math.Min(Delay,run+1);gap=0;
        }else if(run>0&&gap<10){gap++;run=Math.Min(Delay,run+1);}else{run=gap=0;}
        next=(next+1)%Slots;
        if(count<Delay){count++;Array.Clear(output,0,Frame);return;}
        int read=next*Frame;Array.Copy(normal,read,output,0,Frame);pending[next]=false;
    }
}
