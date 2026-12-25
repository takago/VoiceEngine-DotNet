using System.Security.Cryptography;
using System.Text.Json;
using VoiceEngine.Core.Audio;
using VoiceEngine.Core.Realtime;

// The verification wrapper substitutes the v0.9.11 load-only API in its baseline copy.
// Same machine/runtime only: SIMD/floating-point implementations can differ between platforms.
const int Frame=240,Rate=24000,Taps=1024,Lag=1600,Delay=1480,Frames=720;
string directory=Path.Combine(Path.GetTempPath(),"motionai-parity-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try{
    foreach(int setup in new[]{1}){
        var weights=new float[Taps];weights[Taps-1-(Lag-Delay)]=.30f;
        var profile=new AecProfile{Taps=Taps,MaxDelaySamples=7200,Delay=Delay,PeakLag=Lag,NoisePower=1e-7,VoicePower=.001,Weights=weights,SetupVersion=setup,SetupVadSensitivity=.55f,SetupLookaheadMs=300};
        File.WriteAllText(RealtimeAudioProcessor.SetupProfilePath(directory,"test"),JsonSerializer.Serialize(profile));
        var processor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,onsetLookaheadMs:300,nearEndVadSensitivity:.55f);
        processor.LoadAudioSetup(directory,"test");
        if(processor.ProfileLoadFailed)throw new Exception("profile must load silently");
        var rng=new Random(541);var render=new float[Frames*Frame];var mic=new float[Frame];var reference=new float[Frame];var pcm=new byte[Frame*2];
        float low=0;for(int i=0;i<render.Length;i++){low=.75f*low+.25f*(float)(rng.NextDouble()*2-1);int f=i/Frame;render[i]=(f<60||f>=200&&f<250||f>=500)?0:.4f*low;}
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long origin=10000000;
        for(int f=0;f<Frames;f++){
            int t=f*Frame;Array.Copy(render,t,reference,0,Frame);
            if(f==250||f==500)processor.DiscardFutureRender(origin+t);
            processor.WriteRender(reference,Frame,origin+t,f==0||f==250||f==500);
            if(f==330||f==550)processor.RequestCaptureReset();
            processor.BeginCapture(origin+t);
            for(int i=0;i<Frame;i++){int j=t+i;float speech=(f>=150&&f<200||f>=360&&f<410||f>=550&&f<600)?(.05f*(float)Math.Sin(j*.08)+.02f*(float)Math.Sin(j*.17)):0;mic[i]=(j>=Lag?.3f*render[j-Lag]:0)+speech+.0001f*(float)(rng.NextDouble()*2-1);int v=(int)Math.Round(Math.Clamp(mic[i],-1,32767f/32768)*32768);pcm[2*i]=(byte)v;pcm[2*i+1]=(byte)(v>>8);}
            processor.ProcessCapture(pcm,f>=60&&f<500);hash.AppendData(pcm);
            var d=processor.Diagnostics;hash.AppendData(new[]{(byte)(d.DelayLocked?1:0),(byte)(d.DoubleTalk?1:0),(byte)(d.FarEndActive?1:0)});
        }
        if(Directory.Exists(Path.Combine(directory,"traces")))throw new Exception("diagnostic recording disabled");
        Console.WriteLine($"PCM-PARITY setup={setup}: {Convert.ToHexString(hash.GetHashAndReset())}");
    }
}finally{Directory.Delete(directory,true);}

// Independent resampler regression: awkward blocks, non-finite and out-of-range capture values.
foreach(int sourceRate in new[]{8000,16000,44100,48000,96000}){
    foreach(int targetRate in new[]{16000,24000}){
        var encoder=new VoicePcmEncoder(sourceRate,2,targetRate);using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var input=new float[sourceRate*2];for(int i=0;i<input.Length;i++)input[i]=i%97==0?float.NaN:i%101==0?float.PositiveInfinity:(float)(1.1*Math.Sin(i*.017));
        for(int at=0;at<input.Length;){int n=Math.Min(2*(1+(at/2)%997),input.Length-at);encoder.Feed(input,at,n,bytes=>hash.AppendData(bytes));at+=n;}
        Console.WriteLine($"RESAMPLE-PARITY {sourceRate}/{targetRate}: {Convert.ToHexString(hash.GetHashAndReset())} carry={encoder.PendingSamples}");
    }
}
