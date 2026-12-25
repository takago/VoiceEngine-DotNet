using System;
using System.Collections.Generic;
using System.IO;

namespace VoiceEngine.Core.Realtime;

// Single ordered queue; all access is owned by RealtimeEngine.gate.
// Never drop/reorder control events. Audio overflow drops the oldest queued PCM.
internal sealed class RealtimeSendQueue
{
    internal const int AudioCapacity=64,ControlCapacity=128;
    internal readonly struct Entry
    {
        public readonly object Event;public readonly bool Audio;public readonly long? CaptureStart;public readonly int Samples;
        public Entry(object value,bool audio,long? start,int samples){Event=value;Audio=audio;CaptureStart=start;Samples=samples;}
    }
    readonly LinkedList<Entry> queue=new();
    int audioCount;
    // Read by the bounded-queue regression tests.
    public int Count=>queue.Count;
    public int AudioCount=>audioCount;
    public long DroppedAudio {get;private set;}
    public void Append(Entry entry,Action<Entry> onDrop)
    {
        if(entry.Audio){
            if(audioCount>=AudioCapacity){var node=queue.First;while(node!=null&&!node.Value.Audio)node=node.Next;
                if(node==null)throw new InvalidOperationException("Audio queue accounting");
                var old=node.Value;queue.Remove(node);audioCount--;DroppedAudio++;onDrop(old);}
            audioCount++;
        }else if(queue.Count-audioCount>=ControlCapacity)throw new IOException("Realtime control queue overflow");
        queue.AddLast(entry);
    }
    public bool TryTake(out Entry entry)
    {
        if(queue.First==null){entry=default;return false;}
        entry=queue.First.Value;queue.RemoveFirst();if(entry.Audio)audioCount--;return true;
    }
    public void DropAudio(Action<Entry> onDrop)
    {
        for(var node=queue.First;node!=null;){var next=node.Next;if(node.Value.Audio){var old=node.Value;queue.Remove(node);audioCount--;onDrop(old);}node=next;}
    }
    public void Clear(){queue.Clear();audioCount=0;}
}
