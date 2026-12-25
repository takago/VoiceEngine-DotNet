namespace VoiceEngine.Core.Audio;

/// <summary>Mono 48 kHz float input, 16 kHz PCM WAV output. Single-threaded; no device dependency.</summary>
public sealed class VoicePcm
{
    readonly int maxSamples; readonly bool vad, waitForSpeech;
    readonly Queue<short[]> history = new();
    readonly List<short> pcm = new();
    readonly short[] frame = new short[320];
    int inputCount, decimation, frameCount, silentFrames; double sum; bool speech;
    public bool Complete { get; private set; }
    public int SampleCount => pcm.Count;
    public VoicePcm(int seconds, bool vad = true) : this(seconds, vad, false) { }
    /// <summary>With waitForSpeech, the duration limit starts at speech detection, not at microphone start.</summary>
    public VoicePcm(int seconds, bool vad, bool waitForSpeech)
    {
        if (seconds < 1 || seconds > 30) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (waitForSpeech && !vad) throw new ArgumentException("Waiting for speech requires VAD");
        maxSamples = seconds * 48000; this.vad = vad; this.waitForSpeech = waitForSpeech; speech = !vad;
    }
    public void Push(float[] samples, int count) => Push(samples, 0, count);
    /// <summary>Returns consumed input samples, so the next utterance can receive any unconsumed tail.</summary>
    public int Push(float[] samples, int offset, int count)
    {
        if (samples == null || offset < 0 || count < 0 || offset > samples.Length - count) throw new ArgumentException("Invalid sample range");
        int i = 0;
        for (; i < count && !Complete; i++)
        {
            float x = samples[offset + i]; sum += float.IsNaN(x) || float.IsInfinity(x) ? 0 : Math.Max(-1, Math.Min(1, x));
            if (!waitForSpeech || speech) inputCount++;
            if (++decimation == 3)
            {
                frame[frameCount++] = (short)Math.Round(sum / 3 * 32767); sum = 0; decimation = 0;
                if (frameCount == frame.Length) FlushFrame();
            }
            if (inputCount >= maxSamples) Complete = true;
        }
        return i;
    }
    void FlushFrame()
    {
        if (frameCount == 0) return;
        int count = frameCount; frameCount = 0;
        bool active = false;
        if (vad)
        {
            double energy = 0;
            for (int i = 0; i < count; i++) { double y = frame[i] / 32768.0; energy += y*y; }
            active = Math.Sqrt(energy / count) >= .012;
        }
        if (!speech)
        {
            // Only pre-roll frames must survive reuse of the input buffer.
            var block = new short[count]; Array.Copy(frame, block, count);
            history.Enqueue(block); while (history.Count > 50) history.Dequeue();
            if (active)
            {
                speech = true;
                if (waitForSpeech) inputCount = count * 3;
                foreach (var b in history) pcm.AddRange(b);
                history.Clear();
            }
        }
        else
        {
            for (int i = 0; i < count; i++) pcm.Add(frame[i]);
            if (vad) { silentFrames = active ? 0 : silentFrames + 1; if (silentFrames >= 30) Complete = true; }
        }
    }
    public byte[] Finish()
    {
        FlushFrame(); Complete = true;
        if (!speech || pcm.Count < 1600) throw new IOException("No speech detected or microphone unavailable");
        using var result = new MemoryStream(); using var w = new BinaryWriter(result);
        PcmWaveFile.WriteHeader(w,16000,pcm.Count);
        foreach (short x in pcm) w.Write(x); w.Flush(); return result.ToArray();
    }
}
