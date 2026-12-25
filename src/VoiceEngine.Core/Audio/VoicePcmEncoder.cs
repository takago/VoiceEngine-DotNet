using System;
using System.IO;

namespace VoiceEngine.Core.Audio;

// Streaming weighted box resampling, independent of capture device.
public sealed class VoicePcmEncoder
{
    // Legacy voice-to-motion API constants and WAV format remain unchanged.
    public const int Rate=16000, FrameSamples=512, FrameBytes=1024;
    readonly int channels,targetRate,frameBytes;
    public int PendingSamples=>offset/2;
    int offset;WeightedSampleAccumulator resampler;byte[] frame;
    public VoicePcmEncoder(int sourceRate,int channels):this(sourceRate,channels,Rate){}
    public VoicePcmEncoder(int sourceRate,int channels,int targetRate)
    {
        if(sourceRate<8000||sourceRate>192000||channels<1||channels>32||(targetRate!=16000&&targetRate!=24000))throw new ArgumentException("Unsupported microphone format");
        resampler=new WeightedSampleAccumulator(sourceRate);this.channels=channels;this.targetRate=targetRate;frameBytes=targetRate==Rate?FrameBytes:960;frame=new byte[frameBytes];
    }
    public void Feed(float[] data,Action<byte[]> emit)=>Feed(data,0,data?.Length??0,emit);
    public void Feed(float[] data,int start,int count,Action<byte[]> emit)
    {
        if(data==null||start<0||count<0||start>data.Length-count||start%channels!=0||count%channels!=0)throw new ArgumentException("Incomplete interleaved samples");
        for(int i=start;i<start+count;i+=channels){double mono=0;for(int ch=0;ch<channels;ch++){float v=data[i+ch];if(!float.IsNaN(v)&&!float.IsInfinity(v))mono+=Math.Max(-1,Math.Min(1,v));}mono/=channels;
            int remaining=targetRate;while(remaining>0){if(resampler.Consume(mono,ref remaining,out double average)){double v=Math.Max(-1,Math.Min(1,average));short pcm=(short)Math.Round(v*(v<0?32768:32767));frame[offset++]=(byte)(pcm&255);frame[offset++]=(byte)((pcm>>8)&255);if(offset==frameBytes){var complete=frame;frame=new byte[frameBytes];offset=0;emit(complete);}}}}
    }
    public static byte[] Wav(byte[] pcm)
    {
        if(pcm==null||pcm.Length%2!=0||pcm.Length>Rate*2*30)throw new ArgumentException("Invalid PCM length");
        using(var stream=new MemoryStream())using(var w=new BinaryWriter(stream)){PcmWaveFile.WriteHeader(w,Rate,pcm.Length/2);w.Write(pcm);return stream.ToArray();}
    }
}
