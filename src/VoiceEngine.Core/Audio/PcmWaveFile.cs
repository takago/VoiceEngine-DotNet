using System;
using System.IO;
using System.Text;

namespace VoiceEngine.Core.Audio;

internal static class PcmWaveFile
{
    public static short Encode(float value)=>(short)Math.Round(Math.Max(-1,Math.Min(32767f/32768,value))*32768);
    internal static void WriteHeader(BinaryWriter w,int rate,int count)
    {
        w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+count*2);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);
        w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));w.Write(count*2);
    }
    public static void Write(string path,int rate,int count,Func<int,short> sample)
    {
        using var w=new BinaryWriter(File.Create(path));
        WriteHeader(w,rate,count);
        for(int i=0;i<count;i++)w.Write(sample(i));
    }
    public static void Write(string path,int rate,float[] samples,int start,int count)=>Write(path,rate,count,i=>Encode(samples[start+i]));
}
