namespace VoiceEngine.Core.Realtime;

// A bounded PCM FIFO. Overflow is an explicit fault, never silent loss of speech.
public sealed class AudioBuffer
{
    readonly object gate=new();
    readonly Queue<float[]> queue=new();
    readonly int capacity;
    int offset,count,epoch;
    float level;
    public AudioBuffer(int seconds=30) { if(seconds<1||seconds>600)throw new ArgumentOutOfRangeException(nameof(seconds)); capacity=24000*seconds; }
    public int CapacitySamples=>capacity;
    public int Count { get { lock(gate)return count; } }
    public int Epoch { get { lock(gate)return epoch; } }
    public float Level { get { lock(gate)return level; } }
    public void Append(byte[] pcm)
    {
        if(pcm.Length%2!=0)throw new FormatException("Incomplete PCM16 sample");
        var samples=new float[pcm.Length/2];
        for(int i=0;i<samples.Length;i++)samples[i]=unchecked((short)(pcm[2*i]|pcm[2*i+1]<<8))/32768f;
        lock(gate){if(samples.Length>capacity-count)throw new IOException("Audio playback queue overflow");if(samples.Length>0){queue.Enqueue(samples);count+=samples.Length;}}
    }
    public int Read(float[] destination)=>Read(destination,out _);
    // The epoch travels with the PCM read, not a later observation of the FIFO.
    public int Read(float[] destination,out int readEpoch)
    {
        lock(gate){readEpoch=epoch;int written=0;double energy=0;while(written<destination.Length&&queue.Count>0){var a=queue.Peek();int n=Math.Min(destination.Length-written,a.Length-offset);Array.Copy(a,offset,destination,written,n);for(int i=0;i<n;i++){double v=a[offset+i];energy+=v*v;}written+=n;offset+=n;count-=n;if(offset==a.Length){offset=0;queue.Dequeue();}}Array.Clear(destination,written,destination.Length-written);level=written==0?0:(float)Math.Sqrt(energy/written);return written;}
    }
    public void Clear(){lock(gate){queue.Clear();count=offset=0;level=0;epoch++;}}
}
