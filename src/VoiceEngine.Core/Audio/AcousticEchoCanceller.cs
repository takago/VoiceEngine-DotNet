using System;
using System.Diagnostics;
using System.Numerics;

namespace VoiceEngine.Core.Audio;

/// <summary>Metrics for the most recent 10 ms capture frame. ERLE is only meaningful during far-end single talk.</summary>
public readonly struct AecDiagnostics
{
    public readonly long Frames;
    public readonly bool DelayLocked, FarEndActive, DoubleTalk, ErleValid;
    public readonly double DelayMs, ProcessingMs, MeanProcessingMs, PeakProcessingMs, ErleDb, LinearErleDb;
    internal AecDiagnostics(long frames, bool locked, bool far, bool doubleTalk, bool valid,
        double delay, double elapsed, double mean, double peak, double erle, double linear)
    {
        Frames=frames; DelayLocked=locked; FarEndActive=far; DoubleTalk=doubleTalk; ErleValid=valid;
        DelayMs=delay; ProcessingMs=elapsed; MeanProcessingMs=mean; PeakProcessingMs=peak; ErleDb=erle; LinearErleDb=linear;
    }
}

/// <summary>
/// Mono 24 kHz time-domain NLMS, with a bounded normalized cross-correlation delay search,
/// double-talk adaptation hold and conservative broadband residual suppression.
/// Single capture-thread ownership; no allocation in Process. ReferenceHistory is oldest first,
/// ending at the time of the last microphone sample (before acoustic delay compensation).
/// </summary>
public sealed class AecProfile
{
    public int Version {get;set;}=1;
    public int Taps {get;set;}
    public int MaxDelaySamples {get;set;}
    public int Delay {get;set;}
    public int PeakLag {get;set;}
    public double NoisePower {get;set;}
    public double VoicePower {get;set;}
    public float[] Weights {get;set;}=Array.Empty<float>();
    public int SetupVersion {get;set;}
    public float SetupVadSensitivity {get;set;}=AudioProcessingDefaults.ApplicationVadSensitivity;
    public int SetupLookaheadMs {get;set;}=AudioProcessingDefaults.ApplicationLookaheadMs;
    public string? SetupReport {get;set;}
}

public sealed partial class AcousticEchoCanceller
{
    public const int SampleRate=24000, FrameSamples=240, DefaultTaps=1024, DefaultMaxDelayMs=300;
    const float MinPower=1e-7f, Epsilon=1e-5f;
    const int SearchFrames=10, SearchSamples=SearchFrames*FrameSamples;
    const float MicFloor=1e-10f;
    readonly float[] searchMic=new float[SearchSamples], searchReference;
    int searchCount, farRun, nearRun;
    readonly NearEndVoiceDetector nearVad=new NearEndVoiceDetector();
    // Saved setup coefficients are the trusted model. Runtime may align the
    // model, but must not learn near speech or destroy it on a timing jump.
    public bool SetupProfileProtected {get;private set;}
    int setupAnchorDelay,setupAnchorPeak;
    readonly float[] setupTemplate=new float[SearchSamples/4];
    internal void SeedSetupDelay(int lag){if(lag<0||lag>maxDelay)throw new ArgumentOutOfRangeException(nameof(lag));Reset();peakLag=lag;delay=Math.Max(0,lag-preRoll);locked=true;}
    public bool NearEndVadEnabled {get;set;}=true;
    public float NearEndVadSensitivity {get;set;}=AudioProcessingDefaults.DirectVadSensitivity;
    public float LastVadConfidence {get;private set;}
    public float LastVadBandRatio=>nearVad.BandRatio;
    public float LastVadPeriodicity=>nearVad.Periodicity;
    public float LastVadResidualFloor=>nearVad.ResidualFloor;
    public bool LastVadCandidate {get;private set;}
    public bool HoldAdaptationOnDoubleTalk {get;set;}=true;
    public float LastCoherence {get;private set;}
    public float LastDirectCorrelation {get;private set;}
    public float LastSuppressionGain {get;private set;}=1;
    public double LastPredictedPower {get;private set;}
    public bool LastEchoDominant {get;private set;}
    public bool LastNearEvidence {get;private set;}
    public bool LastNearCandidate {get;private set;}
    // Copy the linear residual, never raw microphone, for bounded onset recovery.
    internal void CopyLinearResidual(float[] destination){Array.Copy(residual,destination,FrameSamples);}
    public float LastCorrelation {get;private set;}
    public double LastMicPower {get;private set;}
    public double LastReferencePower {get;private set;}
    float MicThreshold=>Math.Max(MicFloor,noisePower*1.2f);
    readonly float[] weights, residual=new float[FrameSamples];
    readonly int maxDelay, taps, preRoll;
    readonly int[] candidates=new int[8];
    readonly float[] scores=new float[8];
    int delay, peakLag, pendingLag=-1, confirmations, hold, learnedFrames;
    long frames;
    bool locked, recheck;
    float gain=1;
    double meanMs, peakMs, smoothErle, smoothLinear;
    bool haveErle;
    float noisePower,voicePower;
    public void SetVoicePower(double power)=>voicePower=(float)(double.IsNaN(power)||double.IsInfinity(power)?0:Math.Max(0,Math.Min(1,power)));
    public void SetNoisePower(double power)=>noisePower=(float)(double.IsNaN(power)||double.IsInfinity(power)?0:Math.Max(0,Math.Min(.01,power)));
    public int Taps=>taps;
    public int MaxDelaySamples=>maxDelay;
    public int ReferenceHistorySamples=>maxDelay+taps+FrameSamples-1;
    public AecDiagnostics Diagnostics {get;private set;}

