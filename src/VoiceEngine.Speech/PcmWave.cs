using System.Buffers.Binary;

namespace VoiceEngine.Speech;

/// <summary>PCM16 WAV encoding and decoding to 24 kHz mono PCM16.</summary>
public static class PcmWave
{
    public static byte[] PcmToWav(byte[] pcm,int rate)
    {
        if(pcm.Length==0||pcm.Length%2!=0||rate<8000||rate>96000)throw new FormatException("Expected mono PCM16");
        using var ms=new MemoryStream();using var w=new BinaryWriter(ms);
        void Tag(string value)=>w.Write(System.Text.Encoding.ASCII.GetBytes(value));
        Tag("RIFF");w.Write(36+pcm.Length);Tag("WAVE");Tag("fmt ");w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);Tag("data");w.Write(pcm.Length);w.Write(pcm);w.Flush();return ms.ToArray();
    }
    public static byte[] WavToPcm24(byte[] wav)
    {
        // RIFF PCM16 (mono/stereo), resampled to VoiceEngine's 24 kHz mono FIFO.
        bool Tag(int offset,string s)=>offset>=0&&offset+4<=wav.Length&&System.Text.Encoding.ASCII.GetString(wav,offset,4)==s;
        if(wav.Length<44||!Tag(0,"RIFF")||!Tag(8,"WAVE"))throw new FormatException("Expected RIFF WAV");
        int rate=0,ch=0,bits=0,format=0,align=0,dataOffset=0,dataSize=0;
        for(int p=12;p+8<=wav.Length;){uint len=BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(p+4,4));if(len>(uint)(wav.Length-p-8))throw new FormatException("Truncated WAV");int size=(int)len;int start=p+8;
            if(Tag(p,"fmt ")&&size>=16){format=BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(start,2));ch=BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(start+2,2));rate=BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(start+4,4));align=BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(start+12,2));bits=BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(start+14,2));}
            if(Tag(p,"data")&&dataOffset==0){dataOffset=start;dataSize=size;}p=start+size+(size&1);}
        if(format!=1||bits!=16||ch<1||ch>2||rate<8000||rate>96000||align!=ch*2||dataOffset==0||dataSize%align!=0)throw new FormatException("Expected PCM16 WAV mono/stereo");
        int frames=dataSize/align;if(frames==0||frames>(long)rate*120)throw new FormatException("WAV duration");int output=(int)Math.Ceiling(frames*24000.0/rate);var pcm=new byte[output*2];
        double Sample(int i){int p=dataOffset+i*align;int s=BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(p,2));if(ch==2)s+=BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(p+2,2));return s/(double)ch;}
        for(int i=0;i<output;i++){double x=i*(double)rate/24000;int a=Math.Min((int)x,frames-1),b=Math.Min(a+1,frames-1);double v=Sample(a)+(Sample(b)-Sample(a))*(x-a);BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i*2,2),(short)Math.Clamp(Math.Round(v),short.MinValue,short.MaxValue));}return pcm;
    }
}
