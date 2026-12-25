using global::VoiceEngine.Core.Audio;
using System;
using System.IO;
using System.Threading;

namespace VoiceEngine.Core.Realtime;

public static partial class TraceReplay
{
    // Independent labels: ignore, echo-only, double talk, near-only,
    // echo-only within 150 ms after a near-end burst. Never infer from DSP output.
    const byte Echo=1, Double=2, NearOnly=3, Post=4;
    static bool IsStressEcho(byte label)=>label==Echo||label==Post;
    static Input Stress(string name)
    {
        if(name!="bursts"&&name!="weak"&&name!="multipath"&&name!="delay-shift"&&name!="noise"&&name!="nonlinear"&&name!="combined")
            throw new ArgumentException("Unknown stress scenario");
        bool weak=name=="weak"||name=="combined", multi=name=="multipath"||name=="combined",
            shift=name=="delay-shift"||name=="combined", noise=name=="noise"||name=="combined",
            nonlinear=name=="nonlinear"||name=="combined";
        const int n=9*Rate;
        var data=new Input{Mic=new float[n],Reference=new float[n],Near=new float[n],Times=new long[n/Frame],Playback=new bool[n/Frame],HasCsv=true,StressLabels=new byte[n/Frame],StressName=name};
        var near=data.Near!;var labels=data.StressLabels!;
        var farRandom=new Random(817);var noiseRandom=new Random(3245);
        double farLow=0,phase=0;
        for(int i=0;i<6*Rate;i++){
            double t=i/(double)Rate,white=farRandom.NextDouble()*2-1;
            farLow=.75*farLow+.25*white;
            double envelope=.55+.45*Math.Pow(Math.Sin(2*Math.PI*2.1*t),2);
            data.Reference[i]=PcmWaveFile.Encode((float)(.2*envelope*(.6*white+.4*farLow)))/32768f;
        }
        // All cases have identical far excitation, timing and nominal calibration path.
        // The actual acoustic path may differ from the saved single-tap profile.
        float Ref(int index)=>index>=0&&index<n?data.Reference[index]:0;
        double Render(int index){double v=Ref(index);return nonlinear?Math.Max(-.065,Math.Min(.065,v)):v;}
        int lastNearEnd=-1000;
        for(int f=0;f<labels.Length;f++){
            data.Times[f]=(long)f*Frame;data.Playback[f]=f<620;
            bool talking=f>=300&&f<365||f>=380&&f<430||f>=445&&f<500||f>=700&&f<800;
            double echoPower=0;
            for(int j=0;j<Frame;j++){
                int i=f*Frame+j;double t=i/(double)Rate;
                phase+=2*Math.PI*(173+23*Math.Sin(2*Math.PI*1.7*t))/Rate;
                if(talking){
                    double envelope=.65+.35*Math.Sin(2*Math.PI*3.1*t);
                    double amplitude=weak?.012:.08;
                    near[i]=PcmWaveFile.Encode((float)(amplitude*envelope*(Math.Sin(phase)+.35*Math.Sin(2*phase)+.2*Math.Sin(3*phase))))/32768f;
                }
                int lag=shift&&f>=420?2440:1600;
                double echo=.3*Render(i-lag);
                if(multi)echo+=.14*Render(i-lag-720)-.09*Render(i-lag-1440)+.055*Render(i-lag-2880)+.035*Render(i-lag-4800);
                echoPower+=echo*echo;
                double background=noise?.003*(2*noiseRandom.NextDouble()-1):0;
                data.Mic[i]=PcmWaveFile.Encode((float)(near[i]+echo+background))/32768f;
            }
            if(talking){labels[f]=f<600?Double:NearOnly;lastNearEnd=f;}
            else if(f>=100&&echoPower/Frame>1e-8)labels[f]=f-lastNearEnd<=15?Post:Echo;
        }
        return data;
    }