    public AcousticEchoCanceller(int taps=DefaultTaps,int maxDelayMs=DefaultMaxDelayMs)
    {
        if(!AudioProcessingDefaults.ValidTaps(taps))throw new ArgumentOutOfRangeException(nameof(taps));
        if(!AudioProcessingDefaults.ValidDelay(maxDelayMs))throw new ArgumentOutOfRangeException(nameof(maxDelayMs));
        this.taps=taps; maxDelay=maxDelayMs*SampleRate/1000; preRoll=Math.Min(120,taps/4);
        weights=new float[taps];searchReference=new float[ReferenceHistorySamples+SearchSamples-FrameSamples];
    }
    public void Reset()
    {
        SetupProfileProtected=false;setupAnchorDelay=setupAnchorPeak=0;
        nearVad.Reset(true);LastVadConfidence=0;LastVadCandidate=false;
        Array.Clear(weights,0,weights.Length); delay=peakLag=confirmations=hold=learnedFrames=0;
        pendingLag=-1; searchCount=farRun=nearRun=0;LastCorrelation=LastCoherence=LastDirectCorrelation=0;LastSuppressionGain=1;LastPredictedPower=0;LastEchoDominant=LastNearEvidence=LastNearCandidate=false;LastMicPower=LastReferencePower=0; noisePower=voicePower=0; locked=haveErle=recheck=false; gain=1; frames=0; meanMs=peakMs=smoothErle=smoothLinear=0; Diagnostics=default;
    }
    public AecProfile ExportProfile()=>new AecProfile{Taps=taps,MaxDelaySamples=maxDelay,Delay=delay,PeakLag=peakLag,Weights=(float[])weights.Clone(),NoisePower=noisePower,VoicePower=voicePower};
    public bool TryLoadProfile(AecProfile p)
    {
        if(p.Version!=1||p.Taps!=taps||p.MaxDelaySamples!=maxDelay||p.Delay<0||p.Delay>maxDelay||p.PeakLag<p.Delay||p.PeakLag>maxDelay||p.PeakLag-p.Delay>=taps||p.Weights==null||p.Weights.Length!=taps)return false;
        double norm=0;foreach(float v in p.Weights){if(float.IsNaN(v)||float.IsInfinity(v)||Math.Abs(v)>4)return false;norm+=v*v;}if(norm<1e-10||norm>16)return false;
        Reset();SetNoisePower(p.NoisePower);Array.Copy(p.Weights,weights,taps);delay=p.Delay;peakLag=p.PeakLag;SetupProfileProtected=p.SetupVersion==1;setupAnchorDelay=delay;setupAnchorPeak=peakLag;locked=true;learnedFrames=20;SetVoicePower(p.VoicePower);Diagnostics=new AecDiagnostics(0,true,false,false,false,peakLag*1000.0/SampleRate,0,0,0,0,0);return true;
    }
    public void RecheckTiming(){nearVad.Reset();LastVadConfidence=0;LastVadCandidate=false;searchCount=farRun=nearRun=0;pendingLag=-1;confirmations=hold=0;gain=1;haveErle=false;recheck=true;}
    static float Dot(float[] a,int offset,float[] b,int count)
    {
        int i=0;float sum=0;
        if(Vector.IsHardwareAccelerated){int width=Vector<float>.Count;Vector<float> acc=Vector<float>.Zero;
            for(;i<=count-width;i+=width)acc+=new Vector<float>(a,offset+i)*new Vector<float>(b,i);
            sum=Vector.Dot(acc,new Vector<float>(1f));}
        for(;i<count;i++)sum+=a[offset+i]*b[i];return sum;
    }
    void Adapt(float[] x,int start,float step)
    {
        int i=0;
        if(Vector.IsHardwareAccelerated){int width=Vector<float>.Count;var s=new Vector<float>(step);
            for(;i<=taps-width;i+=width)(new Vector<float>(weights,i)+s*new Vector<float>(x,start+i)).CopyTo(weights,i);}
        for(;i<taps;i++)weights[i]+=step*x[start+i];
    }
    static float Power(float[] a,int start,int length)
    {float sum=0;for(int i=start;i<start+length;i++)sum+=a[i]*a[i];return sum/length;}
    static float Clamp(float v,float lo,float hi)=>Math.Max(lo,Math.Min(hi,v));
    static double Db(double a,double b)=>Math.Max(-40,Math.Min(60,10*Math.Log10((a+1e-12)/(b+1e-12))));

