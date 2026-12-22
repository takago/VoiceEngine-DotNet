using System;
using System.IO;
using System.Globalization;
using System.Threading;

namespace MotionAI.DotNet.UChat;

/// <summary>Reprocess 24 kHz mono PCM16 traces without a network or device. Initial DSP history is not preserved by v0.1 traces.</summary>
public static class TraceReplay
{
    public static float[] ReadTraceWave(string path)
    {
        using var file=File.OpenRead(path); using var r=new BinaryReader(file);
        if(file.Length<44||file.Length>8*1024*1024||new string(r.ReadChars(4))!="RIFF")throw new FormatException("Invalid RIFF WAV");
        r.ReadUInt32(); if(new string(r.ReadChars(4))!="WAVE")throw new FormatException("Invalid WAV");
        int format=0,channels=0,rate=0,bits=0; long offset=-1; int length=0;
        while(file.Position+8<=file.Length){string tag=new string(r.ReadChars(4));uint size=r.ReadUInt32();long end=file.Position+size;if(end>file.Length)throw new FormatException("Truncated WAV");
            if(tag=="fmt "&&size>=16){format=r.ReadUInt16();channels=r.ReadUInt16();rate=r.ReadInt32();r.ReadUInt32();r.ReadUInt16();bits=r.ReadUInt16();}
            if(tag=="data"){offset=file.Position;length=checked((int)size);} file.Position=Math.Min(file.Length,end+(size&1));}
        if(format!=1||channels!=1||rate!=24000||bits!=16||offset<0||length%2!=0||length==0||length>24000*2*61)throw new FormatException("24 kHz mono PCM16 trace required (maximum 61 seconds)");
        file.Position=offset;var samples=new float[length/2];for(int i=0;i<samples.Length;i++)samples[i]=r.ReadInt16()/32768f;return samples;
    }
    public static string Run(string stem,string outputPath,UChatSettings settings,AudioMonitor? monitor=null,CancellationToken cancellationToken=default)
    {
        if(File.Exists(outputPath))throw new IOException("Output already exists");
        var mic=ReadTraceWave(stem+"-mic.wav");var reference=ReadTraceWave(stem+"-ref.wav");
        if(mic.Length!=reference.Length||mic.Length%240!=0)throw new FormatException("Trace channels are not frame-aligned");
        var profile=AudioProfileStore.Read(stem+"-profile.json");
        var processor=new UChatAudioProcessor(UChatAudioMode.AecFullDuplex,settings.AecTaps,settings.AecMaxDelayMs,settings.AecHoldAdaptationOnDoubleTalk,settings.AecOnsetLookaheadMs,settings.AecNearEndVadEnabled,settings.AecNearEndVadSensitivity){Monitor=monitor};
        if(profile!=null&&!processor.LoadEvaluationProfile(profile))throw new InvalidOperationException("Trace profile incompatible with taps or maximum delay; use matching configuration");
        processor.RequestLiveTuning(new AudioLiveTuning(settings.AecNearEndVadSensitivity,settings.AecNearEndVadEnabled,settings.AecHoldAdaptationOnDoubleTalk,false));
        if(profile!=null)processor.RequestReplayLookahead(settings.AecOnsetLookaheadMs);
        string csv=stem+"-frames.csv";string[]? lines=File.Exists(csv)?File.ReadAllLines(csv):null;
        if(lines!=null&&lines.Length!=mic.Length/240+1)throw new FormatException("Trace CSV frame count mismatch");
        var output=new float[mic.Length];var render=new float[240];var pcm=new byte[480];double p1=0,p2=0;long last=long.MinValue;
        for(int i=0;i<mic.Length;i+=240){cancellationToken.ThrowIfCancellationRequested();long timestamp=i;bool playback=false;
            if(lines!=null){var f=lines[1+i/240].Split(',');if(f.Length<2||!long.TryParse(f[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out timestamp)||!bool.TryParse(f[1],out playback))throw new FormatException("Invalid trace CSV");}
            if(last!=long.MinValue&&timestamp<=last)throw new FormatException("Non-monotonic trace timestamps");
            Array.Copy(reference,i,render,0,240);for(int k=0;k<240;k++){short v=PcmWaveFile.Encode(mic[i+k]);pcm[2*k]=(byte)v;pcm[2*k+1]=(byte)(v>>8);p1+=mic[i+k]*mic[i+k];}
            processor.WriteRender(render,240,timestamp,last==long.MinValue||timestamp!=last+240);processor.BeginCapture(timestamp);processor.ProcessCapture(pcm,playback);last=timestamp;
            for(int k=0;k<240;k++){float v=unchecked((short)(pcm[k*2]|pcm[k*2+1]<<8))/32768f;output[i+k]=v;p2+=v*v;}
        }
        // CreateNew prevents accidental replacement of the original diagnostic recording.
        using(var w=new BinaryWriter(new FileStream(outputPath,FileMode.CreateNew,FileAccess.Write))){PcmWaveFile.WriteHeader(w,24000,output.Length);foreach(float v in output)w.Write(PcmWaveFile.Encode(v));}
        double Db(double p)=>10*Math.Log10(Math.Max(1e-12,p/mic.Length));
        return $"{mic.Length/24000.0:F2} 秒 | MIC {Db(p1):F1} dBFS | OUT {Db(p2):F1} dBFS\n"+(profile==null?"保存プロファイルなし．":"保存プロファイル使用．")+"開始前のDSP状態なし・近似再現（RMS差はERLEではありません）．\n"+outputPath;
    }
}
