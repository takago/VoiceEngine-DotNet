using System;

namespace MotionAI.DotNet;

// An applied profile is validated for the current audio setup format.
// Only the capture owner may load a profile into a filter.
internal sealed class AudioProfileLoader
{
    public AecProfile Profile {get;}
    public double NoisePower {get;}
    public double VoicePower {get;}
    public float InputGain {get;}
    AudioProfileLoader(AecProfile p,double noise,double voice){Profile=p;NoisePower=noise;VoicePower=voice;InputGain=Gain(noise,voice);}
    internal static double SafePower(double p)=>double.IsNaN(p)||double.IsInfinity(p)?0:Math.Max(0,Math.Min(1,p));
    internal static bool VoiceDetected(double noise,double voice)=>voice>Math.Max(1e-9,noise*4);
    internal static float Gain(double noise,double voice)=>VoiceDetected(noise,voice)?(float)Math.Max(.5,Math.Min(8,.12/Math.Sqrt(voice))):1;
    internal static AudioProfileLoader? Apply(AcousticEchoCanceller filter,AecProfile? p)
    {
        if(p==null||!AudioProfileStore.ValidTuning(p))return null;
        double noise=SafePower(p.NoisePower),voice=SafePower(p.VoicePower);
        if(!VoiceDetected(noise,voice)||!filter.TryLoadProfile(p))return null;
        filter.SetVoicePower(voice);
        return new AudioProfileLoader(p,noise,voice);
    }
    internal static AudioProfileLoader? ReadAndApply(AcousticEchoCanceller filter,string path)
    {
        try{return Apply(filter,AudioProfileStore.Read(path));}
        catch(Exception){filter.Reset();return null;}
    }
}
