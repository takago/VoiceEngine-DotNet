namespace VoiceEngine.Core.Realtime;

// All access under RealtimeEngine.gate. Device callbacks are estimated playout,
// not an exact DAC clock. Track received and delivered PCM independently of response.done.
internal sealed class PlaybackLedger
{
    internal sealed class Part
    {
        public string Item="";
        public int Index;
        public long Received, Heard;
        public bool Complete;
    }
    sealed class Pending
    {
        public Part? Part;
        public int Samples;
    }
    sealed class Scheduled
    {
        public Part? Part;
        public int Samples, Counted;
        public double Start;
    }
    readonly Dictionary<(string,int),Part> parts=new();
    readonly Queue<Pending> pending=new();
    readonly Queue<Scheduled> scheduled=new();
    double until;
    public void Received(string item,int index,int samples,double now)
    {
        Advance(now);
        if(samples<=0)return;
        Part? p=null;
        if(item.Length>0&&index>=0){var key=(item,index);if(!parts.TryGetValue(key,out p)){p=new Part{Item=item,Index=index};parts.Add(key,p);}p.Received+=samples;}
        pending.Enqueue(new Pending{Part=p,Samples=samples});
    }
    public void Delivered(int samples,double latency,double now)
    {
        Advance(now);
        // Adapters supply a conservative estimate of queued device latency.
        double at=Math.Max(until,now+Math.Max(0,latency));
        while(samples>0&&pending.Count>0){var p=pending.Peek();int n=Math.Min(p.Samples,samples);scheduled.Enqueue(new Scheduled{Part=p.Part,Samples=n,Start=at});at+=n/24000.0;p.Samples-=n;samples-=n;if(p.Samples==0)pending.Dequeue();}
        until=at;
    }
    void Advance(double now)
    {
        while(scheduled.Count>0){var s=scheduled.Peek();int n=(int)Math.Min(s.Samples,Math.Max(0,Math.Floor((now-s.Start)*24000)));if(s.Part!=null)s.Part.Heard+=n-s.Counted;s.Counted=n;if(n<s.Samples)break;scheduled.Dequeue();}
        foreach(var key in parts.Where(x=>x.Value.Complete&&x.Value.Heard>=x.Value.Received).Select(x=>x.Key).ToArray())parts.Remove(key);
    }
    public void CompleteItem(string item){foreach(var p in parts.Values)if(p.Item==item)p.Complete=true;}
    public IEnumerable<(string Item,int Index,long Milliseconds)> Interrupt(double now)
    {
        Advance(now);
        foreach(var p in parts.Values)if(p.Heard<p.Received||!p.Complete)yield return (p.Item,p.Index,p.Heard/24);
    }
    public void Reset(){parts.Clear();pending.Clear();scheduled.Clear();until=0;}
}
