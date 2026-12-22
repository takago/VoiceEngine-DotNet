using System;

namespace MotionAI.DotNet;

// Single capture-thread owner. DSP evidence is input; send policy is independent of DTD.
internal sealed class CapturePipeline
{
    const int Frame=AcousticEchoCanceller.FrameSamples;
    readonly AcousticEchoCanceller filter;
    readonly AecSendGuard sendGuard=new();
    readonly float[] linear=new float[Frame];
    OnsetBuffer onset;
    public int LookaheadMs {get;private set;}
    readonly InputGainController inputGainController=new();
    public float AppliedInputGain=>inputGainController.Applied;
    public bool ProfileWarning {get;private set;}
    public bool SendAllowed=>!sendGuard.Protected||sendGuard.Allow;
    public bool SendProtected=>sendGuard.Protected;
    public bool SendConfirmed=>sendGuard.Confirmed;
    public long RecoveredFrames=>onset.RecoveredFrames;
    long guardedFrames,blockedEchoFrames,allowedNearFrames,rejectedDtdFrames,independentVadFrames,strongVoiceFrames,gapVoiceFrames;
    long runtimeFrames,farFrames,doubleFrames,echoFrames,uncertainFrames;
    double farInput,farOutput;
    bool lastFar,lastDoubleTalk;
    int poorPathRun;
    readonly Action<string> LogEvent;
    readonly Func<bool> logging;
    public CapturePipeline(AcousticEchoCanceller filter,int lookaheadMs,Action<string> log,Func<bool> logging){this.filter=filter;LogEvent=log;this.logging=logging;LookaheadMs=lookaheadMs;onset=new OnsetBuffer(lookaheadMs);}
    public void SetLookahead(int ms){LookaheadMs=ms;onset=new OnsetBuffer(ms);}
    public void ResetTransient(){onset.Reset();sendGuard.Reset();}
    public void ResetAll(){ResetTransient();guardedFrames=blockedEchoFrames=allowedNearFrames=rejectedDtdFrames=independentVadFrames=strongVoiceFrames=gapVoiceFrames=0;runtimeFrames=farFrames=doubleFrames=echoFrames=uncertainFrames=0;farInput=farOutput=0;lastFar=lastDoubleTalk=false;inputGainController.Reset();poorPathRun=0;ProfileWarning=false;}
    public void ResetGainAndOnset(){inputGainController.Reset();onset.Reset();}
    public string SendGuardSummary=>$"送信保護: {guardedFrames} フレーム / エコー抑止 {blockedEchoFrames} / 発話許可 {allowedNearFrames} / DTDのみ拒否 {rejectedDtdFrames} / VAD {independentVadFrames} / 強発話 {strongVoiceFrames} / 無参照発話 {gapVoiceFrames}";
    public string RuntimeSummary=>$"far {farFrames}/{runtimeFrames} | double {doubleFrames} | echo {echoFrames} | uncertain {uncertainFrames} | far in/out {Level(farInput,farFrames):F1}/{Level(farOutput,farFrames):F1} dBFS";
    static double Level(double sum,long n)=>10*Math.Log10(Math.Max(1e-12,n>0?sum/n:0));
    public void Process(float[] microphone,float[] output,bool playbackActive,bool verified,float inputGain,double noisePower,double voicePower)
    {
        var d=filter.Diagnostics;
        runtimeFrames++;
        // Do not amplify residual echo by the quiet-room speech gain. Only
        // allow that gain during near speech or when no echo is predicted.
        float desired=inputGain;
        // On a new render segment the calibrated delay can temporarily miss
        // the reference window. Attenuate weak ambiguous input, but do not
        // gate a normal-level voice just because reference history exists.
        bool uncertain=verified&&!d.FarEndActive&&filter.LastReferencePower>1e-7&&
            filter.LastMicPower<Math.Max(1e-9,voicePower*.1);
        bool protectedSetup=verified&&filter.SetupProfileProtected;
        if(protectedSetup){
            // Playback includes queued DAC samples. Aligned far-end history covers
            // the acoustic tail and short underruns. Do not send ambiguous
            // microphone frames to a server VAD during this interval.
            // Strong fallback needs calibrated voice-level energy, a usable echo prediction
            // and an independent speech-like residual. DTD alone is not sufficient.
            double noise=noisePower,voice=voicePower;
            double micLevel=filter.LastMicPower,pred=filter.LastPredictedPower;
            bool aligned=d.DelayLocked&&d.FarEndActive;
            bool vad=aligned&&filter.LastVadCandidate;
            bool strong=aligned&&filter.LastNearCandidate&&filter.LastCorrelation>=.55f&&
                pred>=Math.Max(noise*2,1e-9)&&micLevel>=Math.Max(Math.Max(noise*16,voice*.25),pred*4)&&
                filter.LastCoherence<.35f&&filter.LastDirectCorrelation<.35f&&
                (filter.LastVadBandRatio>=.12f||filter.LastVadPeriodicity>=.30f);
            // During a genuinely silent reference history there is no predicted echo.
            // Permit ordinary near speech even if the server is still marked as playing.
            bool quietReference=d.DelayLocked&&!d.FarEndActive&&filter.LastReferencePower<=1e-7;
            bool gapVoice=quietReference&&micLevel>=Math.Max(Math.Max(noise*12,voice*.06),1e-9);
            bool echoVeto=(!aligned&&!quietReference)||(filter.LastEchoDominant&&!gapVoice);
            sendGuard.Step(playbackActive||d.FarEndActive||(!d.DelayLocked&&filter.LastReferencePower>1e-7),
                aligned&&filter.LastNearCandidate,
                echoVeto,micLevel,noise,voice,desired,independentVoice:vad,strongVoice:strong||gapVoice);
            if(sendGuard.Protected){if(vad)independentVadFrames++;if(strong)strongVoiceFrames++;if(gapVoice)gapVoiceFrames++;}
            if(sendGuard.Protected&&d.DoubleTalk&&!vad&&!strong)rejectedDtdFrames++;
            desired=sendGuard.Gain;
            if(sendGuard.Protected){guardedFrames++;if(sendGuard.Allow){allowedNearFrames++;}else{blockedEchoFrames++;Array.Clear(output,0,Frame);}}
            if(uncertain)uncertainFrames++;
        }else{
            if(verified&&((d.FarEndActive&&!filter.LastNearEvidence)||uncertain))desired=Math.Min(1,desired);
            if(uncertain){uncertainFrames++;for(int i=0;i<Frame;i++)output[i]*=.35f;}
        }
        // Gain is restored immediately only with local speech evidence.
        inputGainController.Apply(output,desired,protectedSetup?sendGuard.Confirmed:filter.LastNearEvidence);
        // A stale saved room response should be visible, not silently
        // trigger a loud calibration in the middle of a conversation.
        if(verified&&d.FarEndActive&&!d.DoubleTalk&&!filter.LastNearCandidate&&d.ErleValid){
            poorPathRun=d.LinearErleDb<3?Math.Min(100,poorPathRun+1):Math.Max(0,poorPathRun-2);
            if(poorPathRun>=100&&!ProfileWarning){ProfileWarning=true;LogEvent("AEC path changed or poor cancellation: recalibrate audio");}
        }
        if(d.FarEndActive){farFrames++;if(d.DoubleTalk)doubleFrames++;if(filter.LastEchoDominant)echoFrames++;farInput+=filter.LastMicPower;double power=0;for(int i=0;i<Frame;i++)power+=output[i]*output[i];farOutput+=power/Frame;}
        if(d.FarEndActive!=lastFar||d.DoubleTalk!=lastDoubleTalk){lastFar=d.FarEndActive;lastDoubleTalk=d.DoubleTalk;if(logging())LogEvent($"far={lastFar} doubleTalk={lastDoubleTalk} echo={filter.LastEchoDominant} coherence={filter.LastCoherence:F2} direct={filter.LastDirectCorrelation:F2} nearVAD={filter.LastVadConfidence:F2} vadCandidate={filter.LastVadCandidate} gain={AppliedInputGain:F2}");}
        if(verified){
            bool candidate=protectedSetup?sendGuard.Candidate:filter.LastNearCandidate&&d.FarEndActive;
            bool confirmed=protectedSetup?sendGuard.Confirmed:filter.LastNearEvidence;
            if(candidate){
                if(d.FarEndActive&&d.DelayLocked&&filter.LastPredictedPower>0)filter.CopyLinearResidual(linear);
                else Array.Copy(microphone,linear,Frame);
            }
            // Recovered onset audio must obey the same gain limit as live protected audio.
            float recoveryGain=protectedSetup&&sendGuard.Protected?Math.Min(AecSendGuard.ProtectedGainLimit,inputGain):inputGain;
            onset.Push(output,linear,candidate,confirmed,recoveryGain);
        }
    }
}
