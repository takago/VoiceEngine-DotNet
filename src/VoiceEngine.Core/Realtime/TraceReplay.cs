using global::VoiceEngine.Core.Audio;
using System;
using System.IO;
using System.Globalization;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace VoiceEngine.Core.Realtime;

/// <summary>Reprocess 24 kHz mono PCM16 traces without a network or device. Initial DSP history is not preserved by v0.1 traces.</summary>
public static partial class TraceReplay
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
    const int Rate=AcousticEchoCanceller.SampleRate, Frame=AcousticEchoCanceller.FrameSamples;
    sealed class Input
    {
        public float[] Mic=Array.Empty<float>(), Reference=Array.Empty<float>();
        public float[]? Recorded, Near;
        public long[] Times=Array.Empty<long>();
        public bool[] Playback=Array.Empty<bool>();
        public AecProfile? Profile;
        public HashSet<long> Resets=new();
        public int UnmatchedResets, OtherEvents;
        public bool HasCsv;
        public byte[]? StressLabels;
        public string? StressName;
    }
    static Input Load(string stem)
    {
        var data=new Input{Mic=ReadTraceWave(stem+"-mic.wav"),Reference=ReadTraceWave(stem+"-ref.wav")};
        int n=data.Mic.Length;
        if(n!=data.Reference.Length||n%Frame!=0)throw new FormatException("Trace channels are not frame-aligned");
        string profilePath=stem+"-profile.json";
        data.Profile=AudioProfileStore.Read(profilePath);
        if(File.Exists(profilePath)&&data.Profile==null)throw new FormatException("Invalid trace profile");
        if(File.Exists(stem+"-out.wav")){
            data.Recorded=ReadTraceWave(stem+"-out.wav");
            if(data.Recorded.Length!=n)throw new FormatException("Recorded OUT length mismatch");
        }
        int frames=n/Frame;data.Times=new long[frames];data.Playback=new bool[frames];
        string csv=stem+"-frames.csv";data.HasCsv=File.Exists(csv);
        if(data.HasCsv){
            if(new FileInfo(csv).Length>8*1024*1024)throw new FormatException("Trace CSV too large");
            var lines=File.ReadAllLines(csv);
            if(lines.Length!=frames+1||!lines[0].StartsWith("timestamp_samples,playback_active",StringComparison.Ordinal))throw new FormatException("Trace CSV header/frame count mismatch");
            for(int i=0;i<frames;i++){
                var f=lines[i+1].Split(',');
                if(f.Length<2||!long.TryParse(f[0],NumberStyles.Integer,CultureInfo.InvariantCulture,out data.Times[i])||!bool.TryParse(f[1],out data.Playback[i])||data.Times[i]<0||data.Times[i]>long.MaxValue-Rate*2||i>0&&data.Times[i]<=data.Times[i-1])throw new FormatException("Invalid trace CSV timestamp/playback");
            }
        }else{
            // Legacy traces without timing: contiguous samples and an explicitly approximate playback tail.
            int tail=0;
            for(int i=0;i<frames;i++){
                data.Times[i]=(long)i*Frame;
                bool active=false;for(int j=0;j<Frame;j++)if(Math.Abs(data.Reference[i*Frame+j])>.001f){active=true;break;}
                tail=active?30:Math.Max(0,tail-1);data.Playback[i]=tail>0;
            }
        }
        string events=stem+"-events.jsonl";
        if(File.Exists(events)){
            if(new FileInfo(events).Length>16*1024*1024)throw new FormatException("Trace events too large");
            foreach(string line in File.ReadLines(events)){
                using var doc=JsonDocument.Parse(line);var root=doc.RootElement;
                if(root.GetProperty("name").GetString()!="capture_reset"){data.OtherEvents++;continue;}
                long t=root.GetProperty("timestamp_samples").GetInt64();
                if(data.HasCsv&&Array.BinarySearch(data.Times,t)>=0)data.Resets.Add(t);else data.UnmatchedResets++;
            }
        }
        return data;
    }
    // Fixed, reproducible, independent of the calibration search. Ideal linear echo path,
    // two near bursts, plus one second of zero padding to drain the maximum lookahead.
    static Input Synthetic()
    {
        const int n=9*Rate, lag=1600;
        var data=new Input{Mic=new float[n],Reference=new float[n],Near=new float[n],Times=new long[n/Frame],Playback=new bool[n/Frame],HasCsv=true};
        var rng=new Random(817);
        for(int i=0;i<n;i++){
            double t=i/(double)Rate;
            if(t<6)data.Reference[i]=(float)((rng.NextDouble()*2-1)*.2);
            if(t>=3&&t<5||t>=7&&t<8){
                double envelope=.65+.35*Math.Sin(2*Math.PI*3.1*t);
                data.Near[i]=(float)(.08*envelope*(Math.Sin(2*Math.PI*173*t)+.35*Math.Sin(2*Math.PI*346*t)+.2*Math.Sin(2*Math.PI*519*t)));
            }
            data.Mic[i]=PcmWaveFile.Encode(data.Near[i]+(i>=lag?.3f*data.Reference[i-lag]:0))/32768f;
        }
        for(int i=0;i<data.Times.Length;i++){data.Times[i]=(long)i*Frame;data.Playback[i]=i<620;}
        return data;
    }
    static void WriteWave(string path,float[] samples)
    {
        using var w=new BinaryWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write));
        PcmWaveFile.WriteHeader(w,Rate,samples.Length);foreach(float v in samples)w.Write(PcmWaveFile.Encode(v));
    }
    static double Level(double power)=>10*Math.Log10(Math.Max(1e-12,power));
    static TraceReplayResult Evaluate(Input data,string path,RealtimeSettings settings,AudioMonitor? monitor,CancellationToken ct)
    {
        if(File.Exists(path))throw new IOException("Output already exists");
        if(!AudioProcessingDefaults.ValidTaps(settings.AecTaps)||!AudioProcessingDefaults.ValidDelay(settings.AecMaxDelayMs))throw new FormatException("Invalid replay AEC dimensions");
        var processor=new RealtimeAudioProcessor(RealtimeAudioMode.AecFullDuplex,settings.AecTaps,settings.AecMaxDelayMs,settings.AecHoldAdaptationOnDoubleTalk,settings.AecOnsetLookaheadMs,settings.AecNearEndVadEnabled,settings.AecNearEndVadSensitivity){Monitor=monitor};
        var profile=data.Profile;
        if(data.Near!=null&&profile==null){
            if(settings.AecMaxDelayMs*24<1600)throw new InvalidOperationException("Synthetic path requires maximum delay >= 67 ms");
            var weights=new float[settings.AecTaps];weights[weights.Length-1-120]=.3f;
            profile=new AecProfile{Taps=weights.Length,MaxDelaySamples=settings.AecMaxDelayMs*24,Delay=1480,PeakLag=1600,Weights=weights,NoisePower=1e-7,VoicePower=.001,SetupVersion=1,SetupVadSensitivity=.5f,SetupLookaheadMs=settings.AecOnsetLookaheadMs};
        }
        if(profile!=null&&!processor.LoadEvaluationProfile(profile))throw new InvalidOperationException("Trace profile incompatible with taps or maximum delay; use matching configuration");
        processor.RequestLiveTuning(new AudioLiveTuning(settings.AecNearEndVadSensitivity,settings.AecNearEndVadEnabled,settings.AecHoldAdaptationOnDoubleTalk,false));
        if(profile!=null)processor.RequestReplayLookahead(settings.AecOnsetLookaheadMs);
        var output=new float[data.Mic.Length];var render=new float[Frame];var pcm=new byte[Frame*2];
        double inputPower=0,outputPower=0,error=0,echoIn=0,echoOut=0;
        int changed=0,validEcho=0,gaps=0,allowed=0;long last=long.MinValue;
        for(int f=0;f<data.Times.Length;f++){
            ct.ThrowIfCancellationRequested();int at=f*Frame;long time=data.Times[f];
            bool gap=last!=long.MinValue&&time!=last+Frame;if(gap)gaps++;
            Array.Copy(data.Reference,at,render,0,Frame);double framePower=0;
            for(int j=0;j<Frame;j++){short v=PcmWaveFile.Encode(data.Mic[at+j]);pcm[2*j]=(byte)v;pcm[2*j+1]=(byte)(v>>8);double x=v/32768.0;framePower+=x*x;}
            inputPower+=framePower;
            processor.WriteRender(render,Frame,time,last==long.MinValue||gap);processor.BeginCapture(time);
            if(data.Resets.Contains(time))processor.RequestCaptureReset();
            processor.ProcessCapture(pcm,data.Playback[f]);last=time;
            if(processor.LastSendAllowed)allowed++;
            // Only synthetic labels define an actual echo-only interval. Real recordings use DSP-estimated valid frames.
            bool echoOnly=data.StressLabels!=null?IsStressEcho(data.StressLabels[f]):data.Near!=null?(at>=Rate&&at<3*Rate||at>=5*Rate+Rate/5&&at<6*Rate):processor.Diagnostics.ErleValid;
            if(echoOnly){validEcho++;echoIn+=framePower;echoOut+=processor.LastAecOutputPower*Frame;}
            for(int j=0;j<Frame;j++){
                int i=at+j;float v=unchecked((short)(pcm[j*2]|pcm[j*2+1]<<8))/32768f;output[i]=v;outputPower+=(double)v*v;
                if(data.Recorded!=null){double d=v-data.Recorded[i];if(d!=0)changed++;error+=d*d;}
            }
        }
        int look=processor.CaptureLookaheadMs;
        var result=new TraceReplayResult(path,data.Near!=null,profile!=null,data.HasCsv,data.Resets.Count,data.UnmatchedResets,data.OtherEvents,gaps,data.StressName);
        result.Add("設定 VAD感度",settings.AecNearEndVadSensitivity,"","F2");result.Add("設定 VAD有効",settings.AecNearEndVadEnabled?1:0,"","F0");result.Add("設定 DTD係数停止",settings.AecHoldAdaptationOnDoubleTalk?1:0,"","F0");
        result.Add("設定 taps",settings.AecTaps,"","F0");result.Add("設定 最大遅延",settings.AecMaxDelayMs,"ms","F0");result.Add("設定 先読み",settings.AecOnsetLookaheadMs,"ms","F0");result.Add("実効先読み",look,"ms","F0");result.Add("入力時間（PCM）",output.Length/(double)Rate,"s","F2");
        result.Add("MIC RMS",Level(inputPower/output.Length),"dBFS");result.Add("OUT RMS",Level(outputPower/output.Length),"dBFS");
        result.Add("ローカル送信許可",100.0*allowed/data.Times.Length,"%");result.Add("ERLE評価フレーム",validEcho,"","F0");
        result.Add(data.Near!=null?"ERLE（合成・pre-send）":"ERLE（DSP推定・pre-send）",validEcho>0&&echoIn>0?Level(echoIn/(validEcho*Frame))-Level(echoOut/(validEcho*Frame)):(double?)null,"dB");
        result.Add("録音OUTとの差分RMS",data.Recorded!=null?Math.Sqrt(error/output.Length):(double?)null,"","G6");
        result.Add("録音OUTと不一致",data.Recorded!=null?100.0*changed/output.Length:(double?)null,"%");
        if(data.StressLabels!=null)ScoreStress(data.Near!,output,data.StressLabels,look,result);
        else if(data.Near!=null)ScoreSynthetic(data.Near,output,look,result);
        ct.ThrowIfCancellationRequested();WriteWave(path,output);return result;
    }
    // Delay-compensated, known-source proxy. Projection is not source separation or ASR accuracy.
    internal static void ScoreSynthetic(float[] near,float[] output,int lookahead,TraceReplayResult result)
    {
        int offset=lookahead*24,positive=0,hit=0,negative=0,leak=0,first=-1,firstHit=-1,nearOnly=0,nearHit=0;
        for(int at=Rate;at+Frame+offset<=output.Length&&at<8*Rate;at+=Frame){
            double n=0,p=0,projection=0;
            for(int j=0;j<Frame;j++){double x=near[at+j],y=output[at+offset+j];n+=x*x;p+=y*y;projection+=x*y;}
            n/=Frame;p/=Frame;projection/=Frame;
            if(at>=3*Rate&&at<5*Rate&&n>=.0001){positive++;if(first<0)first=at;if(p>=n*.0125&&projection>=n*.05){hit++;if(firstHit<0)firstHit=at;}}
            else if(at<3*Rate||at>=5*Rate+Rate/5&&at<6*Rate){negative++;if(p>=0.00003162277660168379)leak++;}
            else if(at>=7*Rate&&n>=.0001){nearOnly++;if(p>=n*.0125&&projection>=n*.05)nearHit++;}
        }
        result.Add("同時発話・評価フレーム",positive,"","F0");result.Add("発話保持（合成・相関指標）",positive>0?100.0*hit/positive:(double?)null,"%");
        result.Add("エコーのみ・評価フレーム",negative,"","F0");result.Add("エコー漏れ（合成・-45 dBFS以上）",negative>0?100.0*leak/negative:(double?)null,"%");
        result.Add("冒頭欠落（合成・未検出は—）",firstHit>=0&&first>=0?(firstHit-first)/24.0:(double?)null,"ms");
        result.Add("近端のみ・評価フレーム",nearOnly,"","F0");result.Add("近端のみ発話保持（合成・相関指標）",nearOnly>0?100.0*nearHit/nearOnly:(double?)null,"%");
    }
    public static string Run(string stem,string outputPath,RealtimeSettings settings,AudioMonitor? monitor=null,CancellationToken cancellationToken=default)
        {var r=RunDetailed(stem,outputPath,settings,monitor,cancellationToken);return r.Summary+"\n"+string.Join(" | ",r.Metrics.Select(m=>m.Name+" "+m.Display));}
    public static TraceReplayResult RunDetailed(string stem,string outputPath,RealtimeSettings settings,AudioMonitor? monitor=null,CancellationToken cancellationToken=default)
        =>Evaluate(Load(stem),outputPath,settings,monitor,cancellationToken);
    // Load once so A and B see the identical PCM, timestamps, events and profile.
    public static TraceReplayComparison Compare(string? stem,string prefix,RealtimeSettings current,RealtimeSettings? baseline=null,AudioMonitor? monitor=null,CancellationToken cancellationToken=default)
    {
        var data=stem==null?Synthetic():Load(stem);
        string a=prefix+"-A.wav",b=prefix+"-B.wav",csv=prefix+"-metrics.csv";
        if(File.Exists(a)||File.Exists(b)||File.Exists(csv))throw new IOException("Replay result already exists");
        var before=baseline==null?null:Evaluate(data,a,baseline,null,cancellationToken);
        var after=Evaluate(data,b,current,monitor,cancellationToken);
        var result=new TraceReplayComparison(before,after,csv);cancellationToken.ThrowIfCancellationRequested();result.Save();return result;
    }
}