    /// <summary>Process exactly 240 samples. Input history, microphone and output arrays must not alias.</summary>
    public void Process(float[] referenceHistory,float[] microphone,float[] output,bool calibration=false,bool verifiedProfile=false)
    {
        if(referenceHistory==null||referenceHistory.Length!=ReferenceHistorySamples||microphone==null||microphone.Length!=FrameSamples||output==null||output.Length!=FrameSamples||ReferenceEquals(referenceHistory,microphone)||ReferenceEquals(referenceHistory,output)||ReferenceEquals(microphone,output))throw new ArgumentException("AEC buffer size or aliasing");
        long begin=Stopwatch.GetTimestamp();frames++;
        float micPower=Power(microphone,0,FrameSamples);
        float historyPower=Power(referenceHistory,0,referenceHistory.Length);
        LastMicPower=micPower;LastReferencePower=historyPower;
        bool referencePresent=historyPower>MinPower;
        if(calibration||verifiedProfile)CollectSearch(referenceHistory,microphone);else searchCount=0;
        LastVadConfidence=0;LastVadCandidate=false;
        LastCoherence=LastDirectCorrelation=0;LastPredictedPower=0;LastEchoDominant=LastNearEvidence=LastNearCandidate=false;LastSuppressionGain=1;
        if(referencePresent&&micPower>MicThreshold){
            if(calibration&&!locked){
                if(searchCount==SearchFrames&&frames%10==0){recheck=false;Estimate(referenceHistory,microphone,true);}
            }else if(verifiedProfile&&locked){
                // Preserve the calibration delay through silence and speech onset.
                // Local search is inexpensive; wider reacquisition is occasional.
                // Do not move the echo path during confirmed/candidate near talk.
                // The previous frame's classification is retained in nearRun/hold.
                if(searchCount==SearchFrames&&(SetupProfileProtected?frames%10==0:nearRun==0&&hold==0&&(recheck||frames%10==0))){
                    if(SetupProfileProtected){TrackSetupDelay();recheck=false;}
                    else {bool needWide=!TrackLocalDelay();recheck=false;if(needWide&&frames%30==0)Estimate(referenceHistory,microphone,true);}
                }
            }else if(recheck||(!locked?(frames==1||frames%5==0):frames%15==0)){
                recheck=false;Estimate(referenceHistory,microphone);
            }
        }
        bool far=referencePresent,doubleTalk=false,valid=false;
        if(!locked||!referencePresent||micPower<MicThreshold){Array.Copy(microphone,output,FrameSamples);gain=1;hold=farRun=nearRun=0;}
        else{
            int start=maxDelay-delay;
            float farPower=Power(referenceHistory,start,taps+FrameSamples-1);
            far=farPower>MinPower;
            float predicted=0,err=0,cross=0;
            if(far){
                // Frozen-filter probe before updating: detect double talk independently of
                // the already-adapted residual. A hangover prevents adapting through speech gaps.
                for(int i=0;i<FrameSamples;i++){float y=Dot(referenceHistory,start+i,weights,taps),d=microphone[i],e=d-y;residual[i]=e;predicted+=y*y;err+=e*e;cross+=d*y;}
                predicted/=FrameSamples;err/=FrameSamples;cross/=FrameSamples;
                float coherence=Clamp(cross*cross/(micPower*predicted+1e-20f),0,1);
                LastCoherence=coherence;LastPredictedPower=predicted;
                farRun=Math.Min(1000,farRun+1);
                bool trained=learnedFrames>=20;
                bool near=trained&&err>Math.Max(Math.Max(2e-6f,3*noisePower),.045f*predicted)&&
                    (coherence<.96f||(coherence<.98f&&micPower>1.8f*predicted));
                // During acquisition, low correlation is not a license to learn near-end speech.
                float direct=trained?1:Correlation(referenceHistory,microphone,peakLag,1);
                if(verifiedProfile&&!calibration){
                    direct=ClassifyVerifiedNearEnd(referenceHistory,microphone,micPower,farPower,predicted,err,cross,coherence,trained);
                }else if(calibration)hold=0;else if(near||(trained&&predicted<MicThreshold&&micPower>Math.Max(2e-6f,3*noisePower)))hold=5;
                doubleTalk=hold>0;if(hold>0)hold--;
                float mu=(doubleTalk||LastNearCandidate)&&HoldAdaptationOnDoubleTalk ? 0 : calibration ? .50f : trained ? (verifiedProfile&&!LastEchoDominant ? .10f : .35f) : direct>=.25f ? .45f : 0;
                // Reuse the frozen probe when adaptation is held; no second FIR pass.
                float linearPower=err;
                if(SetupProfileProtected&&verifiedProfile&&!calibration)mu=0;
                if(mu>0){
                    float norm=0;for(int j=0;j<taps;j++){float v=referenceHistory[start+j];norm+=v*v;}
                    linearPower=0;
                    for(int i=0;i<FrameSamples;i++){
                        int pos=start+i;float y=Dot(referenceHistory,pos,weights,taps),e=microphone[i]-y;
                        residual[i]=e;linearPower+=e*e;
                        if(norm>taps*MinPower)Adapt(referenceHistory,pos,mu*e/(norm+Epsilon));
                        if(i+1<FrameSamples){float old=referenceHistory[pos],next=referenceHistory[pos+taps];norm=Math.Max(0,norm-old*old+next*next);}
                    }
                    linearPower/=FrameSamples;
                }
                if(!doubleTalk&&mu>0&&(linearPower<micPower*.65f||direct>=.48f))learnedFrames=Math.Min(1000,learnedFrames+1);
                float outPower=SuppressResidual(output,linearPower,predicted,coherence,doubleTalk,calibration,verifiedProfile);
                valid=!doubleTalk&&learnedFrames>=20&&predicted>MicThreshold&&micPower>MicThreshold;
                if(valid){double total=Db(micPower,outPower),linear=Db(micPower,linearPower);smoothErle=haveErle ? .9*smoothErle+.1*total : total;smoothLinear=haveErle ? .9*smoothLinear+.1*linear : linear;haveErle=true;}
            }else{Array.Copy(microphone,output,FrameSamples);gain=1;hold=farRun=nearRun=0;}
        }
        if(!far||!locked||micPower<MicThreshold||!verifiedProfile||calibration||!NearEndVadEnabled)nearVad.Reset();
        double elapsed=(Stopwatch.GetTimestamp()-begin)*1000.0/Stopwatch.Frequency;
        meanMs=frames==1?elapsed:meanMs*.95+elapsed*.05;peakMs=Math.Max(peakMs,elapsed);
        Diagnostics=new AecDiagnostics(frames,locked,far,doubleTalk,valid,peakLag*1000.0/SampleRate,elapsed,meanMs,peakMs,smoothErle,smoothLinear);
    }
}
