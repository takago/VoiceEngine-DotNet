using global::VoiceEngine.Core.Audio;
using System;

namespace VoiceEngine.Core.Realtime;

/// <summary>Offline evaluation through the very same PCM bridge as live capture. No network or files.</summary>
internal sealed class AudioSetupReplay
{
    const int Frame=AcousticEchoCanceller.FrameSamples, Rate=AcousticEchoCanceller.SampleRate;
    readonly RealtimeAudioProcessor processor;
    readonly float[] render=new float[Frame];
    readonly byte[] pcm=new byte[Frame*2];
    public RealtimeAudioProcessor Processor=>processor;
    public AudioSetupReplay(AecProfile profile,bool nearVad,bool hold)
    {
        processor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,profile.Taps,profile.MaxDelaySamples/24,hold,profile.SetupLookaheadMs,nearVad,profile.SetupVadSensitivity);
        if(!processor.LoadEvaluationProfile(profile))throw new InvalidOperationException("学習結果を読み込めません．");
    }
    public void PrimeReference(float[] reference,int start)
    {
        // Do not feed the training microphone to the held-out evaluator.
        int first=Math.Max(0,start-Rate);
        for(int i=first;i+Frame<=start;i+=Frame){Array.Copy(reference,i,render,0,Frame);processor.WriteRender(render,Frame,i,i==first);}
    }
    public byte[] Feed(float[] mic,float[] reference,int count,int at,bool playback)
    {
        Array.Clear(render,0,Frame);Array.Clear(pcm,0,pcm.Length);
        if(at<count){int n=Math.Min(Frame,count-at);Array.Copy(reference,at,render,0,n);for(int i=0;i<n;i++){short v=PcmWaveFile.Encode(mic[at+i]);pcm[2*i]=(byte)v;pcm[2*i+1]=(byte)(v>>8);}}
        processor.WriteRender(render,Frame,at);processor.BeginCapture(at);processor.ProcessCapture(pcm,playback);return pcm;
    }
    public static double Power(byte[] pcm)
    {
        double p=0;for(int i=0;i<pcm.Length;i+=2){double v=unchecked((short)(pcm[i]|pcm[i+1]<<8))/32768.0;p+=v*v;}return p/(pcm.Length/2);
    }
}