    // Same capture path and scoring delay as the original replay, but known labels
    // rather than a hard-coded near-power floor that excludes quiet voices.
    internal static void ScoreStress(float[] near,float[] output,byte[] labels,int lookahead,TraceReplayResult result)
    {
        int offset=lookahead*Rate/1000;
        if(lookahead<0||near.Length!=output.Length||near.Length!=labels.Length*Frame)throw new ArgumentException("Invalid stress score dimensions");
        int positive=0,hit=0,negative=0,leak=0,leak55=0,leak65=0,post=0,postLeak=0,nearOnly=0,nearHit=0;
        int bursts=0,detected=0,first=-1,firstHit=-1,worst=0;
        double echoOut=0;
        void FinishBurst(){if(first<0)return;bursts++;if(firstHit>=0){detected++;worst=Math.Max(worst,(firstHit-first)*10);}first=firstHit=-1;}
        for(int f=0;f<labels.Length&&f*Frame+Frame+offset<=output.Length;f++){
            byte label=labels[f];if(label!=Double)FinishBurst();if(label==0)continue;
            int at=f*Frame;double n=0,p=0,projection=0;
            for(int j=0;j<Frame;j++){double x=near[at+j],y=output[at+offset+j];n+=x*x;p+=y*y;projection+=x*y;}
            n/=Frame;p/=Frame;projection/=Frame;
            // Positive projection, minimum gain and normalized correlation: a proxy,
            // not ASR accuracy or exact source separation. No -40 dBFS near floor.
            bool retained=n>1e-12&&p>=n*.0125&&projection>=n*.05&&projection>=.3*Math.Sqrt(n*p);
            if(label==Double){positive++;if(first<0)first=f;if(retained){hit++;if(firstHit<0)firstHit=f;}}
            else if(label==NearOnly){nearOnly++;if(retained)nearHit++;}
            else if(IsStressEcho(label)){negative++;echoOut+=p;bool leaked=p>=.00003162277660168379;if(leaked)leak++;if(p>=Math.Pow(10,-5.5))leak55++;if(p>=Math.Pow(10,-6.5))leak65++;if(label==Post){post++;if(leaked)postLeak++;}}
        }
        FinishBurst();
        result.Add("同時発話・評価フレーム",positive,"","F0");result.Add("発話保持（ストレス・相関指標）",positive>0?100.0*hit/positive:(double?)null,"%");
        result.Add("エコー区間・評価フレーム",negative,"","F0");result.Add("エコー区間漏れ（-45 dBFS以上）",negative>0?100.0*leak/negative:(double?)null,"%");
        result.Add("エコー区間漏れ（-55 dBFS以上）",negative>0?100.0*leak55/negative:(double?)null,"%");
        result.Add("エコー区間漏れ（-65 dBFS以上）",negative>0?100.0*leak65/negative:(double?)null,"%");
        result.Add("エコー区間OUT RMS",negative>0?Level(echoOut/negative):(double?)null,"dBFS");
        result.Add("発話直後・評価フレーム",post,"","F0");result.Add("発話直後漏れ（-45 dBFS以上）",post>0?100.0*postLeak/post:(double?)null,"%");
        result.Add("割り込み発話数",bursts,"","F0");result.Add("未検出発話数",bursts-detected,"","F0");
        result.Add("最大冒頭欠落（検出発話のみ）",detected>0?worst:(double?)null,"ms");
        result.Add("近端のみ・評価フレーム",nearOnly,"","F0");result.Add("近端のみ発話保持（ストレス・相関指標）",nearOnly>0?100.0*nearHit/nearOnly:(double?)null,"%");
    }

    // Same path as Stress(), but independent calibration excitation, before any delay shift.
    static AecProfile StressProfile(string scenario,string kind,RealtimeSettings settings,CancellationToken ct)
    {
        int taps=settings.AecTaps,delay=1480;
        if(taps!=1024&&taps!=2048&&taps!=4096)throw new ArgumentException("Experiment taps");
        bool multi=scenario=="multipath"||scenario=="combined",nonlinear=scenario=="combined"||scenario=="nonlinear",noise=scenario=="combined"||scenario=="noise";
        var weights=new float[taps];
        void Tap(int lag,float value){int index=taps-1-(lag-delay);if(index>=0&&index<taps)weights[index]=value;}
        Tap(1600,.3f);
        if(kind=="oracle"){
            if(!multi||nonlinear)throw new ArgumentException("Oracle is only for linear multipath");
            Tap(2320,.14f);Tap(3040,-.09f);Tap(4480,.055f);Tap(6400,.035f);
        }else if(kind=="fitted"){
            int n=6*Rate;var mic=new float[n];var reference=new float[n];var rng=new Random(9713);var background=new Random(1931);double low=0;
            for(int i=0;i<n;i++){
                double w=rng.NextDouble()*2-1;low=.75*low+.25*w;double env=.55+.45*Math.Pow(Math.Sin(2*Math.PI*2.1*i/Rate),2);
                reference[i]=PcmWaveFile.Encode((float)(.2*env*(.6*w+.4*low)))/32768f;
            }
            double Render(int i){double v=i<0?0:reference[i];return nonlinear?Math.Max(-.065,Math.Min(.065,v)):v;}
            for(int i=0;i<n;i++){
                double echo=.3*Render(i-1600);
                if(multi)echo+=.14*Render(i-2320)-.09*Render(i-3040)+.055*Render(i-4480)+.035*Render(i-6400);
                mic[i]=PcmWaveFile.Encode((float)(echo+(noise ? .003*(2*background.NextDouble()-1):0)))/32768f;
            }
            weights=EchoPathEstimator.FitSetupWeights(mic,reference,n,delay,taps,ct);
        }else if(kind!="nominal")throw new ArgumentException("Unknown profile kind");
        return new AecProfile{Taps=taps,MaxDelaySamples=settings.AecMaxDelayMs*24,Delay=delay,PeakLag=1600,Weights=weights,NoisePower=1e-7,VoicePower=.001,SetupVersion=1,SetupVadSensitivity=.5f,SetupLookaheadMs=settings.AecOnsetLookaheadMs};
    }

    // Developer CLI only. Preserve source WAVs and labels for auditing and
    // byte-for-byte input identity checks between separate DSP builds.
    internal static TraceReplayComparison CompareStress(string name,string prefix,RealtimeSettings settings,CancellationToken ct=default,string profileKind="nominal")
    {
        var data=Stress(name);data.Profile=StressProfile(name,profileKind,settings,ct);string b=prefix+"-B.wav",csv=prefix+"-metrics.csv";
        foreach(string suffix in new[]{"-B.wav","-metrics.csv","-mic.wav","-ref.wav","-near.wav","-labels.bin"})
            if(File.Exists(prefix+suffix))throw new IOException("Stress result already exists");
        ct.ThrowIfCancellationRequested();
        WriteWave(prefix+"-mic.wav",data.Mic);WriteWave(prefix+"-ref.wav",data.Reference);WriteWave(prefix+"-near.wav",data.Near!);
        using(var f=new FileStream(prefix+"-labels.bin",FileMode.CreateNew,FileAccess.Write))f.Write(data.StressLabels!,0,data.StressLabels!.Length);
        var result=new TraceReplayComparison(null,Evaluate(data,b,settings,null,ct),csv);ct.ThrowIfCancellationRequested();result.Save();return result;
    }
}
