namespace VoiceEngine.ConversationShared;

/// <summary>Bounded FIFO of AEC-processed microphone PCM. One producer, UI changes playback phase.</summary>
public sealed class InterpreterCaptureBuffer
{
    readonly object gate = new();
    readonly Queue<byte[]> frames = new();
    readonly int capacity;
    readonly bool captureWhilePlaying;
    bool playing,userMuted;
    long dropped;
    public InterpreterCaptureBuffer(bool captureWhilePlaying, int capacity=1000)
    {
        if(capacity<1)throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity=capacity;this.captureWhilePlaying=captureWhilePlaying;
    }
    public bool CaptureWhilePlaying=>captureWhilePlaying;
    public (int Frames,long Dropped) State { get { lock(gate)return (frames.Count,dropped); } }
    void Add(byte[] frame)
    {
        if(frames.Count==capacity){frames.Dequeue();dropped++;}
        frames.Enqueue((byte[])frame.Clone());
    }
    public void SetPlaying(bool value,bool discardPending=false)
    {
        lock(gate){
            if(discardPending){dropped+=frames.Count;frames.Clear();}
            if(playing==value)return;
            playing=value;
            // Preserve a boundary across an intentionally skipped playback interval.
            if(value&&!captureWhilePlaying&&frames.Count>0){
                for(int i=0;i<25&&frames.Count<capacity;i++)Add(new byte[960]);
            }
        }
    }
    public void SetUserMuted(bool value,Action updateTransport)
    {
        lock(gate){userMuted=value;if(value)frames.Clear();updateTransport();}
    }
    public void Feed(byte[] pcm,Func<byte[],bool> trySend)
    {
        if(pcm.Length!=960)throw new ArgumentException("Expected 20 ms / 24 kHz mono PCM16");
        lock(gate){
            if(userMuted)return;
            if(playing){if(captureWhilePlaying)Add(pcm);return;}
            if(frames.Count==0&&trySend(pcm))return;
            // Never overtake a previously buffered frame. Replay at <=2x live input rate.
            int sent=0;
            for(;sent<2&&frames.Count>0;sent++){
                if(!trySend(frames.Peek()))break;
                frames.Dequeue();
            }
            if(sent<2&&frames.Count==0&&trySend(pcm))return;
            Add(pcm);
        }
    }
}
