namespace VoiceEngine.Core.Realtime;

// All access under RealtimeEngine.gate. Device callbacks are estimated playout,
// not an exact DAC clock. Track received and delivered PCM independently of response.done.
internal sealed class PlaybackLedger
{
    const double SamplesPerSecond = 24000.0;
    const int SamplesPerMillisecond = 24;

    internal sealed class Part
    {
        public string Item = "";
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

    readonly Dictionary<(string, int), Part> parts = new();
    readonly Queue<Pending> pending = new();
    readonly Queue<Scheduled> scheduled = new();
    double until;

    public void Received(string item, int index, int samples, double now)
    {
        Advance(now);
        if (samples <= 0) return;
        Part? part = null;
        if (item.Length > 0 && index >= 0)
        {
            var key = (item, index);
            if (!parts.TryGetValue(key, out part))
            {
                part = new Part { Item = item, Index = index };
                parts.Add(key, part);
            }
            part.Received += samples;
        }
        pending.Enqueue(new Pending { Part = part, Samples = samples });
    }

    public void Delivered(int samples, double latency, double now)
    {
        Advance(now);
        // Adapters supply a conservative estimate of queued device latency.
        double at = Math.Max(until, now + Math.Max(0, latency));
        while (samples > 0 && pending.Count > 0)
        {
            var next = pending.Peek();
            int count = Math.Min(next.Samples, samples);
            scheduled.Enqueue(new Scheduled { Part = next.Part, Samples = count, Start = at });
            at += count / SamplesPerSecond;
            next.Samples -= count;
            samples -= count;
            if (next.Samples == 0) pending.Dequeue();
        }
        until = at;
    }

    void Advance(double now)
    {
        while (scheduled.Count > 0)
        {
            var next = scheduled.Peek();
            int heard = (int)Math.Min(next.Samples, Math.Max(0, Math.Floor((now - next.Start) * SamplesPerSecond)));
            if (next.Part != null) next.Part.Heard += heard - next.Counted;
            next.Counted = heard;
            if (heard < next.Samples) break;
            scheduled.Dequeue();
        }
        foreach (var key in parts.Where(x => x.Value.Complete && x.Value.Heard >= x.Value.Received).Select(x => x.Key).ToArray())
            parts.Remove(key);
    }

    public void CompleteItem(string item)
    {
        foreach (var part in parts.Values)
            if (part.Item == item) part.Complete = true;
    }

    public IEnumerable<(string Item, int Index, long Milliseconds)> Interrupt(double now)
    {
        Advance(now);
        foreach (var part in parts.Values)
            if (part.Heard < part.Received || !part.Complete)
                yield return (part.Item, part.Index, part.Heard / SamplesPerMillisecond);
    }

    public void Reset()
    {
        parts.Clear();
        pending.Clear();
        scheduled.Clear();
        until = 0;
    }
}
