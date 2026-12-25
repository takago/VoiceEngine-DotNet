using global::VoiceEngine.Core.Audio;
using System;

namespace VoiceEngine.Core.Realtime;

/// <summary>Bounded measurement storage. Each take is owned by the capture thread until evaluation starts.</summary>
internal sealed class AudioSetupTake
{
    const int Limit=AcousticEchoCanceller.SampleRate*48;
    public float[] Mic {get;private set;}=Array.Empty<float>();
    public float[] Ref {get;private set;}=Array.Empty<float>();
    public int Count,Clipped,SpeechStart=-1,EvaluationStart;
    public float[]? EvaluationOutput;
    public string EvaluationReport="";
    public void Reserve(int samples)
    {
        if(samples<0||samples>Limit)throw new InvalidOperationException("録音時間が上限を超えました．");
        if(samples<=Mic.Length)return;
        var mic=Mic;var reference=Ref;Array.Resize(ref mic,samples);Array.Resize(ref reference,samples);Mic=mic;Ref=reference;
    }
    public void Reset(){Count=Clipped=EvaluationStart=0;SpeechStart=-1;EvaluationOutput=null;EvaluationReport="";}
    public void Add(float[] mic,float[] history)
    {
        if(history.Length<mic.Length||mic.Length>Limit-Count)throw new InvalidOperationException("録音時間が上限を超えました．");
        int needed=Count+mic.Length;
        // Normally preallocated at the start of each stage. Expand only for an unusually long drain.
        if(needed>Mic.Length)Reserve(Math.Min(Limit,Math.Max(needed,Mic.Length+AcousticEchoCanceller.SampleRate*2)));
        for(int i=0;i<mic.Length;i++)if(Math.Abs(mic[i])>=.98)Clipped++;
        Array.Copy(mic,0,Mic,Count,mic.Length);Array.Copy(history,history.Length-mic.Length,Ref,Count,mic.Length);Count=needed;
    }
}
