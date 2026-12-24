namespace VoiceEngine.Tester;

// UI-thread only; one latest pending value per channel, never queues every slider tick.
internal sealed class VolumeChangeQueue
{
    int? input,output;
    internal int Revision { get; private set; }
    internal bool HasPending=>input.HasValue||output.HasValue;
    internal bool Has(bool source)=>source?input.HasValue:output.HasValue;
    internal void Enqueue(bool source,int percent)
    {
        if(percent<0||percent>100)throw new System.ArgumentOutOfRangeException(nameof(percent));
        if(source)input=percent;else output=percent;
        Revision++;
    }
    internal bool TryTake(out bool source,out int percent)
    {
        source=input.HasValue;
        var next=source?input:output;
        percent=next.GetValueOrDefault();
        if(!next.HasValue)return false;
        Clear(source);return true;
    }
    internal void Clear(bool source){if(source)input=null;else output=null;}
    internal void Clear(){input=output=null;}
}
