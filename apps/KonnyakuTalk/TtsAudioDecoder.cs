using System.Buffers.Binary;
using NLayer;

namespace VoiceEngine.KonnyakuTalk;

// The external TTS may ignore response_format; detect the actual payload.
internal static class TtsAudioDecoder
{
    internal sealed record Result(byte[] Pcm,string Format,int SampleRate,int Channels);
    internal static Result Decode(byte[] bytes,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(bytes.Length>=12&&bytes.AsSpan(0,4).SequenceEqual("RIFF"u8)&&bytes.AsSpan(8,4).SequenceEqual("WAVE"u8))
            return new(TranslationProtocol.WavToPcm24(bytes),"WAV (PCM16)",0,0);
        bool mp3=bytes.Length>=4&&(bytes.AsSpan(0,3).SequenceEqual("ID3"u8)||(bytes[0]==0xff&&(bytes[1]&0xe0)==0xe0));
        if(!mp3)throw new FormatException("MP3またはRIFF WAVではありません．");
        using var stream=new MemoryStream(bytes,false);
        using var decoder=new MpegFile(stream);
        int rate=decoder.SampleRate, channels=decoder.Channels;
        if(rate<8000||rate>96000||channels<1||channels>2)throw new FormatException("MP3のサンプルレートまたはチャンネル数が不正です．");
        var block=new float[4096*channels];var mono=new List<float>();int n;
        while((n=decoder.ReadSamples(block,0,block.Length))>0){
            ct.ThrowIfCancellationRequested();
            if(n%channels!=0||mono.Count+n/channels>rate*120)throw new FormatException("MP3のフレームまたは再生時間が不正です（最大120秒）．");
            for(int i=0;i<n;i+=channels){float sample=channels==2?(block[i]+block[i+1])*0.5f:block[i];mono.Add(float.IsFinite(sample)?Math.Clamp(sample,-1f,1f):0);}
        }
        if(mono.Count==0)throw new FormatException("MP3の音声データが空です．");
        int count=(int)Math.Ceiling(mono.Count*24000.0/rate);var pcm=new byte[count*2];
        for(int i=0;i<count;i++){
            if((i&4095)==0)ct.ThrowIfCancellationRequested();
            double x=i*(double)rate/24000;int a=Math.Min((int)x,mono.Count-1),b=Math.Min(a+1,mono.Count-1);
            double v=mono[a]+(mono[b]-mono[a])*(x-a);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i*2,2),(short)Math.Clamp(Math.Round(v*32768),short.MinValue,short.MaxValue));
        }
        return new(pcm,"MP3",rate,channels);
    }
}
