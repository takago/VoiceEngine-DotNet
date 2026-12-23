using System.Buffers.Binary;
namespace VoiceEngine.KonnyakuTalk;
public static class TtsLevel
{
    public sealed record Result(byte[] Pcm,double BeforeRms,double AfterRms,double Gain,double Peak);
    // Speech-active 20ms windows, target -20 dBFS; never boost by more than 12 dB automatically.
    public static Result Apply(byte[] pcm,int volumePercent,bool normalize)
    {
        if(pcm.Length==0||pcm.Length%2!=0||volumePercent<0||volumePercent>200)throw new FormatException("PCM/volume configuration");
        double sum=0,peak=0;long active=0;
        int samples=pcm.Length/2;
        for(int start=0;start<samples;start+=480){
            int end=Math.Min(samples,start+480);double energy=0;
            for(int i=start;i<end;i++){double v=BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i*2,2))/32768.0;energy+=v*v;peak=Math.Max(peak,Math.Abs(v));}
            if(energy/(end-start)>=0.0001){sum+=energy;active+=end-start;}
        }
        double rms=active==0?0:Math.Sqrt(sum/active);
        double gain=(normalize&&rms>0?Math.Clamp(0.1/rms,0.25,4):1)*volumePercent/100.0;
        if(peak>0)gain=Math.Min(gain,0.98/peak);
        var output=new byte[pcm.Length];
        for(int i=0;i<samples;i++){
            int v=BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i*2,2));
            BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(i*2,2),(short)Math.Clamp(Math.Round(v*gain),short.MinValue,short.MaxValue));
        }
        return new(output,rms,rms*gain,gain,peak*gain);
    }
}
